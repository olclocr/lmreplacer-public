using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Net.Http;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Threading;
namespace LMReplacer
{
    public partial class PopupForm
    {
        private const int TopOnceReleaseDelayMs = 1000;
        private const int PopupSkipReleaseDelayMs = TopOnceReleaseDelayMs / 2;
        private OpenAiApiService _apiService;
        private Form1 _mainForm;
        public string ReplacementText { get; set; }
        public string OriginalText { get; set; }
        public string OriginalFullText { get; set; }
        public HistoryItem ExecutedPrompt { get; set; } 
        public bool IsAutoMode { get; set; }
        public PromptItem PendingPrompt { get; set; } // [New]
        private Dictionary<string, TextBox> _argInputs = new Dictionary<string, TextBox>(); // [New]
        private readonly Dictionary<string, string> _displayArgumentValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private TextBox _focusedArgTextBox = null; // [New]
        private List<PromptItem> _allPrompts;
        private int _historyIndex = -1;
        private string _currentHistoryItemId = null;
        private bool _isExecutionInProgress = false;
        private PromptExecutionSession _executionSession;
        private readonly PopupUiStateService _popupUiStateService = PopupUiStateService.Instance;
        private readonly Dictionary<string, bool> _likeStateCache = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _likeStateLoadInProgress = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private IntPtr _pasteTargetWindowHandle;
        private IntPtr _pasteTargetFocusedHandle;
        private System.Windows.Forms.Timer _topOnceReleaseTimer;
        private bool _sendToBackAfterTopOnce;

        // Enhanced UI Controls
        private RichTextBox _rtbToolLogs;
        private RichTextBox _rtbReasoningLogs;
        private Label _lblConfigDisp;
        private Label _lblMetricsDisp;
        private Label _lblFollowingActionDisp;
        private PictureBox _pbWebHubBanner;
        private Panel _beforeInputHost;
        private readonly bool _useResponsiveLayout = false;
        private readonly Rectangle _designerFlowArgumentsBounds;
        private readonly Rectangle _designerTableLayoutBounds;
        private readonly Rectangle _designerSendButtonBounds;
        private readonly bool _isDesignMode = DesignTimeHelper.IsDesignMode();
        private const string ArgumentLabelText = "Argument";
        private const string ResultLabelText = "Result";
        public PopupForm()
        {
            InitializeComponent();
            _designerFlowArgumentsBounds = flowArguments.Bounds;
            _designerTableLayoutBounds = tableLayoutPanel1.Bounds;
            _designerSendButtonBounds = btnSend.Bounds;
            if (_isDesignMode)
            {
                return;
            }

            MoveArgumentControlsToBeforeTextCell();
            ShowBeforeTextArea();
            if (button2 != null)
            {
                button2.Enabled = false;
                button2.Click += button2_Click;
            }

            InitializeMarkdownPreview();
            InitializeEnhancedUI();
            if (_useResponsiveLayout)
            {
                ConfigureResponsiveLayout();
            }
            this.ShowInTaskbar = true; 
        }
        public PopupForm(Form1 mainForm, List<PromptItem> allPrompts, List<HistoryItem> initialHistory = null) : this()
        {
            _mainForm = mainForm;
            _apiService = mainForm.ApiService;
            _allPrompts = allPrompts;
            if (_mainForm != null && _mainForm.AppIcon != null)
            {
                this.Icon = _mainForm.AppIcon;
            }
            var globalHistory = HistoryService.Instance.GetHistory();
            if (globalHistory.Count > 0)
            {
                _historyIndex = globalHistory.Count - 1;
                _currentHistoryItemId = globalHistory[_historyIndex].Id;
            }
        }
        public PopupForm(Form1 mainForm, HistoryItem entry, List<PromptItem> allPrompts) : this(mainForm, allPrompts)
        {
            AddToHistory(entry);
            DisplayCurrentHistoryItem();
        }

        private void ApplyCombinedTextLabels()
        {
            label1.Text = ArgumentLabelText;
            label2.Text = ResultLabelText;
        }

        private string GetCurrentFullTextValue()
        {
            TextBox target = null;
            if (!_argInputs.TryGetValue("full text", out target))
            {
                string matchedKey = _argInputs.Keys.FirstOrDefault(key => string.Equals(key, "full text", StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrEmpty(matchedKey))
                {
                    target = _argInputs[matchedKey];
                }
            }

            return target != null ? target.Text ?? string.Empty : OriginalFullText ?? string.Empty;
        }

        private Dictionary<string, string> BuildCurrentArgumentValues()
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in _argInputs)
            {
                string argumentName = (pair.Key ?? string.Empty).Trim();
                if (string.Equals(argumentName, "full text", StringComparison.OrdinalIgnoreCase) ||
                    PromptItem.IsReservedParameterName(argumentName) ||
                    values.ContainsKey(argumentName))
                {
                    continue;
                }

                values[argumentName] = pair.Value?.Text ?? string.Empty;
            }

            return values;
        }

        private void RefreshBeforeDisplay(string fullText = null)
        {
            OriginalFullText = fullText ?? GetCurrentFullTextValue();
            ApplyCombinedTextLabels();
            txtBefore.Text = PromptArgumentDisplayFormatter.Build(
                PendingPrompt,
                OriginalText,
                PendingPrompt == null ? string.Empty : PendingPrompt.RagContent,
                BuildCurrentDisplayArgumentValues());
        }

        private Dictionary<string, string> BuildCurrentDisplayArgumentValues()
        {
            Dictionary<string, string> values = PromptArgumentValues.Copy(_displayArgumentValues);
            foreach (KeyValuePair<string, string> pair in BuildCurrentArgumentValues())
            {
                values[pair.Key] = pair.Value;
            }

            return values;
        }

        private void MoveArgumentControlsToBeforeTextCell()
        {
            if (_beforeInputHost != null)
            {
                return;
            }

            Panel existingHost = txtBefore.Parent as Panel;
            if (existingHost != null && ReferenceEquals(flowArguments.Parent, existingHost))
            {
                _beforeInputHost = existingHost;
                _beforeInputHost.Dock = DockStyle.Fill;
                txtBefore.Margin = Padding.Empty;
                txtBefore.Dock = DockStyle.Fill;
                flowArguments.Margin = Padding.Empty;
                flowArguments.Dock = DockStyle.Fill;
                return;
            }

            int beforeColumn = tableLayoutPanel1.GetColumn(txtBefore);
            int beforeRow = tableLayoutPanel1.GetRow(txtBefore);
            Padding beforeMargin = txtBefore.Margin;

            txtBefore.Parent?.Controls.Remove(txtBefore);
            flowArguments.Parent?.Controls.Remove(flowArguments);

            _beforeInputHost = new Panel
            {
                BackColor = txtBefore.BackColor,
                Dock = DockStyle.Fill,
                Margin = beforeMargin,
                Padding = Padding.Empty
            };

            txtBefore.Margin = Padding.Empty;
            txtBefore.Dock = DockStyle.Fill;
            flowArguments.Margin = Padding.Empty;
            flowArguments.Dock = DockStyle.Fill;

            _beforeInputHost.Controls.Add(txtBefore);
            _beforeInputHost.Controls.Add(flowArguments);
            tableLayoutPanel1.Controls.Add(_beforeInputHost, beforeColumn, beforeRow);
        }

        private int GetArgumentInputWidth()
        {
            if (_beforeInputHost != null && _beforeInputHost.ClientSize.Width > 0)
            {
                return _beforeInputHost.ClientSize.Width;
            }

            if (txtBefore.ClientSize.Width > 0)
            {
                return txtBefore.ClientSize.Width;
            }

            return flowArguments.ClientSize.Width > 0 ? flowArguments.ClientSize.Width : flowArguments.Width;
        }

        private void ShowArgumentInputArea()
        {
            txtBefore.Visible = false;
            flowArguments.Visible = true;
            flowArguments.BringToFront();
            UpdateArgumentControlLayout(GetArgumentInputWidth());
        }

        private void ShowBeforeTextArea()
        {
            flowArguments.Visible = false;
            txtBefore.Visible = true;
            txtBefore.BringToFront();
        }

        private void ShowAfterDisplay(string text)
        {
            ApplyCombinedTextLabels();
            txtAfter.Text = PromptArgumentDisplayFormatter.NormalizeValue(text);
        }

        public void AddToHistory(HistoryItem entry)
        {
            if (entry == null)
            {
                return;
            }

            HistoryService.Instance.AddToHistory(entry, _historyIndex);
            ExecutedPrompt = entry;
            _currentHistoryItemId = entry.Id;
            _historyIndex = HistoryService.Instance.GetHistoryIndex(entry.Id);
            if (_historyIndex == -1) 
            {
                var latestHistory = HistoryService.Instance.GetHistory();
                _historyIndex = latestHistory.Count - 1;
                if (_historyIndex >= 0)
                {
                    _currentHistoryItemId = latestHistory[_historyIndex].Id;
                }
            }
        }

        private bool TryGetPromptId(HistoryItem item, out Guid promptId)
        {
            promptId = Guid.Empty;
            return item != null &&
                   !string.IsNullOrEmpty(item.ExecutedPrompt_Id) &&
                   Guid.TryParse(item.ExecutedPrompt_Id, out promptId);
        }

        private string BuildLikeStateCacheKey(HistoryItem item)
        {
            if (item == null || !TryGetPromptId(item, out Guid promptId))
            {
                return null;
            }

            string userId = (_mainForm?.CurrentServerSettings?.UserId ?? string.Empty).Trim();
            return $"{item.ExecutedPrompt_CreatorId}:{promptId}:{userId}";
        }

        private bool GetStoredLikeState(HistoryItem item)
        {
            string cacheKey = BuildLikeStateCacheKey(item);
            return !string.IsNullOrEmpty(cacheKey) && _likeStateCache.TryGetValue(cacheKey, out bool isLiked) && isLiked;
        }

#if false
        private void ApplyLikeButtonVisualState(bool isLiked, bool enabled)
        {
            btnLike.Enabled = enabled;
            if (isLiked)
            {
                btnLike.Text = "??醫뗭븘??;
                btnLike.BackColor = Color.Black;
                btnLike.ForeColor = Color.White;
                if (!btnLike.Font.Bold)
                    btnLike.Font = new Font(btnLike.Font, FontStyle.Bold);
            }
            else
            {
                btnLike.Text = "醫뗭븘??蹂대궡湲?;
                btnLike.BackColor = SystemColors.Control;
                btnLike.ForeColor = SystemColors.ControlText;
                if (btnLike.Font.Bold)
                    btnLike.Font = new Font(btnLike.Font, FontStyle.Regular);
            }
        }

#endif
        private void ApplyLikeButtonVisualState(bool isLiked, bool enabled)
        {
            btnLike.Enabled = enabled;
            if (isLiked)
            {
                btnLike.Text = "Liked";
                btnLike.BackColor = Color.Black;
                btnLike.ForeColor = Color.White;
                if (!btnLike.Font.Bold)
                    btnLike.Font = new Font(btnLike.Font, FontStyle.Bold);
            }
            else
            {
                btnLike.Text = "Like";
                btnLike.BackColor = SystemColors.Control;
                btnLike.ForeColor = SystemColors.ControlText;
                if (btnLike.Font.Bold)
                    btnLike.Font = new Font(btnLike.Font, FontStyle.Regular);
            }
        }

