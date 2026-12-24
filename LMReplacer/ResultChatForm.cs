using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LMReplacer
{
    public partial class ResultChatForm : Form
    {
        private const int MouseWheelDelta = 120;
        private const float ChatZoomMinimum = 0.75f;
        private const float ChatZoomMaximum = 2.0f;
        private const float ChatZoomStep = 0.1f;

        private ResultChatSession _session;
        private Font _entryHeaderFont;
        private Font _entryBodyFont;
        private CancellationTokenSource _sendCts;
        private ChatWheelMessageFilter _chatWheelMessageFilter;
        private float _chatZoomFactor = 1f;

        private sealed class EntryControlState
        {
            public bool IsUser { get; set; }
            public Panel Container { get; set; }
            public Label HeaderLabel { get; set; }
            public Panel UserBlockPanel { get; set; }
            public RichTextBox BodyBox { get; set; }
        }

        private sealed class ChatWheelMessageFilter : IMessageFilter
        {
            private const int WmMouseWheel = 0x020A;

            private readonly ResultChatForm _owner;

            public ChatWheelMessageFilter(ResultChatForm owner)
            {
                _owner = owner;
            }

            public bool PreFilterMessage(ref System.Windows.Forms.Message m)
            {
                if (m.Msg != WmMouseWheel ||
                    _owner == null ||
                    _owner.IsDisposed ||
                    !_owner.Visible ||
                    !_owner.IsPointInChatLog(Control.MousePosition))
                {
                    return false;
                }

                int delta = GetWheelDelta(m);
                if ((Control.ModifierKeys & Keys.Control) == Keys.Control)
                {
                    _owner.AdjustChatZoom(delta);
                }
                else
                {
                    _owner.ScrollChatLogByWheel(delta);
                }

                return true;
            }

            private static int GetWheelDelta(System.Windows.Forms.Message m)
            {
                return (short)((m.WParam.ToInt64() >> 16) & 0xffff);
            }
        }

        public ResultChatForm()
        {
            InitializeComponent();
            ConfigureRuntimeUi();
        }

        public ResultChatForm(Form1 mainForm, HistoryItem historyItem) : this()
        {
            if (mainForm == null) throw new ArgumentNullException(nameof(mainForm));
            if (historyItem == null) throw new ArgumentNullException(nameof(historyItem));

            _session = new ResultChatSession(historyItem, mainForm.CurrentServerSettings, SettingsService.Instance);

            Text = "Result 에 대해 AI와 대화";
            ShowInTaskbar = true;
            if (mainForm.AppIcon != null)
            {
                Icon = mainForm.AppIcon;
            }

            lblTitle.Text = string.IsNullOrWhiteSpace(historyItem.ExecutedPrompt_Title)
                ? "Result 대화"
                : "Result 대화 - " + historyItem.ExecutedPrompt_Title;
            chkEnableThinking.Checked = historyItem.EnableThinking ?? false;

            foreach (var entry in _session.DisplayEntries)
            {
                AppendEntry(entry);
            }
        }

        private void ConfigureRuntimeUi()
        {
            _entryHeaderFont = new Font(flpChatLog.Font, FontStyle.Bold);
            _entryBodyFont = new Font(flpChatLog.Font, FontStyle.Regular);

            flpChatLog.TabStop = false;
            flpChatLog.Resize += (s, e) => RelayoutEntryControls();
            txtUserInput.KeyDown += TxtUserInput_KeyDown;
            btnSend.Click += async (s, e) => await SendCurrentInputAsync();

            _chatWheelMessageFilter = new ChatWheelMessageFilter(this);
            Application.AddMessageFilter(_chatWheelMessageFilter);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            FocusInputBox();
        }

        private async Task SendCurrentInputAsync()
        {
            if (_session == null)
            {
                return;
            }

            string text = txtUserInput.Text.Trim();
            if (string.IsNullOrEmpty(text) || _sendCts != null)
            {
                return;
            }

            txtUserInput.Clear();
            FocusInputBox();
            AppendEntry(_session.AddUserMessage(text));
            SetBusy(true, "응답 생성 중...");
            _sendCts = new CancellationTokenSource();

            try
            {
                IList<ResultChatDisplayEntry> entries = await _session.ContinueAssistantAsync(chkEnableThinking.Checked, _sendCts.Token);
                foreach (var entry in entries)
                {
                    AppendEntry(entry);
                }

                SetBusy(false, "대기 중");
            }
            catch (OperationCanceledException)
            {
                SetBusy(false, "취소됨");
            }
            catch (Exception ex)
            {
                AppendEntry(new ResultChatDisplayEntry
                {
                    Role = "System",
                    Content = "오류: " + ex.Message,
                    Timestamp = DateTime.Now
                });
                SetBusy(false, "오류");
            }
            finally
            {
                if (_sendCts != null)
                {
                    _sendCts.Dispose();
                    _sendCts = null;
                }

                FocusInputBox();
            }
        }

        private void TxtUserInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter && !e.Shift)
            {
                e.SuppressKeyPress = true;
                _ = SendCurrentInputAsync();
            }
        }

        private void SetBusy(bool busy, string status)
        {
            btnSend.Enabled = !busy;
            chkEnableThinking.Enabled = !busy;
            lblStatus.Text = status;
        }

        private void AppendEntry(ResultChatDisplayEntry entry)
        {
            if (entry == null)
            {
                return;
            }

            string namePart = string.IsNullOrWhiteSpace(entry.Name) ? "" : " - " + entry.Name;
            bool isUser = IsUserRole(entry.Role);
            var state = CreateEntryControl(
                isUser,
                entry.Role + namePart + "  " + entry.Timestamp.ToString("HH:mm:ss"),
                GetRoleColor(entry.Role));

            flpChatLog.Controls.Add(state.Container);
            MarkdownTextRenderer.RenderInto(state.BodyBox, entry.Content);
            LayoutEntryControl(state);
            flpChatLog.ScrollControlIntoView(state.Container);
        }

        private EntryControlState CreateEntryControl(bool isUser, string headerText, Color headerColor)
        {
            var container = new Panel
            {
                BackColor = flpChatLog.BackColor,
                Margin = new Padding(0, 0, 0, 12),
                Tag = null
            };

            var header = new Label
            {
                AutoEllipsis = true,
                Font = _entryHeaderFont,
                ForeColor = headerColor,
                Location = new Point(0, 0),
                Text = headerText,
                TextAlign = ContentAlignment.MiddleLeft
            };
            container.Controls.Add(header);

            var body = CreateBodyBox(isUser);
            Panel userBlock = null;
            if (isUser)
            {
                userBlock = new Panel
                {
                    BackColor = Color.FromArgb(239, 247, 255),
                    BorderStyle = BorderStyle.FixedSingle
                };
                userBlock.Controls.Add(body);
                container.Controls.Add(userBlock);
            }
            else
            {
                container.Controls.Add(body);
            }

            var state = new EntryControlState
            {
                IsUser = isUser,
                Container = container,
                HeaderLabel = header,
                UserBlockPanel = userBlock,
                BodyBox = body
            };
            container.Tag = state;
            LayoutEntryControl(state);
            return state;
        }

        private RichTextBox CreateBodyBox(bool isUser)
        {
            var backColor = isUser ? Color.FromArgb(239, 247, 255) : flpChatLog.BackColor;
            var body = new RichTextBox
            {
                BackColor = backColor,
                BorderStyle = BorderStyle.None,
                DetectUrls = false,
                Font = _entryBodyFont,
                ReadOnly = true,
                ScrollBars = RichTextBoxScrollBars.None,
                TabStop = false,
                WordWrap = true,
                ZoomFactor = _chatZoomFactor
            };
            return body;
        }

        private bool IsPointInChatLog(Point screenPoint)
        {
            if (flpChatLog == null || flpChatLog.IsDisposed || !flpChatLog.Visible)
            {
                return false;
            }

            return flpChatLog.RectangleToScreen(flpChatLog.ClientRectangle).Contains(screenPoint);
        }

        private void ScrollChatLogByWheel(int delta)
        {
            if (delta == 0 || flpChatLog == null || flpChatLog.IsDisposed)
            {
                return;
            }

            int scrollLines = SystemInformation.MouseWheelScrollLines;
            if (scrollLines == 0)
            {
                return;
            }

            int notches = GetWheelNotches(delta);
            int step = scrollLines < 0
                ? Math.Max(1, flpChatLog.ClientSize.Height)
                : Math.Max(24, scrollLines * Math.Max(1, (int)Math.Ceiling(_entryBodyFont.Height * _chatZoomFactor)));
            int currentY = -flpChatLog.AutoScrollPosition.Y;

            SetChatLogScrollPosition(currentY - (notches * step));
        }

        private void AdjustChatZoom(int delta)
        {
            if (delta == 0)
            {
                return;
            }

            int notches = GetWheelNotches(delta);
            float nextZoom = Math.Max(ChatZoomMinimum, Math.Min(ChatZoomMaximum, _chatZoomFactor + (notches * ChatZoomStep)));
            if (Math.Abs(nextZoom - _chatZoomFactor) < 0.001f)
            {
                return;
            }

            bool wasAtBottom = IsChatLogScrolledToBottom();
            int currentY = -flpChatLog.AutoScrollPosition.Y;

            _chatZoomFactor = nextZoom;
            ApplyChatZoomToEntries();
            RelayoutEntryControls();
            flpChatLog.PerformLayout();

            if (wasAtBottom)
            {
                ScrollChatLogToBottom();
            }
            else
            {
                SetChatLogScrollPosition(currentY);
            }
        }

        private static int GetWheelNotches(int delta)
        {
            if (Math.Abs(delta) >= MouseWheelDelta)
            {
                return delta / MouseWheelDelta;
            }

            return Math.Sign(delta);
        }

        private void ApplyChatZoomToEntries()
        {
            foreach (Control control in flpChatLog.Controls)
            {
                var state = control.Tag as EntryControlState;
                if (state != null && state.BodyBox != null && !state.BodyBox.IsDisposed)
                {
                    state.BodyBox.ZoomFactor = _chatZoomFactor;
                }
            }
        }

        private bool IsChatLogScrolledToBottom()
        {
            return -flpChatLog.AutoScrollPosition.Y >= GetChatLogMaximumScrollY() - 4;
        }

        private void ScrollChatLogToBottom()
        {
            SetChatLogScrollPosition(GetChatLogMaximumScrollY());
        }

        private void SetChatLogScrollPosition(int requestedY)
        {
            int targetY = Math.Max(0, Math.Min(GetChatLogMaximumScrollY(), requestedY));
            flpChatLog.AutoScrollPosition = new Point(0, targetY);
        }

        private int GetChatLogMaximumScrollY()
        {
            if (flpChatLog == null || flpChatLog.IsDisposed)
            {
                return 0;
            }

            return Math.Max(0, flpChatLog.VerticalScroll.Maximum - flpChatLog.VerticalScroll.LargeChange + 1);
        }

        private void RelayoutEntryControls()
        {
            foreach (Control control in flpChatLog.Controls)
            {
                var state = control.Tag as EntryControlState;
                if (state != null)
                {
                    LayoutEntryControl(state);
                }
            }
        }

        private void LayoutEntryControl(EntryControlState state)
        {
            if (state == null || state.Container == null || state.BodyBox == null)
            {
                return;
            }

            int entryWidth = GetEntryWidth();
            state.Container.Width = entryWidth;
            state.HeaderLabel.Width = entryWidth;
            state.HeaderLabel.Height = 22;

            int contentTop = state.HeaderLabel.Bottom + 4;
            if (state.IsUser && state.UserBlockPanel != null)
            {
                int blockInset = 10;
                int blockPadding = 10;
                int blockWidth = Math.Max(240, entryWidth - (blockInset * 2));
                state.UserBlockPanel.Location = new Point(blockInset, contentTop);
                state.UserBlockPanel.Width = blockWidth;

                state.BodyBox.Location = new Point(blockPadding, blockPadding);
                state.BodyBox.Width = Math.Max(120, blockWidth - (blockPadding * 2) - 2);
                state.BodyBox.Height = CalculateBodyHeight(state.BodyBox);
                state.UserBlockPanel.Height = state.BodyBox.Height + (blockPadding * 2);
                state.Container.Height = state.UserBlockPanel.Bottom + 2;
            }
            else
            {
                state.BodyBox.Location = new Point(4, contentTop);
                state.BodyBox.Width = Math.Max(120, entryWidth - 8);
                state.BodyBox.Height = CalculateBodyHeight(state.BodyBox);
                state.Container.Height = state.BodyBox.Bottom + 2;
            }
        }

        private int GetEntryWidth()
        {
            int width = flpChatLog.ClientSize.Width - flpChatLog.Padding.Horizontal - SystemInformation.VerticalScrollBarWidth - 4;
            return Math.Max(260, width);
        }

        private static int CalculateBodyHeight(RichTextBox body)
        {
            if (body == null)
            {
                return 24;
            }

            if (!body.IsHandleCreated)
            {
                body.CreateControl();
            }

            if (body.TextLength == 0)
            {
                return body.Font.Height + 8;
            }

            int lastIndex = Math.Max(0, body.TextLength - 1);
            Point lastPosition = body.GetPositionFromCharIndex(lastIndex);
            int scaledLineHeight = Math.Max(body.Font.Height + 4, (int)Math.Ceiling(body.Font.Height * body.ZoomFactor) + 6);
            return Math.Max(scaledLineHeight + 4, lastPosition.Y + scaledLineHeight + 10);
        }

        private void FocusInputBox()
        {
            if (txtUserInput == null || txtUserInput.IsDisposed || !txtUserInput.CanFocus)
            {
                return;
            }

            txtUserInput.Focus();
            ActiveControl = txtUserInput;
            txtUserInput.SelectionStart = txtUserInput.TextLength;
            txtUserInput.SelectionLength = 0;
        }

        private static Color GetRoleColor(string role)
        {
            switch ((role ?? "").ToLowerInvariant())
            {
                case "user":
                    return Color.FromArgb(20, 92, 160);
                case "assistant":
                    return Color.FromArgb(30, 120, 80);
                case "tool":
                    return Color.FromArgb(130, 80, 20);
                default:
                    return Color.DimGray;
            }
        }

        private static bool IsUserRole(string role)
        {
            return string.Equals(role, "User", StringComparison.OrdinalIgnoreCase);
        }

        private static string Normalize(string value)
        {
            return (value ?? "").Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_sendCts != null)
            {
                _sendCts.Cancel();
            }

            base.OnFormClosing(e);
        }

        private void DisposeRuntimeResources(bool disposing)
        {
            if (!disposing)
            {
                return;
            }

            if (_sendCts != null)
            {
                _sendCts.Dispose();
                _sendCts = null;
            }

            if (_chatWheelMessageFilter != null)
            {
                Application.RemoveMessageFilter(_chatWheelMessageFilter);
                _chatWheelMessageFilter = null;
            }

            if (_entryHeaderFont != null)
            {
                _entryHeaderFont.Dispose();
                _entryHeaderFont = null;
            }

            if (_entryBodyFont != null)
            {
                _entryBodyFont.Dispose();
                _entryBodyFont = null;
            }
        }
    }
}