        private async Task LoadLikeStateAsync(HistoryItem item, string cacheKey)
        {
            if (item == null || string.IsNullOrEmpty(cacheKey) || !TryGetPromptId(item, out Guid promptId))
            {
                return;
            }

            string hubUrl = _mainForm?.CurrentServerSettings?.PromptHubUrl;
            string userId = _mainForm?.CurrentServerSettings?.UserId;
            var hub = new RuntimeHubClient(hubUrl);
            var result = await hub.GetLikeStateAsync(promptId, item.ExecutedPrompt_CreatorId, userId);

            lock (_likeStateLoadInProgress)
            {
                _likeStateLoadInProgress.Remove(cacheKey);
            }

            if (!result.Success)
            {
                LoggingService.AppendToLog(
                    "Prompt Hub Like-State Load Failed",
                    result.ToDiagnosticString());
                if (IsHandleCreated && !IsDisposed)
                {
                    BeginInvoke(new Action(() => ApplyLikeButtonVisualState(false, true)));
                }
                return;
            }

            _likeStateCache[cacheKey] = result.Value.IsLiked;
            if (IsHandleCreated && !IsDisposed)
            {
                BeginInvoke(new Action(() =>
                {
                    if (IsShowingHistoryItem(item.Id))
                    {
                        UpdateLikeButtonState(item);
                    }
                }));
            }
        }

        private void UpdateLikeButtonState(HistoryItem item)
        {
            bool canUseHub = item != null &&
                             !string.IsNullOrEmpty(item.ExecutedPrompt_Id) &&
                             !string.IsNullOrEmpty(item.ExecutedPrompt_CreatorId) &&
                             !string.IsNullOrEmpty(_mainForm?.CurrentServerSettings?.PromptHubUrl) &&
                             !string.IsNullOrEmpty(_mainForm?.CurrentServerSettings?.UserId);

            btnLike.Visible = canUseHub;
            btnForumWrite.Visible = canUseHub;
            btnForumWrite.Enabled = canUseHub;

            if (!canUseHub)
            {
                ApplyResponsiveLayout();
                return;
            }

            string cacheKey = BuildLikeStateCacheKey(item);
            if (!string.IsNullOrEmpty(cacheKey) && _likeStateCache.TryGetValue(cacheKey, out bool isLiked))
            {
                ApplyLikeButtonVisualState(isLiked, true);
                ApplyResponsiveLayout();
                return;
            }

            ApplyLikeButtonVisualState(false, false);
            if (!string.IsNullOrEmpty(cacheKey))
            {
                lock (_likeStateLoadInProgress)
                {
                    if (_likeStateLoadInProgress.Add(cacheKey))
                    {
                        _ = LoadLikeStateAsync(item, cacheKey);
                    }
                }
            }

            ApplyResponsiveLayout();
        }

        private bool GetStoredLikeStateLegacy(HistoryItem item)
        {
            if (!TryGetPromptId(item, out Guid promptId))
            {
                return false;
            }

            return GetStoredLikeState(item);
        }

        private void UpdateLikeButtonStateLegacy(HistoryItem item)
        {
            bool canUseHub = item != null &&
                             !string.IsNullOrEmpty(item.ExecutedPrompt_Id) &&
                             !string.IsNullOrEmpty(item.ExecutedPrompt_CreatorId) &&
                             !string.IsNullOrEmpty(_mainForm?.CurrentServerSettings?.PromptHubUrl);

            btnLike.Visible = canUseHub;
            btnForumWrite.Visible = canUseHub;
            btnLike.Enabled = canUseHub;
            btnForumWrite.Enabled = canUseHub;

            if (!canUseHub)
            {
                ApplyResponsiveLayout();
                return;
            }

            bool isLiked = GetStoredLikeState(item);
            
            if (isLiked)
            {
                btnLike.Text = "♥ 좋아요";
                btnLike.BackColor = Color.Black;
                btnLike.ForeColor = Color.White;
                if (!btnLike.Font.Bold)
                    btnLike.Font = new Font(btnLike.Font, FontStyle.Bold);
            }
            else
            {
                btnLike.Text = "좋아요 보내기";
                btnLike.BackColor = SystemColors.Control;
                btnLike.ForeColor = SystemColors.ControlText;
                if (btnLike.Font.Bold)
                    btnLike.Font = new Font(btnLike.Font, FontStyle.Regular);
            }

            ApplyResponsiveLayout();
        }

        private bool _skipResultPopup;

        private void ApplyResultPopupPresentation(bool skip)
        {
            _skipResultPopup = skip;
            if (IsDisposed || !IsHandleCreated) return;
            if (!skip)
            {
                // The request-start TopOnce pulse may have expired while waiting for the model.
                UpdateWindowZOrder(false, _pasteTargetWindowHandle, _pasteTargetFocusedHandle);
                return;
            }
            // Skip overrides the saved mode for this completed result only.
            WindowManager.SetTopmostAboveAll(Handle);
            ScheduleTopOnceTopmostRelease(sendToBack: true);
        }

        private HistoryItem UpdateStoredHistoryItem(string historyItemId, Action<HistoryItem> updateAction)
        {
            return HistoryService.Instance.UpdateHistoryItem(historyItemId, updateAction);
        }

        private bool IsShowingHistoryItem(string historyItemId)
        {
            return !string.IsNullOrEmpty(historyItemId) &&
                   string.Equals(_currentHistoryItemId, historyItemId, StringComparison.OrdinalIgnoreCase);
        }

        private void ResetCurrentExecutionState(HistoryItem pendingEntry = null)
        {
            ExecutedPrompt = pendingEntry;
            _currentHistoryItemId = null;
            _historyIndex = -1;
            btnBack.Enabled = false;
            btnForward.Enabled = false;
            UpdateLikeButtonState(pendingEntry);
            UpdateRetryButtonState();
        }

        private void RefreshHistoryNavigationState()
        {
            var history = HistoryService.Instance.GetHistory();
            if (!string.IsNullOrEmpty(_currentHistoryItemId))
            {
                int currentIndex = history.FindIndex(item => string.Equals(item.Id, _currentHistoryItemId, StringComparison.OrdinalIgnoreCase));
                if (currentIndex >= 0)
                {
                    _historyIndex = currentIndex;
                }
            }

            btnBack.Enabled = (_historyIndex > 0);
            btnForward.Enabled = (_historyIndex >= 0 && _historyIndex < history.Count - 1);
        }

        // [New] Setup method called by Form1
        public void SetupForPrompt(PromptItem item, string text, string fullText, bool isAuto, bool isNewWindow = false, IntPtr triggerHandle = default(IntPtr), IntPtr focusedControlHandle = default(IntPtr))
        {
            _skipResultPopup = false;
            PendingPrompt = item;
            OriginalText = text;
            OriginalFullText = fullText ?? string.Empty;
            _displayArgumentValues.Clear();
            ReplacementText = null;
            IsAutoMode = isAuto;
            _pasteTargetWindowHandle = triggerHandle;
            _pasteTargetFocusedHandle = focusedControlHandle;
            ResetCurrentExecutionState();
            RefreshBeforeDisplay(OriginalFullText);
            // [New] Load Multi-Monitor Position
            LoadSavedLocation();
            this.Show();
            lblPromptTitle.Text = $"입력 대기: {item.Title}";
            string promptWithRag = item.Prompt;
            if (!string.IsNullOrEmpty(item.RagContent)) promptWithRag = PromptItem.ReplaceParameter(promptWithRag, "rag", item.RagContent);
            txtPromptContent.Text = promptWithRag;
            // Generate UI first
            GenerateArgumentControls();
            // Set Visibility and Layout explicitly
            bool hasArgs = PromptItem.GetEffectiveArguments(PendingPrompt).Count > 0;
            btnSend.Visible = hasArgs;
            if (hasArgs)
            {
                ShowArgumentInputArea();
                txtAfter.Text = "(매개변수 입력 대기 중...)";
            }
            else
            {
                int horizontalMargin = txtPromptContent.Left;
                tableLayoutPanel1.Location = new Point(horizontalMargin, _designerTableLayoutBounds.Top);
                tableLayoutPanel1.Size = new Size(ClientSize.Width - (horizontalMargin * 2), _designerTableLayoutBounds.Height);
                ShowBeforeTextArea();
                btnSend.Visible = false;
            }
            ApplyResponsiveLayout();
            this.Refresh(); // Ensure UI updates
            // [New] Apply Z-Order and Focus Logic
            UpdateWindowZOrder(isNewWindow, triggerHandle, focusedControlHandle);
            if (hasArgs)
            {
                this.Activate(); 
            }
        }
        private void UpdateWindowZOrder(bool isNewWindow, IntPtr triggerHandle, IntPtr focusedControlHandle)
        {
            if (_isDesignMode)
            {
                return;
            }

            PopupZOrderMode zMode = _popupUiStateService.GetZOrderMode();
            switch (zMode)
            {
                case PopupZOrderMode.TopOnce:
                    WindowManager.SetTopmostAboveAll(this.Handle);
                    ScheduleTopOnceTopmostRelease();
                    break;
                case PopupZOrderMode.AlwaysOnTop:
                    CancelTopOnceTopmostRelease();
                    WindowManager.SetTopmostAboveAll(this.Handle);
                    break;
                case PopupZOrderMode.BehindActive:
                    CancelTopOnceTopmostRelease();
                    WindowManager.MovePopupBehindActiveWindow(this.Handle, triggerHandle, focusedControlHandle);
                    break;
                case PopupZOrderMode.AlwaysOff:
                    CancelTopOnceTopmostRelease();
                    if (isNewWindow)
                    {
                        // New window goes to bottom
                        WindowManager.SetNotTopmost(this.Handle);
                        WindowManager.SetWindowPos(this.Handle, WindowManager.HWND_BOTTOM, 0, 0, 0, 0, WindowManager.SWP_NOMOVE | WindowManager.SWP_NOSIZE | WindowManager.SWP_SHOWWINDOW | WindowManager.SWP_NOACTIVATE);
                    }
                    else
                    {
                        // Update existing: release topmost without dropping behind other normal windows.
                        WindowManager.SetNotTopmostAboveNormal(this.Handle);
                        if (!this.Visible) this.Show();
                    }
                    break;
            }
        }

        internal void AttachExecutionSession(PromptExecutionSession session)
        {
            _executionSession = session;
        }
        private void ScheduleTopOnceTopmostRelease(bool sendToBack = false)
        {
            if (_isDesignMode || IsDisposed || Disposing || !IsHandleCreated)
            {
                return;
            }

            if (_topOnceReleaseTimer == null)
            {
                _topOnceReleaseTimer = new System.Windows.Forms.Timer();
                _topOnceReleaseTimer.Tick += TopOnceReleaseTimer_Tick;
            }

            _topOnceReleaseTimer.Stop();
            _topOnceReleaseTimer.Interval = sendToBack ? PopupSkipReleaseDelayMs : TopOnceReleaseDelayMs;
            _sendToBackAfterTopOnce = sendToBack;
            _topOnceReleaseTimer.Start();
        }
        private void CancelTopOnceTopmostRelease()
        {
            _sendToBackAfterTopOnce = false;
            if (_topOnceReleaseTimer != null)
            {
                _topOnceReleaseTimer.Stop();
            }
        }
        private void TopOnceReleaseTimer_Tick(object sender, EventArgs e)
        {
            if (_topOnceReleaseTimer == null || !_topOnceReleaseTimer.Enabled) return;
            bool sendToBack = _sendToBackAfterTopOnce;
            CancelTopOnceTopmostRelease();
            if (_isDesignMode || IsDisposed || Disposing || !IsHandleCreated)
            {
                return;
            }

            if (sendToBack)
            {
                WindowManager.SetWindowPos(Handle, WindowManager.HWND_BOTTOM, 0, 0, 0, 0,
                    WindowManager.SWP_NOMOVE | WindowManager.SWP_NOSIZE | WindowManager.SWP_NOACTIVATE);
            }
            else if (_popupUiStateService.GetZOrderMode() == PopupZOrderMode.TopOnce)
            {
                WindowManager.SetNotTopmostAboveNormal(this.Handle);
            }
        }
        private void LoadSavedLocation()
        {
            var popupState = _popupUiStateService.Load();
            int? x = popupState.PopupLocationX;
            int? y = popupState.PopupLocationY;
            if (x.HasValue && y.HasValue)
            {
                Point targetPoint = new Point(x.Value, y.Value);
                bool isVisible = false;
                foreach (var screen in Screen.AllScreens)
                {
                    if (screen.WorkingArea.Contains(targetPoint))
                    {
                        isVisible = true;
                        break;
                    }
                }
                if (isVisible)
                {
                    this.StartPosition = FormStartPosition.Manual;
                    this.Location = targetPoint;
                }
            }
        }
        private void SaveSavedLocation()
        {
            if (_isDesignMode)
            {
                return;
            }

            if (this.WindowState == FormWindowState.Normal && this.IsHandleCreated)
            {
                _popupUiStateService.SavePopupLocation(this.Location.X, this.Location.Y);
            }
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            WebHubBannerService.BannerUpdated -= HandleWebHubBannerUpdated;

            if (_isDesignMode)
            {
                base.OnFormClosing(e);
                return;
            }

            SaveSavedLocation();
            PromptExecutionSession session = _executionSession;
            if (session != null)
            {
                bool canceledByClose = session.Cancel(PromptExecutionCancellationReason.PopupClosed);
                if (canceledByClose || session.IsCanceled)
                {
                    _mainForm?.CompletePromptExecutionSession(session);
                }
            }
            if (_topOnceReleaseTimer != null)
            {
                CancelTopOnceTopmostRelease();
                _topOnceReleaseTimer.Dispose();
                _topOnceReleaseTimer = null;
            }
            base.OnFormClosing(e);
        }
        protected override void OnVisibleChanged(EventArgs e)
        {
            if (_isDesignMode)
            {
                base.OnVisibleChanged(e);
                return;
            }

            if (!this.Visible)
            {
                SaveSavedLocation();
            }
            base.OnVisibleChanged(e);
        }
        private void GenerateArgumentControls()
        {
            flowArguments.Controls.Clear();
            _argInputs.Clear();
            _focusedArgTextBox = null;
            List<string> arguments = PromptItem.GetEffectiveArguments(PendingPrompt);
            if (arguments.Count == 0) return;
            foreach (var arg in arguments)
            {
                // Container for label (to have margin/spacing)
                Label lbl = new Label();
                lbl.Text = arg;
                lbl.AutoSize = true;
                lbl.Margin = new Padding(3, 10, 3, 2);
                flowArguments.Controls.Add(lbl);
                // Container for TextBox + Button (Horizontal)
                FlowLayoutPanel row = new FlowLayoutPanel();
                row.FlowDirection = FlowDirection.LeftToRight;
                row.WrapContents = false;
                row.Width = Math.Max(120, GetArgumentInputWidth() - SystemInformation.VerticalScrollBarWidth - 8);
                row.Height = 28;
                row.Margin = new Padding(0);
                TextBox txt = new TextBox();
                txt.Width = Math.Max(80, row.Width - 42);
                txt.Name = $"txtArg_{arg}";
                txt.GotFocus += (s, ev) => { _focusedArgTextBox = txt; };
                txt.TextChanged += (s, ev) => RefreshBeforeDisplay();
                _argInputs[arg] = txt;
                Button btnCap = new Button();
                btnCap.Text = "??"; // Image only as requested
                btnCap.Width = 30;
                btnCap.Height = 23;
                btnCap.Tag = arg;
                btnCap.FlatStyle = FlatStyle.Flat;
                btnCap.Click += BtnCap_Click;
                row.Controls.Add(txt);
                row.Controls.Add(btnCap);
                flowArguments.Controls.Add(row);
            }

            UpdateArgumentControlLayout(GetArgumentInputWidth());
        }

        public void SetArgumentValues(IDictionary<string, string> values)
        {
            if (values == null)
            {
                return;
            }

            foreach (var pair in values)
            {
                TextBox target = null;
                if (!_argInputs.TryGetValue(pair.Key, out target))
                {
                    string matchedKey = _argInputs.Keys.FirstOrDefault(key => string.Equals(key, pair.Key, StringComparison.OrdinalIgnoreCase));
                    if (!string.IsNullOrEmpty(matchedKey))
                    {
                        target = _argInputs[matchedKey];
                    }
                }

                if (target != null)
                {
                    target.Text = pair.Value ?? string.Empty;
                }

                string argumentName = (pair.Key ?? string.Empty).Trim();
                if (!string.IsNullOrEmpty(argumentName) &&
                    !string.Equals(argumentName, "full text", StringComparison.OrdinalIgnoreCase))
                {
                    _displayArgumentValues[argumentName] = pair.Value ?? string.Empty;
                }
            }

            RefreshBeforeDisplay();
        }

        public bool HasAllArgumentsFilled()
        {
            return _argInputs.Count > 0 && _argInputs.Values.All(txt => !string.IsNullOrWhiteSpace(txt.Text));
        }

        public void AutoSubmitArguments()
        {
            if (_isExecutionInProgress ||
                _executionSession == null ||
                !_executionSession.IsActive ||
                !HasAllArgumentsFilled())
            {
                return;
            }

            if (btnSend.IsHandleCreated)
            {
                btnSend.BeginInvoke(new Action(() => btnSend.PerformClick()));
            }
            else
            {
                btnSend.PerformClick();
            }
        }

        private bool CanInteractWithWindow()
        {
            return !IsDisposed && !Disposing && IsHandleCreated;
        }

        private void BtnCap_Click(object sender, EventArgs e)
        {
            Button btn = sender as Button;
            string argName = btn.Tag as string;
            TextBox targetTxt = _argInputs.ContainsKey(argName) ? _argInputs[argName] : null;
            // [New] Focus target textbox so that global OCR or this specific button result flows correctly
            if (targetTxt != null)
            {
                _focusedArgTextBox = targetTxt;
                targetTxt.Focus();
            }
            // Hide popup temporarily for capture
            this.Hide(); 
            var cap = new CaptureForm();
            cap.OnCaptured = (bmp) =>
            {
                if (!CanInteractWithWindow())
                {
                    bmp.Dispose();
                    return;
                }

                try
                {
                    this.BeginInvoke(new Action(async () =>
                    {
                        try
                        {
                            string result = await _mainForm.OcrProcessingService.ExtractTextAsync(bmp);
                            if (string.IsNullOrEmpty(result))
                            {
                                return;
                            }

                            if (!string.IsNullOrEmpty(result) && result.StartsWith("Error"))
                            {
                                DiagnosticMessageBox.Show(result, "OCR 오류", MessageBoxButtons.OK, MessageBoxIcon.Error);
                                return;
                            }

                            if (targetTxt != null && !targetTxt.IsDisposed)
                            {
                                targetTxt.Text = result;
                            }
                        }
                        catch (Exception ex)
                        {
                            if (CanInteractWithWindow())
                            {
                                DiagnosticMessageBox.Show(ex.Message, "OCR Error", MessageBoxButtons.OK, MessageBoxIcon.Error, exception: ex);
                            }
                        }
                        finally
                        {
                            if (CanInteractWithWindow())
                            {
                                if (!this.Visible)
                                {
                                    this.Show();
                                }

                                this.Activate();
                                if (targetTxt != null && !targetTxt.IsDisposed && targetTxt.CanFocus)
                                {
                                    targetTxt.Focus();
                                }
                            }
                        }
                    }));
                }
                catch (InvalidOperationException)
                {
                    bmp.Dispose();
                }
            };
            cap.Show(); 
        }
        private async void btnSend_Click(object sender, EventArgs e)
        {
            PromptExecutionSession session = _executionSession;
            if (PendingPrompt == null ||
                _isExecutionInProgress ||
                session == null ||
                !session.IsActive)
            {
                return;
            }

            _isExecutionInProgress = true;
            btnSend.Enabled = false;
            OriginalFullText = GetCurrentFullTextValue();
            Dictionary<string, string> argumentValues = BuildCurrentDisplayArgumentValues();
            string finalPrompt;
            string resolvedSystemPrompt;
            try
            {
                if (PromptItem.UsesReservedParameter(PendingPrompt, "pin"))
                {
                    argumentValues = new Dictionary<string, string>(
                        await _mainForm.ResolveReservedArgumentsAsync(PendingPrompt, argumentValues, session.CancellationToken),
                        StringComparer.OrdinalIgnoreCase);
                    session.ThrowIfCancellationRequested();
                    SetArgumentValues(argumentValues);
                }
                resolvedSystemPrompt = SystemPromptCatalog.Resolve(PendingPrompt, _mainForm.CurrentServerSettings);
                finalPrompt = PromptItem.RenderPrompt(
                    PendingPrompt.Prompt,
                    OriginalText,
                    OriginalFullText,
                    PendingPrompt.RagContent,
                    argumentValues,
                    _argInputs.ToDictionary(pair => pair.Key, pair => pair.Value.Text));
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog(
                    "Prompt execution failed - Build prompt message",
                    $"Prompt: {PendingPrompt?.Title}\n{ex}");
                DiagnosticMessageBox.Show("프롬프트를 준비하지 못했습니다: " + ex.Message, "실행 실패", exception: ex);
                _isExecutionInProgress = false;
                btnSend.Enabled = true;
                button2.Enabled = true;
                _mainForm?.CompletePromptExecutionSession(session);
                if (ReferenceEquals(_executionSession, session))
                {
                    _executionSession = null;
                }
                return;
            }
            RefreshBeforeDisplay(OriginalFullText);
            ShowBeforeTextArea();
            var newEntry = BuildInitialHistoryEntry(finalPrompt, resolvedSystemPrompt, argumentValues);
            ResetCurrentExecutionState(newEntry);
            SetLoadingState();
            OpenAiApiResponse response = null;
            try
            {
                session.ThrowIfCancellationRequested();
                _mainForm.ShowTrayNotification("시작", $"'{PendingPrompt.Title}' 프롬프트 전송 시작...");

                System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                response = await _mainForm.ExecuteApiWithToolLoop(
                    finalPrompt,
                    PendingPrompt,
                    session.CancellationToken);
                sw.Stop();
                session.ThrowIfCancellationRequested();

                if (response != null && response.Choices != null && response.Choices.Count > 0)
                {
                    string result = response.Choices[0].Message.Content;
                    string processedResult = _mainForm.PromptService.ApplyResponseStrategy(result, _mainForm.CurrentServerSettings);
                    Exception autoAppendException = null;
                    FollowingActionExecutionPlan followingAction = await _mainForm.ResolveFollowingActionPlanAsync(
                        PendingPrompt,
                        OriginalText,
                        processedResult,
                        session.CancellationToken);
                    session.ThrowIfCancellationRequested();
                    try
                    {
                        await _mainForm.PerformAutoAppendAsync(
                            OriginalText,
                            processedResult,
                            followingAction.ActionType,
                            false,
                            _pasteTargetWindowHandle,
                            _pasteTargetFocusedHandle,
                            session);
                        followingAction.PostActionExecuted = await _mainForm.PerformFollowingActionPostActionAsync(
                            followingAction,
                            PendingPrompt.Title,
                            _pasteTargetWindowHandle,
                            _pasteTargetFocusedHandle,
                            session);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception appendEx)
                    {
                        autoAppendException = appendEx;
                        LoggingService.AppendToLog(
                            "Prompt execution failed - Apply result",
                            $"Prompt: {PendingPrompt?.Title}\nAction: Auto append or following action\n{appendEx}");
                    }
                    followingAction.ApplyToHistory(newEntry);

                    _mainForm.BeginPromptExecutionCommitOrThrow(session);
                    session.ThrowIfCancellationRequested();
                    FinalizeWithResponse(newEntry, processedResult, response.RawJson, null, response.FullTranscript, null, response, sw.ElapsedMilliseconds);
                    if (autoAppendException != null)
                    {
                        AddSupplementalErrorHistoryEntry(newEntry, "Auto Append Error", autoAppendException.Message);
                    }
                    if (autoAppendException == null &&
                        !string.IsNullOrEmpty(PendingPrompt.CreatorId) &&
                        !string.IsNullOrEmpty(_mainForm.CurrentServerSettings.PromptHubUrl))
                    {
                        var hub = new RuntimeHubClient(_mainForm.CurrentServerSettings.PromptHubUrl);
                        hub.RecordUsageInBackground(
                            PendingPrompt.Id,
                            PendingPrompt.CreatorId,
                            _mainForm.CurrentServerSettings.UserId,
                            session.CancellationToken);
                    }
                }
                else
                {
                    LoggingService.AppendToLog(
                        "Prompt execution failed - Apply API response",
                        $"Reason: API response did not include choices.\nRaw response:\n{response?.RawJson}");
                    _mainForm.BeginPromptExecutionCommitOrThrow(session);
                    session.ThrowIfCancellationRequested();
                    FinalizeWithError(newEntry, "Error", "No response from API");
                }
            }
            catch (OperationCanceledException ex)
            {
                if (!session.CancellationToken.IsCancellationRequested)
                {
                    try
                    {
                        _mainForm.BeginPromptExecutionCommitOrThrow(session);
                        FinalizeWithError(newEntry, "Error", ex.Message, response?.RawJson, response?.FullTranscript);
                    }
                    catch (OperationCanceledException)
                    {
                    }
                }
            }
            catch (PromptExecutionException ex)
            {
                response = ex.Response ?? response;
                LoggingService.AppendToLog(
                    "Prompt execution failed - Popup prompt",
                    ex.ToString());
                try
                {
                    _mainForm.BeginPromptExecutionCommitOrThrow(session);
                    session.ThrowIfCancellationRequested();
                    FinalizeWithError(newEntry, "Error", ex.Message, response?.RawJson, response?.FullTranscript);
                }
                catch (OperationCanceledException)
                {
                }
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog(
                    "Prompt execution failed - Popup prompt",
                    ex.ToString());
                try
                {
                    _mainForm.BeginPromptExecutionCommitOrThrow(session);
                    session.ThrowIfCancellationRequested();
                    FinalizeWithError(newEntry, "Error", ex.Message, response?.RawJson, response?.FullTranscript);
                }
                catch (OperationCanceledException)
                {
                }
            }
            finally
            {
                _mainForm?.CompletePromptExecutionSession(session);
                if (ReferenceEquals(_executionSession, session))
                {
                    _executionSession = null;
                }
                _isExecutionInProgress = false;
                if (!btnSend.IsDisposed)
                {
                    btnSend.Enabled = true;
                }
                UpdateRetryButtonState();
            }
        }

        private PromptItem ResolvePromptForRetry(HistoryItem item)
        {
            if (item == null)
            {
                return PendingPrompt;
            }

            Guid promptId;
            bool hasPromptId = Guid.TryParse(item.ExecutedPrompt_Id, out promptId);
            PromptItem savedPrompt = hasPromptId
                ? _mainForm?.SettingsService.LoadPrompts()?.FirstOrDefault(prompt => prompt.Id == promptId)
                : null;
            if (savedPrompt != null)
                return savedPrompt;
            if (hasPromptId && PendingPrompt != null && PendingPrompt.Id == promptId)
            {
                return PendingPrompt;
            }

            if ((_allPrompts == null || _allPrompts.Count == 0) && _mainForm?.SettingsService != null)
            {
                _allPrompts = _mainForm.SettingsService.LoadPrompts();
            }

            PromptItem matchedPrompt = null;
            if (hasPromptId)
            {
                matchedPrompt = _allPrompts?.FirstOrDefault(prompt => prompt.Id == promptId);
            }

            if (matchedPrompt == null && !string.IsNullOrWhiteSpace(item.ExecutedPrompt_Title))
            {
                matchedPrompt = _allPrompts?.FirstOrDefault(prompt =>
                    string.Equals(prompt.Title, item.ExecutedPrompt_Title, StringComparison.OrdinalIgnoreCase));
            }

            if (matchedPrompt != null)
            {
                return matchedPrompt;
            }
            List<string> fallbackTools = item.ExecutedPrompt_AllowedTools == null
                ? new List<string>()
                : new List<string>(item.ExecutedPrompt_AllowedTools);
            bool fallbackToolNone = !item.ExecutedPrompt_ToolPolicyCaptured || fallbackTools.Count == 0;


            var fallback = new PromptItem
            {
                Title = item.ExecutedPrompt_Title ?? "Retry",
                Prompt = item.ExecutedPrompt_Template ?? item.ExecutedPrompt_Content ?? string.Empty,
                CreatorId = item.ExecutedPrompt_CreatorId ?? string.Empty,
                SystemPrompt = item.SystemPrompt ?? string.Empty,
                ReasoningEffort = item.ReasoningEffort,
                EnableThinking = item.EnableThinking,
                ToolNone = fallbackToolNone,
                Tools = fallbackTools,
                ActionType = PromptActionType.None
            };

            if (hasPromptId)
            {
                fallback.Id = promptId;
            }

            return fallback;
        }

        private HistoryItem BuildInitialHistoryEntry(string finalPrompt, string resolvedSystemPrompt, Dictionary<string, string> argumentValues)
        {
            var factory = new PromptHistoryEntryFactory(_mainForm.CurrentServerSettings, _mainForm.SettingsService);
            return factory.CreateInitial(PendingPrompt, finalPrompt, resolvedSystemPrompt, argumentValues, IsAutoMode, OriginalText, OriginalFullText);
        }

        private HistoryItem BuildRetryHistoryEntry(HistoryItem sourceItem, PromptItem prompt, string finalPrompt)
        {
            var factory = new PromptHistoryEntryFactory(_mainForm?.CurrentServerSettings, _mainForm?.SettingsService);
            return factory.CreateRetry(sourceItem, prompt, finalPrompt, OriginalText, OriginalFullText);
        }

        private void UpdateRetryButtonState()
        {
            if (button2 == null || button2.IsDisposed)
            {
                return;
            }

            var item = GetCurrentHistoryItem();
            button2.Enabled = !_isExecutionInProgress &&
                              _mainForm != null &&
                              item != null &&
                              !string.IsNullOrWhiteSpace(item.ExecutedPrompt_Content);
        }

        private async void button2_Click(object sender, EventArgs e)
        {
            if (_isExecutionInProgress)
            {
                return;
            }

            var sourceItem = GetCurrentHistoryItem();
            if (sourceItem == null || string.IsNullOrWhiteSpace(sourceItem.ExecutedPrompt_Content))
            {
                DiagnosticMessageBox.Show("재시도할 2차 프롬프트 payload가 없습니다.", "알림", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (_mainForm == null)
            {
                DiagnosticMessageBox.Show("메인 폼 연결을 찾을 수 없어 재시도할 수 없습니다.", "알림", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string finalPrompt = sourceItem.ExecutedPrompt_Content;
            PromptItem prompt = ResolvePromptForRetry(sourceItem);
            HistoryItem retryEntry;
            try { retryEntry = BuildRetryHistoryEntry(sourceItem, prompt, finalPrompt); }
            catch (InvalidOperationException ex)
            {
                DiagnosticMessageBox.Show(ex.Message, "재시도 실패", exception: ex);
                return;
            }
            int insertAfterIndex = HistoryService.Instance.GetHistoryIndex(sourceItem.Id);
            string previousRetryText = button2.Text;
            PromptExecutionSession session = _mainForm.BeginPromptExecutionSession();
            AttachExecutionSession(session);

            _isExecutionInProgress = true;
            btnSend.Enabled = false;
            button2.Enabled = false;
            button2.Text = "재시도 중...";
            ResetCurrentExecutionState(retryEntry);
            RefreshBeforeDisplay(retryEntry.FullText);
            SetLoadingState();

            OpenAiApiResponse response = null;
            try
            {
                _mainForm.ShowTrayNotification("재시도", $"'{retryEntry.ExecutedPrompt_Title}' 프롬프트 재전송 시작...");

                System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                response = await _mainForm.ExecuteApiWithToolLoop(
                    finalPrompt,
                    prompt,
                    session.CancellationToken);
                sw.Stop();
                session.ThrowIfCancellationRequested();

                _historyIndex = insertAfterIndex;
                if (response != null && response.Choices != null && response.Choices.Count > 0)
                {
                    string result = response.Choices[0].Message.Content;
                    string processedResult = _mainForm.PromptService.ApplyResponseStrategy(result, _mainForm.CurrentServerSettings);
                    // Retry refreshes the result and its presentation policy, without repeating external actions.
                    FollowingActionExecutionPlan followingAction = await _mainForm.ResolveFollowingActionPlanAsync(
                        prompt, retryEntry.SelectedText, processedResult, session.CancellationToken);
                    session.ThrowIfCancellationRequested();
                    followingAction.ApplyToHistory(retryEntry);
                    _mainForm.BeginPromptExecutionCommitOrThrow(session);
                    session.ThrowIfCancellationRequested();
                    FinalizeWithResponse(retryEntry, processedResult, response.RawJson, null, response.FullTranscript, null, response, sw.ElapsedMilliseconds);

                    if (prompt != null &&
                        !string.IsNullOrEmpty(prompt.CreatorId) &&
                        !string.IsNullOrEmpty(_mainForm.CurrentServerSettings.PromptHubUrl))
                    {
                        var hub = new RuntimeHubClient(_mainForm.CurrentServerSettings.PromptHubUrl);
                        hub.RecordUsageInBackground(
                            prompt.Id,
                            prompt.CreatorId,
                            _mainForm.CurrentServerSettings.UserId,
                            session.CancellationToken);
                    }
                }
                else
                {
                    LoggingService.AppendToLog(
                        "Prompt execution failed - Apply API response",
                        $"Reason: API response did not include choices.\nRaw response:\n{response?.RawJson}");
                    _mainForm.BeginPromptExecutionCommitOrThrow(session);
                    session.ThrowIfCancellationRequested();
                    FinalizeWithError(retryEntry, "Error", "No response from API");
                }
            }
            catch (OperationCanceledException ex)
            {
                if (!session.CancellationToken.IsCancellationRequested)
                {
                    try
                    {
                        _mainForm.BeginPromptExecutionCommitOrThrow(session);
                        _historyIndex = insertAfterIndex;
                        FinalizeWithError(retryEntry, "Error", ex.Message, response?.RawJson, response?.FullTranscript);
                    }
                    catch (OperationCanceledException)
                    {
                    }
                }
            }
            catch (PromptExecutionException ex)
            {
                response = ex.Response ?? response;
                LoggingService.AppendToLog(
                    "Prompt execution failed - Popup prompt",
                    ex.ToString());
                try
                {
                    _mainForm.BeginPromptExecutionCommitOrThrow(session);
                    session.ThrowIfCancellationRequested();
                    _historyIndex = insertAfterIndex;
                    FinalizeWithError(retryEntry, "Error", ex.Message, response?.RawJson, response?.FullTranscript);
                }
                catch (OperationCanceledException)
                {
                }
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog(
                    "Prompt execution failed - Popup prompt",
                    ex.ToString());
                try
                {
                    _mainForm.BeginPromptExecutionCommitOrThrow(session);
                    session.ThrowIfCancellationRequested();
                    _historyIndex = insertAfterIndex;
                    FinalizeWithError(retryEntry, "Error", ex.Message, response?.RawJson, response?.FullTranscript);
                }
                catch (OperationCanceledException)
                {
                }
            }
            finally
            {
                _mainForm?.CompletePromptExecutionSession(session);
                if (ReferenceEquals(_executionSession, session))
                {
                    _executionSession = null;
                }
                _isExecutionInProgress = false;
                if (!btnSend.IsDisposed)
                {
                    btnSend.Enabled = true;
                }
                if (button2 != null && !button2.IsDisposed)
                {
                    button2.Text = previousRetryText;
                }
                UpdateRetryButtonState();
            }
        }

        public bool TryFillFocusedArgument(string text)
        {
            if (_focusedArgTextBox != null && !_focusedArgTextBox.IsDisposed && _focusedArgTextBox.Visible)
            {
                _focusedArgTextBox.Text = text;
                return true;
            }
            // If none focused but only one arg exists, maybe fill that?
            if (_argInputs.Count == 1)
            {
                var onlyTxt = _argInputs.Values.First();
                onlyTxt.Text = text;
                return true;
            }
            return false;
        }
        private void btnCopyResult_Click(object sender, EventArgs e)
        {
            string copyText = null;
            var currentItem = GetCurrentHistoryItem();
            if (currentItem != null && !string.IsNullOrEmpty(currentItem.ReplacementText))
            {
                copyText = currentItem.ReplacementText;
            }
            else if (!string.IsNullOrEmpty(ReplacementText))
            {
                copyText = ReplacementText;
            }
            else
            {
                copyText = txtAfter.Text;
            }

            if (!string.IsNullOrEmpty(copyText))
            {
                ClipboardController.SetText(copyText);
                DiagnosticMessageBox.Show("복사되었습니다.", "알림", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
        public void ResetAndShow()
        {
            if (!string.IsNullOrEmpty(_currentHistoryItemId))
            {
                DisplayCurrentHistoryItem();
            }
            this.Show();
        }
        private void UpdateTopMostUI()
        {
            if (_isDesignMode)
            {
                return;
            }

            UpdateWindowZOrder(false, _pasteTargetWindowHandle, _pasteTargetFocusedHandle);
            var zMode = _popupUiStateService.GetZOrderMode();
            switch (zMode)
            {
                case PopupZOrderMode.TopOnce: btnToggleTopMost.Text = "한 번만 가장 위에"; break;
                case PopupZOrderMode.AlwaysOnTop: btnToggleTopMost.Text = "항상위에:켜짐"; break;
                case PopupZOrderMode.BehindActive: btnToggleTopMost.Text = "활성창 바로 뒤에서 팝업"; break;
                case PopupZOrderMode.AlwaysOff: btnToggleTopMost.Text = "항상위에:꺼짐"; break;
            }
        }

        private void PreserveFrontAfterUserZOrderChange()
        {
            if (_isDesignMode || IsDisposed || Disposing || !IsHandleCreated)
            {
                return;
            }

            PopupZOrderMode zMode = _popupUiStateService.GetZOrderMode();
            if (zMode == PopupZOrderMode.AlwaysOnTop || zMode == PopupZOrderMode.TopOnce)
            {
                return;
            }

            WindowManager.SetNotTopmostAboveNormal(Handle);
            Activate();
        }

        public void PulseTopOnceAfterExternalAction()
        {
            if (_skipResultPopup || _isDesignMode || IsDisposed || Disposing)
            {
                return;
            }

            if (InvokeRequired)
            {
                BeginInvoke(new Action(PulseTopOnceAfterExternalAction));
                return;
            }

            if (_popupUiStateService.GetZOrderMode() != PopupZOrderMode.TopOnce)
            {
                return;
            }

            if (!Visible)
            {
                Show();
            }

            if (!IsHandleCreated)
            {
                return;
            }

            WindowManager.SetTopmostAboveAll(Handle);
            ScheduleTopOnceTopmostRelease();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                if (_isDesignMode)
                {
                    return base.CreateParams;
                }

                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00040000;
                return cp;
            }
        }
        protected override bool ShowWithoutActivation
        {
            get { return _isDesignMode ? base.ShowWithoutActivation : true; }
        }
        public void DisplayCurrentHistoryItem()
        {
            var _history = HistoryService.Instance.GetHistory();
            if (_historyIndex < 0 || _historyIndex >= _history.Count) return;
            var item = _history[_historyIndex];
            _currentHistoryItemId = item.Id;
            OriginalText = item.SelectedText;
            OriginalFullText = item.FullText;
            ReplacementText = item.ReplacementText;
            PendingPrompt = ResolvePromptForRetry(item);
            _displayArgumentValues.Clear();
            foreach (KeyValuePair<string, string> pair in PromptArgumentValues.Copy(item.ArgumentValues))
            {
                _displayArgumentValues[pair.Key] = pair.Value;
            }
            ApplyCombinedTextLabels();
            ShowBeforeTextArea();
            txtBefore.Text = PromptArgumentDisplayFormatter.Build(
                PendingPrompt,
                item.SelectedText,
                PendingPrompt == null ? string.Empty : PendingPrompt.RagContent,
                _displayArgumentValues);
            txtAfter.Text = PromptArgumentDisplayFormatter.NormalizeValue(item.ReplacementText);
            txtAfter.SelectionLength = 0;
            this.Refresh();
            string titlePrefix = item.IsAutoMode ? "[자동]" : "[수동]";
            this.Text = $"{titlePrefix} {item.ExecutedPrompt_Title}";
            txtPromptContent.Text = !string.IsNullOrEmpty(item.ExecutedPrompt_Template) ? item.ExecutedPrompt_Template : item.ExecutedPrompt_Content;
            lblPromptTitle.Text = item.IsAutoMode ? $"AI 선택: {item.ExecutedPrompt_Title}" : "수동 실행";
            UpdateLikeButtonState(item);
            RefreshHistoryNavigationState();
            DisplayExecutionMetrics();
            UpdateRetryButtonState();
            ApplyResponsiveLayout();
        }

        private void DisplayExecutionMetrics()
        {
            if (_lblConfigDisp == null || _lblMetricsDisp == null || _rtbReasoningLogs == null)
            {
                return;
            }

            var item = GetCurrentHistoryItem();
            if (item == null) return;

            _lblConfigDisp.Text = PromptHistoryDisplayFormatter.FormatConfiguration(item);
            _lblMetricsDisp.Text = PromptHistoryDisplayFormatter.FormatMetrics(item);

            if (_lblFollowingActionDisp != null)
            {
                string followingActionText = PromptHistoryDisplayFormatter.BuildFollowingAction(item);
                _lblFollowingActionDisp.Text = followingActionText;
                _lblFollowingActionDisp.Visible = !string.IsNullOrWhiteSpace(followingActionText);
            }

            _rtbReasoningLogs.Text = PromptHistoryDisplayFormatter.BuildDetails(item);
            _rtbReasoningLogs.Visible = true;
        }

        private void InitializeEnhancedUI()
        {
            // Panel 1: Execution Details
            _rtbToolLogs = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                Font = new Font("Consolas", 9F),
                BackColor = Color.White,
                Visible = false // Hidden as per instructions
            };
            _rtbReasoningLogs = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 8.5F),
                BackColor = Color.FromArgb(245, 245, 245),
                Visible = true
            };
            
            _lblConfigDisp = new Label { Dock = DockStyle.Top, Height = 20, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.DimGray, Font = new Font(this.Font.FontFamily, 8.5F) };
            _lblMetricsDisp = new Label { Dock = DockStyle.Top, Height = 20, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.DimGray, Font = new Font(this.Font.FontFamily, 8.5F) };
            _lblFollowingActionDisp = new Label { Dock = DockStyle.Top, Height = 58, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.FromArgb(45, 45, 45), Font = new Font(this.Font.FontFamily, 8.5F), AutoEllipsis = false, Visible = false };

            if (panel1 != null)
            {
                panel1.SuspendLayout();
                panel1.Controls.Clear();
                
                // Add in specific order to guarantee layout
                panel1.Controls.Add(_rtbReasoningLogs);
                panel1.Controls.Add(_lblFollowingActionDisp);
                panel1.Controls.Add(_lblMetricsDisp);
                panel1.Controls.Add(_lblConfigDisp);
                
                // Ensure labels are on top and logs fill the remaining space
                _lblConfigDisp.BringToFront();
                _lblMetricsDisp.BringToFront();
                _lblFollowingActionDisp.BringToFront();
                _rtbReasoningLogs.SendToBack();
                
                panel1.ResumeLayout();
            }

            // Panel 2: WebHub Banner
            _pbWebHubBanner = new PictureBox
            {
                Dock = DockStyle.Fill,
                SizeMode = PictureBoxSizeMode.StretchImage,
                Cursor = Cursors.Hand
            };
            _pbWebHubBanner.Click += (s, e) =>
            {
                if (_mainForm?.CurrentServerSettings?.PromptHubUrl != null)
                {
                    string target = _mainForm.CurrentServerSettings.PromptHubUrl.TrimEnd('/');
                    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = target, UseShellExecute = true }); }
                    catch { }
                }
            };

            if (panel2 != null)
            {
                panel2.Controls.Add(_pbWebHubBanner);
                WebHubBannerService.BannerUpdated += HandleWebHubBannerUpdated;
                LoadWebHubBanner();
            }
        }

        private void ConfigureResponsiveLayout()
        {
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = true;
            MinimizeBox = true;
            MinimumSize = new Size(980, 680);
            ClientSizeChanged += (s, e) => ApplyResponsiveLayout();
        }

        private void ApplyResponsiveLayout()
        {
            if (!_useResponsiveLayout || _isDesignMode || IsDisposed)
            {
                return;
            }

            SuspendLayout();
            try
            {
                const int margin = 12;
                const int gap = 8;
                int footerHeight = Math.Max(btnClose.Height, btnSend.Height);
                int availableHeight = Math.Max(360, ClientSize.Height - (margin * 2) - footerHeight - (gap * 2));
                int topSectionHeight = Math.Max(180, Math.Min(320, availableHeight / 3));
                int bodyTop = margin + topSectionHeight + gap;
                int bodyHeight = Math.Max(180, availableHeight - topSectionHeight - gap);
                int footerY = bodyTop + bodyHeight + gap;
                int sideWidth = Math.Max(280, Math.Min(360, ClientSize.Width / 4));
                int promptWidth = Math.Max(320, ClientSize.Width - (margin * 2) - gap - sideWidth);
                int sideX = margin + promptWidth + gap;
                int sideWidthActual = Math.Max(200, ClientSize.Width - sideX - margin);

                int titleHeight = Math.Max(lblPromptTitle.PreferredHeight, 20);
                lblPromptTitle.SetBounds(margin, margin, promptWidth, titleHeight);
                txtPromptContent.SetBounds(margin, lblPromptTitle.Bottom + 4, promptWidth, Math.Max(120, topSectionHeight - titleHeight - 4));

                int navButtonWidth = Math.Max(96, (sideWidthActual - gap) / 2);
                btnBack.SetBounds(sideX, txtPromptContent.Top, navButtonWidth, btnBack.Height);
                btnForward.SetBounds(btnBack.Right + gap, txtPromptContent.Top, sideWidthActual - navButtonWidth - gap, btnForward.Height);

                int sideCursorY = btnBack.Bottom + gap;
                if (btnLike.Visible)
                {
                    btnLike.SetBounds(sideX, sideCursorY, sideWidthActual, btnLike.Height);
                    sideCursorY = btnLike.Bottom + gap;
                }

                if (btnForumWrite.Visible)
                {
                    btnForumWrite.SetBounds(sideX, sideCursorY, sideWidthActual, btnForumWrite.Height);
                    sideCursorY = btnForumWrite.Bottom + gap;
                }

                int sideBottom = margin + topSectionHeight;
                int remainingSideHeight = Math.Max(120, sideBottom - sideCursorY);
                int bannerHeight = Math.Max(60, Math.Min(110, remainingSideHeight / 3));
                panel2.SetBounds(sideX, sideCursorY, sideWidthActual, bannerHeight);
                panel1.SetBounds(sideX, panel2.Bottom + gap, sideWidthActual, Math.Max(60, sideBottom - panel2.Bottom - gap));

                if (flowArguments.Visible && btnSend.Visible)
                {
                    UpdateArgumentControlLayout(GetArgumentInputWidth());
                }

                int tableX = margin;
                int tableWidth = Math.Max(360, ClientSize.Width - tableX - margin);
                tableLayoutPanel1.SetBounds(tableX, bodyTop, tableWidth, bodyHeight);

                int buttonX = ClientSize.Width - margin;
                PositionFooterButton(btnClose, ref buttonX, footerY, gap);
                PositionFooterButton(btnCopyResult, ref buttonX, footerY, gap);
                PositionFooterButton(btnCopyLog, ref buttonX, footerY, gap);
                PositionFooterButton(btnCopyPromptEnhance, ref buttonX, footerY, gap);
                PositionFooterButton(btnToggleTopMost, ref buttonX, footerY, gap);

                AutoScrollMinSize = new Size(Math.Max(980, tableLayoutPanel1.Right + margin), footerY + footerHeight + margin);
            }
            finally
            {
                ResumeLayout(true);
            }
        }

        private static void PositionFooterButton(Control control, ref int cursorX, int y, int gap)
        {
            cursorX -= control.Width;
            control.Location = new Point(cursorX, y);
            cursorX -= gap;
        }

        private void UpdateArgumentControlLayout(int availableWidth)
        {
            int rowWidth = Math.Max(120, availableWidth - SystemInformation.VerticalScrollBarWidth - 8);
            foreach (Control control in flowArguments.Controls)
            {
                if (control is FlowLayoutPanel row)
                {
                    row.Width = rowWidth;
                    foreach (Control child in row.Controls)
                    {
                        if (child is TextBox txt)
                        {
                            txt.Width = Math.Max(80, rowWidth - 42);
                        }
                    }
                }
            }
        }

        private void LoadWebHubBanner()
        {
            if (TryLoadBannerImage(WebHubBannerService.GetCachedBannerPath()))
            {
                return;
            }

            TryLoadBannerImage(WebHubBannerService.GetBundledBannerPath());
        }

        private void HandleWebHubBannerUpdated(object sender, EventArgs e)
        {
            if (IsDisposed)
            {
                return;
            }

            if (InvokeRequired)
            {
                BeginInvoke(new Action(LoadWebHubBanner));
                return;
            }

            LoadWebHubBanner();
        }

        private bool TryLoadBannerImage(string bannerPath)
        {
            return WebHubBannerService.TryLoadImage(bannerPath, ReplaceBannerImage);
        }

        private void ReplaceBannerImage(Image nextImage)
        {
            if (_pbWebHubBanner == null)
            {
                nextImage?.Dispose();
                return;
            }

            Image previousImage = _pbWebHubBanner.Image;
            _pbWebHubBanner.Image = nextImage;
            previousImage?.Dispose();
        }
        public void SetLoadingState()
        {
            ReplacementText = null;
            ApplyCombinedTextLabels();
            txtAfter.Text = "AI 응답 수신 중...";
            UpdateRetryButtonState();
        }
        private void CommitFinalizedHistoryEntry(HistoryItem entry)
        {
            if (entry == null)
            {
                return;
            }

            AddToHistory(entry);
            if (!this.IsDisposed)
            {
                DisplayCurrentHistoryItem();
            }
        }

        private HistoryItem BuildSupplementalHistoryEntry(HistoryItem sourceEntry)
        {
            return PromptHistoryEntryFactory.CreateSupplemental(sourceEntry);
        }

        public void AddSupplementalErrorHistoryEntry(HistoryItem sourceEntry, string label, string error, string rawJson = null, string fullTranscript = null, string firstCallJson = null, string firstCallTranscript = null, string secondCallJson = null, string secondCallTranscript = null)
        {
            var errorEntry = BuildSupplementalHistoryEntry(sourceEntry);
            PopulateErrorEntry(errorEntry, label, error, rawJson, fullTranscript, firstCallJson, firstCallTranscript, secondCallJson, secondCallTranscript);

            int insertAfterIndex = HistoryService.Instance.GetHistoryIndex(sourceEntry?.Id ?? _currentHistoryItemId);
            HistoryService.Instance.AddToHistory(errorEntry, insertAfterIndex);

            if (!this.IsDisposed)
            {
                RefreshHistoryNavigationState();
            }
        }

        private void PopulateErrorEntry(HistoryItem entry, string label, string error, string rawJson = null, string fullTranscript = null, string firstCallJson = null, string firstCallTranscript = null, string secondCallJson = null, string secondCallTranscript = null)
        {
            if (entry == null)
            {
                return;
            }

            string errorMsg = $"{label}: {error}";
            if (!string.IsNullOrEmpty(rawJson)) entry.RawJsonResponse = rawJson;
            if (!string.IsNullOrEmpty(firstCallJson)) entry.RawJsonResponse1 = firstCallJson;
            if (!string.IsNullOrEmpty(fullTranscript)) entry.FullTranscript = fullTranscript;
            if (!string.IsNullOrEmpty(firstCallTranscript)) entry.FullTranscript1 = firstCallTranscript;
            if (!string.IsNullOrEmpty(secondCallJson)) entry.RawJsonResponse1 = secondCallJson;
            if (!string.IsNullOrEmpty(secondCallTranscript)) entry.FullTranscript1 = secondCallTranscript;
            entry.ReplacementText = errorMsg;
        }

        private void PopulateResponseEntry(HistoryItem entry, string newText, string rawJson, string firstCallJson = null, string fullTranscript = null, string firstCallTranscript = null, OpenAiApiResponse response = null, long executionTimeMs = -1)
        {
            if (entry == null)
            {
                return;
            }

            string normalizedText = newText.Replace("\r\n", "\n").Replace("\n", "\r\n");
            this.ReplacementText = normalizedText;
            if (!string.IsNullOrEmpty(rawJson)) entry.RawJsonResponse = rawJson;
            if (!string.IsNullOrEmpty(firstCallJson)) entry.RawJsonResponse1 = firstCallJson;
            if (!string.IsNullOrEmpty(fullTranscript)) entry.FullTranscript = fullTranscript;
            if (!string.IsNullOrEmpty(firstCallTranscript)) entry.FullTranscript1 = firstCallTranscript;
            entry.ReplacementText = normalizedText;

            if (response != null)
            {
                entry.ToolExecutionHistory = response.ToolExecutionHistory ?? new List<ToolExecutionRecord>();
                if (response.Usage != null)
                {
                    entry.PromptTokens = response.Usage.PromptTokens;
                    entry.CompletionTokens = response.Usage.CompletionTokens;
                    entry.TotalTokens = response.Usage.TotalTokens;
                }
                entry.UsedModel = response.Model;
                entry.ExecutedPrompt_ReasoningContent = OpenAiApiResponse.ExtractReasoningText(response);
            }

            if (executionTimeMs >= 0)
            {
                entry.TotalExecutionTimeMs = executionTimeMs;
            }
        }

        public void FinalizeWithError(HistoryItem entry, string label, string error, string rawJson = null, string fullTranscript = null, string firstCallJson = null, string firstCallTranscript = null, string secondCallJson = null, string secondCallTranscript = null)
        {
            PopulateErrorEntry(entry, label, error, rawJson, fullTranscript, firstCallJson, firstCallTranscript, secondCallJson, secondCallTranscript);
            CommitFinalizedHistoryEntry(entry);
        }

        public void FinalizeWithResponse(HistoryItem entry, string newText, string rawJson, string firstCallJson = null, string fullTranscript = null, string firstCallTranscript = null, OpenAiApiResponse response = null, long executionTimeMs = -1)
        {
            _skipResultPopup = entry?.FollowingActionPopupSkip ?? false;
            PopulateResponseEntry(entry, newText, rawJson, firstCallJson, fullTranscript, firstCallTranscript, response, executionTimeMs);
            CommitFinalizedHistoryEntry(entry);
            // Apply this completed result's policy only after the control/history refresh.
            ApplyResultPopupPresentation(entry?.FollowingActionPopupSkip ?? false);
        }

        public void UpdateWithError(string error)
        {
            if (this.IsDisposed) return;
            ReplacementText = "Error: " + error;
            ShowAfterDisplay(ReplacementText);
            DisplayExecutionMetrics();
        }

        public void UpdateWithError(string error, string historyItemId)
        {
            UpdateWithError("Error", error, null, null, null, null, null, null, historyItemId);
        }

        public void UpdateWithError(string label, string error, string historyItemId)
        {
            UpdateWithError(label, error, null, null, null, null, null, null, historyItemId);
        }

        public void UpdateWithError(string label, string error, string rawJson, string fullTranscript, string firstCallJson, string firstCallTranscript, string secondCallJson = null, string secondCallTranscript = null, string historyItemId = null)
        {
            if (this.IsDisposed) return;
            string errorMsg = $"{label}: {error}";
            string targetHistoryItemId = historyItemId ?? _currentHistoryItemId;
            var updatedEntry = UpdateStoredHistoryItem(targetHistoryItemId, entry =>
            {
                if (!string.IsNullOrEmpty(rawJson)) entry.RawJsonResponse = rawJson;
                if (!string.IsNullOrEmpty(firstCallJson)) entry.RawJsonResponse1 = firstCallJson;
                if (!string.IsNullOrEmpty(fullTranscript)) entry.FullTranscript = fullTranscript;
                if (!string.IsNullOrEmpty(firstCallTranscript)) entry.FullTranscript1 = firstCallTranscript;
                entry.ReplacementText = errorMsg;
            });

            if (updatedEntry == null)
            {
                ReplacementText = errorMsg;
                ShowAfterDisplay(errorMsg);
                DisplayExecutionMetrics();
                return;
            }

            if (IsShowingHistoryItem(targetHistoryItemId))
            {
                _historyIndex = HistoryService.Instance.GetHistoryIndex(targetHistoryItemId);
                DisplayCurrentHistoryItem();
            }
        }

        public void UpdateWithResponse(string newText, string rawJson, string firstCallJson = null, string fullTranscript = null, string firstCallTranscript = null, OpenAiApiResponse response = null, string historyItemId = null, long executionTimeMs = -1)
        {
            if (this.IsDisposed) return;
            string normalizedText = newText.Replace("\r\n", "\n").Replace("\n", "\r\n");
            this.ReplacementText = normalizedText;
            string targetHistoryItemId = historyItemId ?? _currentHistoryItemId;
            var updatedEntry = UpdateStoredHistoryItem(targetHistoryItemId, entry =>
            {
                if (!string.IsNullOrEmpty(rawJson)) entry.RawJsonResponse = rawJson;
                if (!string.IsNullOrEmpty(firstCallJson)) entry.RawJsonResponse1 = firstCallJson;
                if (!string.IsNullOrEmpty(fullTranscript)) entry.FullTranscript = fullTranscript;
                if (!string.IsNullOrEmpty(firstCallTranscript)) entry.FullTranscript1 = firstCallTranscript;
                entry.ReplacementText = normalizedText;

                if (response != null)
                {
                    entry.ToolExecutionHistory = response.ToolExecutionHistory ?? new List<ToolExecutionRecord>();
                    if (response.Usage != null)
                    {
                        entry.PromptTokens = response.Usage.PromptTokens;
                        entry.CompletionTokens = response.Usage.CompletionTokens;
                        entry.TotalTokens = response.Usage.TotalTokens;
                    }
                    entry.UsedModel = response.Model;

                    string reasoningText = OpenAiApiResponse.ExtractReasoningText(response);
                    if (!string.IsNullOrWhiteSpace(reasoningText))
                    {
                        entry.ExecutedPrompt_ReasoningContent = reasoningText;
                    }
                }

                if (executionTimeMs >= 0)
                {
                    entry.TotalExecutionTimeMs = executionTimeMs;
                }
            });

            if (updatedEntry == null)
            {
                ShowAfterDisplay(normalizedText);
                DisplayExecutionMetrics();
                return;
            }

            if (IsShowingHistoryItem(targetHistoryItemId))
            {
                _historyIndex = HistoryService.Instance.GetHistoryIndex(targetHistoryItemId);
                DisplayCurrentHistoryItem();
            }
        }

        private void cmbCorrectPrompt_SelectedIndexChanged(object sender, EventArgs e)
        {
        }
        public HistoryItem GetCurrentHistoryItem()
        {
            if (!string.IsNullOrEmpty(_currentHistoryItemId))
            {
                var currentItem = HistoryService.Instance.GetHistoryItem(_currentHistoryItemId);
                if (currentItem != null)
                {
                    return currentItem;
                }
            }

            var _history = HistoryService.Instance.GetHistory();
            if (_historyIndex >= 0 && _historyIndex < _history.Count)
            { return _history[_historyIndex]; }
            return ExecutedPrompt;
        }
        private void btnClose_Click(object sender, EventArgs e)
        {
            this.Close();
        }
        private void PopupForm_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape)
            {
                this.Close();
            }
        }
        public void btnBack_Click(object sender, EventArgs e)
        {
            if (_historyIndex > 0)
            {
                _historyIndex--;
                LoggingService.AppendToLog("사용자 동작: 히스토리 이전", $"Index: {_historyIndex}");
                DisplayCurrentHistoryItem();
            }
        }
        public void btnForward_Click(object sender, EventArgs e)
        {
            var _history = HistoryService.Instance.GetHistory();
            if (_historyIndex < _history.Count - 1)
            {
                _historyIndex++;
                LoggingService.AppendToLog("사용자 동작: 히스토리 다음", $"Index: {_historyIndex}");
                DisplayCurrentHistoryItem();
            }
        }
        private void btnToggleTopMost_Click(object sender, EventArgs e)
        {
            _popupUiStateService.CycleZOrderMode();
            UpdateTopMostUI();
            PreserveFrontAfterUserZOrderChange();
        }
        private void PopupForm_Load(object sender, EventArgs e)
        {
            if (_isDesignMode || DesignTimeHelper.IsDesignMode(this))
            {
                return;
            }

            UpdateTopMostUI();
            ApplyResponsiveLayout();
        }
#if false
        private async void btnLike_Click(object sender, EventArgs e)
        {
            var item = GetCurrentHistoryItem();
            if (item == null || string.IsNullOrEmpty(item.ExecutedPrompt_Id) || string.IsNullOrEmpty(item.ExecutedPrompt_CreatorId))
            {
                return;
            }

            try
            {
                LoggingService.AppendToLog("사용자 동작: 좋아요 클릭", $"프롬프트 ID: {item.ExecutedPrompt_Id}\n작성자 ID: {item.ExecutedPrompt_CreatorId}");
                if (!Guid.TryParse(item.ExecutedPrompt_Id, out Guid promptId))
                {
                    DiagnosticMessageBox.Show("유효하지 않은 프롬프트 ID입니다.", "오류", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                if (!string.IsNullOrEmpty(_mainForm?.CurrentServerSettings?.PromptHubUrl))
                {
                    btnLike.Enabled = false;
                    var hub = new HubService(_mainForm.CurrentServerSettings.PromptHubUrl);
                    var result = await hub.ToggleLikeAsync(promptId, item.ExecutedPrompt_CreatorId);
                    if (!result.Success)
                    {
                        DiagnosticMessageBox.Show("좋아요 상태를 변경하지 못했습니다.", "오류", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }

                    string promptHubKey = GetPromptHubKey(item);
                    if (!string.IsNullOrEmpty(promptHubKey))
                    {
                        _likedPromptStates[promptHubKey] = result.IsLiked;
                    }

                    UpdateLikeButtonState(item);
                    string message = result.IsLiked
                        ? $"좋아요가 등록되었습니다. (총 {result.LikeCount}개)"
                        : $"좋아요가 취소되었습니다. (총 {result.LikeCount}개)";
                    DiagnosticMessageBox.Show(message, "좋아요", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("PopupForm Action Error", ex.Message);
                DiagnosticMessageBox.Show($"좋아요 처리 중 오류가 발생했습니다: {ex.Message}", "오류", MessageBoxButtons.OK, MessageBoxIcon.Error, exception: ex);
            }
            finally
            {
                UpdateLikeButtonState(item);
            }

            return;
            if (item != null && !string.IsNullOrEmpty(item.ExecutedPrompt_Id))
            {
                try
                {
                    LoggingService.AppendToLog("사용자 동작: 좋아요 클릭", $"프롬프트 ID: {item.ExecutedPrompt_Id}\n작성자 ID: {item.ExecutedPrompt_CreatorId}");
                if (_mainForm?.CurrentServerSettings?.PromptHubUrl != null)
                    {
                        var hub = new HubService(_mainForm.CurrentServerSettings.PromptHubUrl);
                        await hub.RecordUsageAsync(new Guid(item.ExecutedPrompt_Id), item.ExecutedPrompt_CreatorId, _mainForm?.CurrentServerSettings?.UserId ?? "anonymous");
                        DiagnosticMessageBox.Show("좋아요가 반영되었습니다! (사용량 기록 완료)", "좋아요", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                }
                catch (Exception ex) { LoggingService.AppendToLog("PopupForm Action Error", ex.Message); }
            }
        }
#endif
        private async void btnLike_Click(object sender, EventArgs e)
        {
            var item = GetCurrentHistoryItem();
            if (item == null || string.IsNullOrEmpty(item.ExecutedPrompt_Id) || string.IsNullOrEmpty(item.ExecutedPrompt_CreatorId))
            {
                return;
            }

            try
            {
                LoggingService.AppendToLog("PopupForm Like Toggle", $"Prompt ID: {item.ExecutedPrompt_Id}\nCreator ID: {item.ExecutedPrompt_CreatorId}");
                if (!Guid.TryParse(item.ExecutedPrompt_Id, out Guid promptId))
                {
                    DiagnosticMessageBox.Show("Invalid prompt ID.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                string hubUrl = _mainForm?.CurrentServerSettings?.PromptHubUrl;
                string cacheKey = BuildLikeStateCacheKey(item);
                bool currentLikeState = !string.IsNullOrEmpty(cacheKey) && _likeStateCache.TryGetValue(cacheKey, out bool cachedLike) && cachedLike;
                bool desiredLikeState = !currentLikeState;
                btnLike.Enabled = false;
                var hub = new RuntimeHubClient(hubUrl);
                string userId = _mainForm?.CurrentServerSettings?.UserId;
                var result = await hub.SetLikeStateAsync(promptId, item.ExecutedPrompt_CreatorId, userId, desiredLikeState);
                if (!result.Success)
                {
                    LoggingService.AppendToLog(
                        "Prompt Hub Like Update Failed",
                        result.ToDiagnosticString());
                    DiagnosticMessageBox.Show(
                        result.Message,
                        "Error",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning, exception: result.Exception, details: result.ToDiagnosticString());
                    return;
                }

                if (!string.IsNullOrEmpty(cacheKey))
                {
                    _likeStateCache[cacheKey] = result.Value.IsLiked;
                }
                UpdateLikeButtonState(item);
                string message = result.Value.IsLiked
                    ? $"Like added. (Total {result.Value.LikeCount})"
                    : $"Like removed. (Total {result.Value.LikeCount})";
                DiagnosticMessageBox.Show(message, "Like", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("PopupForm Action Error", ex.Message);
                DiagnosticMessageBox.Show($"Like toggle failed: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error, exception: ex);
            }
            finally
            {
                UpdateLikeButtonState(item);
            }
        }

        private void btnForumWrite_Click(object sender, EventArgs e)
        {
            var item = GetCurrentHistoryItem();
            if (item != null && !string.IsNullOrEmpty(item.ExecutedPrompt_Id))
            {
                string hubUrl = _mainForm?.CurrentServerSettings?.PromptHubUrl;
                if (!string.IsNullOrEmpty(hubUrl))
                {
                    string targetUrl = $"{hubUrl.TrimEnd('/')}/#forum-write?creator={Uri.EscapeDataString(item.ExecutedPrompt_CreatorId ?? "")}&id={item.ExecutedPrompt_Id}";
                    System.Diagnostics.Process.Start(targetUrl);
                }
            }
        }
        private async void btnCopyPromptEnhance_Click(object sender, EventArgs e)
        {
            try
            {
                var item = GetCurrentHistoryItem() ?? new HistoryItem();
                PromptItem promptItem = ResolvePromptForRetry(item);
                string logSection = BuildPromptEnhanceLogSection(item);
                string refinementPrompt = await PromptRefinementPromptBuilder.BuildAsync(
                    BuildPromptEnhanceRefinementRequest(item, promptItem),
                    _mainForm?.SettingsService ?? SettingsService.Instance,
                    _mainForm?.CurrentServerSettings);

                ClipboardController.SetText(logSection + Environment.NewLine + Environment.NewLine + refinementPrompt);
                DiagnosticMessageBox.Show("원인 파악 및 프롬프트 개선에 필요한 로그 분석 자료가 클립보드에 복사되었습니다.\nChatGPT, Claude 등 다른 AI 챗봇의 입력창에 그대로 붙여넣기(Ctrl+V) 하세요!", "작동 개선 프롬프트 복사 완료", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Copy Prompt Enhance Error", ex.ToString());
                DiagnosticMessageBox.Show($"프롬프트 개선 자료 복사 중 오류가 발생했습니다.\r\n{ex.Message}", "오류", MessageBoxButtons.OK, MessageBoxIcon.Error, exception: ex);
            }
        }

        private string BuildPromptEnhanceLogSection(HistoryItem item)
        {
            item = item ?? new HistoryItem();
            var sb = new StringBuilder();
            sb.AppendLine("# [지시] 제공되는 `실행 로그`, `프로그램 사용법 및 프롬프트 가이드`, `도구 가이드`를 분석해서 현재 프롬프트가 의도대로 잘 작동했는지 평가해줘.");
            sb.AppendLine("특히 오류가 발생했다면 JSON 로그의 에러 메시지나 도구 호출(Tool Call) 단계에서 문제가 없었는지 원인을 파악해줘.");
            sb.AppendLine("## 실행 로그 (Input/Output/JSON) ");
            sb.AppendLine("### [입력 텍스트 (Input)]");
            sb.AppendLine(FirstNonEmpty(item.SelectedText, txtBefore.Text));
            sb.AppendLine();
            sb.AppendLine("### [사용된 프롬프트 내용] ");
            sb.AppendLine(FirstNonEmpty(item.ExecutedPrompt_Content, txtPromptContent.Text));
            sb.AppendLine();
            sb.AppendLine("### [최종 출력 텍스트 (Output)]");
            sb.AppendLine(FirstNonEmpty(item.ReplacementText, txtAfter.Text));
            sb.AppendLine();
            sb.AppendLine("### [2차 호출 로그 (실행/도구 호출 포함)] ");
            sb.AppendLine(FirstNonEmpty(item.FullTranscript, item.RawJsonResponse, "(2차 호출 로그 없음)"));
            return sb.ToString().TrimEnd('\r', '\n');
        }

        private PromptRefinementPromptRequest BuildPromptEnhanceRefinementRequest(HistoryItem item, PromptItem promptItem)
        {
            item = item ?? new HistoryItem();
            return new PromptRefinementPromptRequest
            {
                Title = FirstNonEmpty(promptItem?.Title, item.ExecutedPrompt_Title),
                Description = promptItem?.Description ?? string.Empty,
                CurrentPrompt = FirstNonEmpty(promptItem?.Prompt, item.ExecutedPrompt_Template, item.ExecutedPrompt_Content, txtPromptContent.Text),
                Arguments = PromptRefinementPromptRequest.BuildArgumentsText(item, promptItem),
                AllowedTools = PromptRefinementPromptRequest.BuildAllowedToolsText(item, promptItem),
                ExtractionRegex = _mainForm?.CurrentServerSettings?.ExtractionRegex
            };
        }

        private static string FirstNonEmpty(params string[] values)
        {
            foreach (string value in values)
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }

            return string.Empty;
        }

        private void btnCopyLog_Click(object sender, EventArgs e)
        {
            var item = GetCurrentHistoryItem() ?? new HistoryItem();
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("## 1. 작동 분석 요청 ##");
            sb.AppendLine("아래 제공되는 '입력 텍스트', '프롬프트', '실행 결과 및 로그(JSON)'를 분석해서,");
            sb.AppendLine("오류가 발생한 원인이나 도구 호출(Tool Call) 단계에서의 문제점을 파악해줘.\n");
            sb.AppendLine("## 2. 현재 실행 정보 ##");
            sb.AppendLine($"[실행된 프롬프트 제목]: {item.ExecutedPrompt_Title ?? "알 수 없음"}");
            sb.AppendLine($"[실행 시각]: {item.Timestamp:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"[실행 모드]: {(item.IsAutoMode ? "AI 자동 선택" : "수동 실행")}");
            if (_mainForm?.CurrentServerSettings != null)
            {
                sb.AppendLine($"[사용 모델]: {_mainForm.CurrentServerSettings.ModelName}");
            }
            if (!string.IsNullOrEmpty(item.ExecutedPrompt_Id))
            {
                sb.AppendLine($"[프롬프트 ID]: {item.ExecutedPrompt_Id}");
            }
            if (!string.IsNullOrEmpty(item.ExecutedPrompt_CreatorId))
            {
                sb.AppendLine($"[작성자 ID]: {item.ExecutedPrompt_CreatorId}");
            }
            sb.AppendLine("\n### [입력 텍스트 (Input)] ###");
            sb.AppendLine(item.SelectedText ?? txtBefore.Text);
            sb.AppendLine("\n### [사용된 프롬프트 내용] ###");
            sb.AppendLine(item.ExecutedPrompt_Content ?? txtPromptContent.Text);
            sb.AppendLine("\n### [최종 출력 텍스트 (Output)] ###");
            sb.AppendLine(item.ReplacementText ?? txtAfter.Text);
            sb.AppendLine("\n## 3. 실행 로그 (JSON/Transcript) ##");
            if (!string.IsNullOrEmpty(item.FullTranscript1) || !string.IsNullOrEmpty(item.RawJsonResponse1))
            {
                sb.AppendLine("\n### [1차 호출 로그 (분류/초기)] ###");
                sb.AppendLine(item.FullTranscript1 ?? item.RawJsonResponse1);
            }
            if (!string.IsNullOrEmpty(item.FullTranscript) || !string.IsNullOrEmpty(item.RawJsonResponse))
            {
                sb.AppendLine("\n### [2차 호출 로그 (실행/도구 호출 포함)] ###");
                sb.AppendLine(item.FullTranscript ?? item.RawJsonResponse);
            }
            ClipboardController.SetText(sb.ToString());
            DiagnosticMessageBox.Show("작동 분석에 필요한 로그 자료가 클립보드에 복사되었습니다.", "로그 복사 완료", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}
