using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LMReplacer
{
    internal sealed partial class MainPanelControlForm : Form
    {
        private const int ResizeGripThickness = 4;
        private const int InnerContentPadding = 0;
        private const int RowGap = 0;
        private const int TitleButtonGap = 1;
        private const int ButtonLeftPadding = 0;
        internal const int MinimumPanelWidth = 50;
        internal const int MinimumHeaderHeight = 44;
        internal const int DefaultHeaderHeight = 54;
        private const int ButtonRowHeight = 28;
        private const int PinIconDisplaySize = 16;
        private const string FloatingPinIconRelativePath = @"Assets\main_panel_pin_floating.png";
        private const string PinnedPinIconRelativePath = @"Assets\main_panel_pin_pinned.png";
        private const string MoveIcon = "\u2725";
        private const string DockIcon = "\u2693";
        private const string CloseIcon = "\u2715";
        private const string FloatingIcon = "\U0001F4CD";
        private const string PinnedIcon = "\U0001F4CC";

        private static readonly Color GapColor = Color.White;
        private static readonly Color SurfaceColor = Color.FromArgb(242, 242, 242);
        private static readonly Color PressedSurfaceColor = Color.FromArgb(249, 249, 249);
        private static readonly Color TitleBarColor = Color.FromArgb(226, 226, 226);
        private static readonly Color PressedTitleBarColor = Color.FromArgb(238, 238, 238);

        private readonly IMainPanelViewActions _coordinator;
        private MainPanelViewState _viewState = new MainPanelViewState();
        private readonly Panel _contentPanel = new Panel();
        private readonly TableLayoutPanel _layout = new TableLayoutPanel();
        private readonly TableLayoutPanel _windowButtonRow = new TableLayoutPanel();
        private readonly Button _btnMove = new FixedBorderButton();
        private readonly Button _btnPinnedToggle = new FixedBorderButton();
        private readonly Button _btnDockToggle = new FixedBorderButton();
        private readonly Button _btnClose = new FixedBorderButton();
        private readonly Label _lblStatus = new CenteredEllipsisLabel();
        private readonly Button _btnOcrRed = new FixedBorderButton();
        private readonly Button _btnOcrGreen = new FixedBorderButton();
        private readonly Button _btnOcrBlue = new FixedBorderButton();
        private readonly Button _btnOcr = new FixedBorderButton();
        private readonly Button _btnAuto = new FixedBorderButton();
        private readonly List<Panel> _promptRowPanels = new List<Panel>();
        private readonly List<Panel> _promptHosts = new List<Panel>();
        private readonly List<PromptDropDownButton> _promptSelectors = new List<PromptDropDownButton>();
        private readonly Button _btnRecord = new FixedBorderButton();
        private readonly Button _btnSettings = new FixedBorderButton();
        private Font _statusFont;
        private Font _itemFont;
        private Font _symbolIconFont;
        private Font _emojiIconFont;
        private Image _floatingPinImage;
        private Image _pinnedPinImage;
        private bool _statusCopiesSessionLog;
        private Rectangle _headerResizeOrigin;
        private readonly ToolTip _shortcutTips = CreateShortcutToolTip();

        public MainPanelControlForm(IMainPanelViewActions coordinator)
        {
            _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
            InitializeUi();
        }

        private void InitializeUi()
        {
            AutoScaleMode = AutoScaleMode.Font;
            BackColor = Color.White;
            DoubleBuffered = true;
            FormBorderStyle = FormBorderStyle.None;
            MinimumSize = new Size(MinimumPanelWidth, MinimumHeaderHeight);
            Padding = Padding.Empty;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Text = "Main Panel";

            _contentPanel.BackColor = Color.White;
            _contentPanel.Dock = DockStyle.Fill;
            _contentPanel.Margin = Padding.Empty;
            _contentPanel.Padding = new Padding(InnerContentPadding);

            _statusFont = CreateStatusFont(Font);
            _itemFont = CreateItemFont(Font);
            _symbolIconFont = CreateIconFont("Segoe UI Symbol");
            _emojiIconFont = CreateIconFont("Segoe UI Emoji");
            _floatingPinImage = LoadOptionalImage(FloatingPinIconRelativePath);
            _pinnedPinImage = LoadOptionalImage(PinnedPinIconRelativePath);

            _layout.ColumnCount = 1;
            _layout.RowCount = 2;
            _layout.Dock = DockStyle.Fill;
            _layout.Margin = Padding.Empty;
            _layout.Padding = Padding.Empty;
            _layout.BackColor = SurfaceColor;
            _layout.ColumnStyles.Clear();
            _layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            ConfigureMainPanelRows();

            ConfigureIconButton(_btnMove, MoveIcon, (s, e) => { }, _symbolIconFont);
            _btnMove.MouseDown += (s, e) =>
            {
                if (e.Button == MouseButtons.Left && !IsResizeHit(_btnMove, e.Location))
                {
                    _coordinator.BeginMoveControlPanel();
                }
            };

            ConfigureIconButton(_btnPinnedToggle, PinnedIcon, (s, e) => RunUiActionAsync(() => _coordinator.TogglePinnedAsync()), _emojiIconFont);
            _btnPinnedToggle.AccessibleName = "대상 프로그램 지정";
            ConfigureIconButton(_btnDockToggle, DockIcon, (s, e) => RunUiActionAsync(() =>
            {
                _coordinator.ToggleLayoutLock();
                return Task.CompletedTask;
            }), _symbolIconFont);
            _btnDockToggle.AccessibleName = "패널 위치 고정 전환";
            _btnMove.AccessibleName = "Mainpanel 이동";
            _btnPinnedToggle.ImageAlign = ContentAlignment.MiddleCenter;
            if (_btnPinnedToggle is FixedBorderButton pinnedButton)
            {
                pinnedButton.ImageDrawSize = new Size(PinIconDisplaySize, PinIconDisplaySize);
            }

            SetPinnedToggleVisual(true);
            ConfigureIconButton(_btnClose, CloseIcon, (s, e) => _coordinator.RequestClose(), _symbolIconFont);

            _windowButtonRow.BackColor = TitleBarColor;
            _windowButtonRow.ColumnCount = 4;
            _windowButtonRow.RowCount = 1;
            _windowButtonRow.Dock = DockStyle.Fill;
            _windowButtonRow.Margin = Padding.Empty;
            _windowButtonRow.Padding = Padding.Empty;
            for (int index = 0; index < 4; index++)
                _windowButtonRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
            _btnMove.Margin = new Padding(0, 0, TitleButtonGap, 0);
            _btnPinnedToggle.Margin = new Padding(0, 0, TitleButtonGap, 0);
            _btnClose.Margin = Padding.Empty;
            _windowButtonRow.Controls.Add(_btnMove, 0, 0);
            _windowButtonRow.Controls.Add(_btnDockToggle, 1, 0);
            _windowButtonRow.Controls.Add(_btnPinnedToggle, 2, 0);
            _windowButtonRow.Controls.Add(_btnClose, 3, 0);

            _lblStatus.Dock = DockStyle.Fill;
            _lblStatus.Margin = new Padding(0, 0, 0, RowGap);
            _lblStatus.Padding = new Padding(0, 0, 2, 0);
            _lblStatus.BackColor = Color.White;
            _lblStatus.BorderStyle = BorderStyle.None;
            _lblStatus.Font = _statusFont;
            _lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            _lblStatus.TextChanged += (s, e) => _shortcutTips.SetToolTip(_lblStatus, _lblStatus.Text);
            _lblStatus.MouseHover += (s, e) => ShowHoverHint(_shortcutTips, _lblStatus);
            _lblStatus.MouseLeave += (s, e) => _shortcutTips.Hide(_lblStatus);
            // CenteredEllipsisLabel paints its own ellipsis; use the shared native
            // tooltip instead of Label's competing automatic ellipsis tooltip.
            _lblStatus.AutoEllipsis = false;
            _lblStatus.AutoSize = false;
            _lblStatus.Click += (s, e) => RunUiActionAsync(() => _coordinator.CopyLastSessionLogAsync());

            ConfigureColorOcrButton(_btnOcrRed, CaptureOverlayColor.Red, _itemFont);
            ConfigureColorOcrButton(_btnOcrGreen, CaptureOverlayColor.Green, _itemFont);
            ConfigureColorOcrButton(_btnOcrBlue, CaptureOverlayColor.Blue, _itemFont);
            _btnOcrRed.Margin = new Padding(0, 0, TitleButtonGap, 0);
            _btnOcrGreen.Margin = new Padding(0, 0, TitleButtonGap, 0);
            _btnOcrBlue.Margin = Padding.Empty;
            ConfigureTextButton(_btnOcr, "OCR", (s, e) => RunUiActionAsync(() => _coordinator.RunOcrAsync()), _itemFont);
            ConfigureTextButton(_btnAuto, "Auto Select", (s, e) => RunUiActionAsync(() => _coordinator.RunAutoPromptAsync()), _itemFont);
            ConfigureTextButton(_btnRecord, "Start STT", (s, e) => RunUiActionAsync(() => _coordinator.ToggleRecordingAsync()), _itemFont);
            ConfigureTextButton(_btnSettings, "Setting", (s, e) => _coordinator.OpenSettings(), _itemFont);

            for (int promptIndex = 0; promptIndex < MainPanelSettings.MaximumManualPromptCount; promptIndex++)
            {
                int capturedPromptIndex = promptIndex;
                Panel promptRowPanel = new Panel
                {
                    Dock = DockStyle.Fill,
                    Margin = new Padding(0, 0, 0, RowGap),
                    Padding = Padding.Empty,
                    BackColor = GapColor
                };
                Panel promptHost = new Panel
                {
                    BackColor = SurfaceColor,
                    Margin = Padding.Empty,
                    Padding = Padding.Empty
                };
                PromptDropDownButton promptSelector = new PromptDropDownButton
                {
                    ShowHoverBorder = true,
                    Font = _itemFont,
                    BackColor = SurfaceColor,
                    PressedBackColor = PressedSurfaceColor,
                    Dock = DockStyle.None,
                    Margin = Padding.Empty,
                    Padding = new Padding(ButtonLeftPadding, 0, 0, 0)
                };

                promptSelector.ExecuteRequested += (s, e) => RunUiActionAsync(() => _coordinator.RunManualPromptAsync(GetSelectedPromptId(capturedPromptIndex)));
                promptSelector.SelectionChanged += (s, e) => _coordinator.ManualPromptSelectionChanged(capturedPromptIndex, GetSelectedPromptId(capturedPromptIndex));
                promptHost.Controls.Add(promptSelector);
                promptRowPanel.Controls.Add(promptHost);
                promptRowPanel.Resize += (s, e) => LayoutRunRows();
                _promptRowPanels.Add(promptRowPanel);
                _promptHosts.Add(promptHost);
                _promptSelectors.Add(promptSelector);
            }

            _windowButtonRow.Margin = new Padding(0, 0, 0, RowGap);
            _btnOcr.Margin = new Padding(0, 0, 0, RowGap);
            _btnAuto.Margin = new Padding(0, 0, 0, RowGap);
            _btnRecord.Margin = new Padding(0, 0, 0, RowGap);
            _btnSettings.Margin = Padding.Empty;

            _layout.Controls.Add(_windowButtonRow, 0, 0);
            _layout.Controls.Add(_lblStatus, 0, 1);
            InitializeMenuLayout();
            ApplyMenuViewState(new MainPanelViewState());

            _contentPanel.Controls.Add(_layout);
            Controls.Add(_contentPanel);
            Height = DefaultHeaderHeight;
            InitializeResizeInteraction();
        }

        private static void ConfigureTextButton(Button button, string text, EventHandler clickHandler, Font font)
        {
            ConfigureButton(button, text, clickHandler, SurfaceColor, PressedSurfaceColor);
            button.Font = font;
            if (button is FixedBorderButton fixedBorderButton)
            {
                fixedBorderButton.TextFlags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            }

            button.Padding = new Padding(ButtonLeftPadding, 0, 6, 0);
        }

        private void ConfigureColorOcrButton(Button button, CaptureOverlayColor color, Font font)
        {
            ConfigureButton(
                button,
                CaptureOverlayColorCatalog.GetButtonText(color),
                (s, e) => RunUiActionAsync(() => _coordinator.RunOcrAsync(color)),
                SurfaceColor,
                PressedSurfaceColor);
            button.Font = font;
            button.ForeColor = CaptureOverlayColorCatalog.GetButtonTextColor(color);
            if (button is FixedBorderButton fixedBorderButton)
            {
                fixedBorderButton.TextFlags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            }
        }

        private static void ConfigureIconButton(Button button, string text, EventHandler clickHandler, Font font)
        {
            ConfigureButton(button, text, clickHandler, TitleBarColor, PressedTitleBarColor);
            button.Font = font;
            if (button is FixedBorderButton iconButton) iconButton.ShowHoverBorder = false;
            button.Padding = Padding.Empty;
            if (button is FixedBorderButton fixedBorderButton)
            {
                fixedBorderButton.TextFlags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            }
        }

        private static void ConfigureButton(Button button, string text, EventHandler clickHandler, Color backColor, Color pressedBackColor)
        {
            button.Dock = DockStyle.Fill;
            button.Margin = Padding.Empty;
            button.Padding = Padding.Empty;
            button.Text = text;
            button.FlatStyle = FlatStyle.Flat;
            button.UseVisualStyleBackColor = false;
            button.BackColor = backColor;
            button.ForeColor = Color.Black;
            button.FlatAppearance.BorderSize = 0;
            button.FlatAppearance.MouseDownBackColor = pressedBackColor;
            button.FlatAppearance.MouseOverBackColor = backColor;
            button.FlatAppearance.CheckedBackColor = backColor;
            button.AutoSize = false;
            button.TabStop = false;
            if (button is FixedBorderButton fixedBorderButton)
            {
                fixedBorderButton.ShowHoverBorder = true;
                fixedBorderButton.PressedBackColor = pressedBackColor;
            }

            if (clickHandler != null)
            {
                button.Click += clickHandler;
            }
        }

        private static Font CreateStatusFont(Font baseFont)
        {
            string[] preferredFamilies =
            {
                "Bahnschrift SemiCondensed",
                "Bahnschrift Condensed",
                "Arial Narrow",
                "Segoe UI"
            };

            float fontSize = Math.Max(6f, baseFont.Size - 1.5f);
            foreach (string family in preferredFamilies)
            {
                try
                {
                    return new Font(family, fontSize, FontStyle.Regular, GraphicsUnit.Point);
                }
                catch
                {
                }
            }

            return new Font(baseFont.FontFamily, fontSize, FontStyle.Regular, GraphicsUnit.Point);
        }

        private static Font CreateItemFont(Font baseFont)
        {
            return new Font(baseFont.FontFamily, Math.Max(7f, baseFont.Size), FontStyle.Regular, GraphicsUnit.Point);
        }

        private static Font CreateIconFont(string fontFamily)
        {
            return new Font(fontFamily, 10f, FontStyle.Regular, GraphicsUnit.Point);
        }

        private static Image LoadOptionalImage(string relativePath)
        {
            try
            {
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, relativePath);
                if (!File.Exists(path))
                {
                    return null;
                }

                using (Image source = Image.FromFile(path))
                {
                    return new Bitmap(source);
                }
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog(
                    "Main Panel Icon Load Failed",
                    relativePath + Environment.NewLine + ex);
                return null;
            }
        }

        private void SetPinnedToggleVisual(bool isPinned)
        {
            Image image = isPinned ? _pinnedPinImage : _floatingPinImage;
            if (image != null)
            {
                _btnPinnedToggle.Image = image;
                _btnPinnedToggle.Text = string.Empty;
                return;
            }

            _btnPinnedToggle.Image = null;
            _btnPinnedToggle.Text = isPinned ? PinnedIcon : FloatingIcon;
        }

        private void ConfigureMainPanelRows()
        {
            _layout.RowStyles.Clear();
            _layout.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
            _layout.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
        }

        private async void RunUiActionAsync(Func<Task> action)
        {
            if (action == null)
            {
                return;
            }

            try
            {
                await action().ConfigureAwait(true);
            }
            catch (OperationCanceledException ex)
            {
                LoggingService.AppendToLog("Main Panel UI Action Canceled", ex.ToString());
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Main Panel UI Action Failed", ex.ToString());
                if (!IsDisposed && !Disposing)
                {
                    DiagnosticMessageBox.Show(ex.Message, "Main Panel", MessageBoxButtons.OK, MessageBoxIcon.Error, this, exception: ex);
                }
            }
        }

        private void LayoutRunRows()
        {
            for (int index = 0; index < _promptRowPanels.Count; index++)
            {
                int panelWidth = _promptRowPanels[index].ClientSize.Width;
                int panelHeight = _promptRowPanels[index].ClientSize.Height;
                if (panelWidth <= 0 || panelHeight <= 0)
                {
                    continue;
                }

                _promptHosts[index].Bounds = new Rectangle(0, 0, panelWidth, panelHeight);
                _promptSelectors[index].Bounds = new Rectangle(0, 0, panelWidth, panelHeight);
            }
        }

        private void UpdateGripBounds()
        {
            ResetResizeCursors(this);
        }

        private void InitializeResizeInteraction()
        {
            RegisterResizeTarget(this);
            RegisterResizeTargetsRecursive(this);
        }

        private void RegisterResizeTargetsRecursive(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                RegisterResizeTarget(child);
                if (child.HasChildren)
                {
                    RegisterResizeTargetsRecursive(child);
                }
            }
        }

        private void RegisterResizeTarget(Control control)
        {
            control.MouseDown += ResizeTargetMouseDown;
            control.MouseMove += ResizeTargetMouseMove;
            control.MouseLeave += ResizeTargetMouseLeave;
        }

        private void ResizeTargetMouseDown(object sender, MouseEventArgs e)
        {
            if (_coordinator.IsLayoutLocked || e.Button != MouseButtons.Left)
            {
                return;
            }

            Control control = sender as Control;
            if (control == null)
            {
                return;
            }

            int resizeHit = GetResizeHitFromControl(control, e.Location);
            if (resizeHit != WindowManager.HTCLIENT)
            {
                WindowManager.BeginResize(control.FindForm().Handle, resizeHit);
            }
        }

        private void ResizeTargetMouseMove(object sender, MouseEventArgs e)
        {
            Control control = sender as Control;
            if (control == null)
            {
                return;
            }

            int resizeHit = GetResizeHitFromControl(control, e.Location);
            control.Cursor = resizeHit == WindowManager.HTCLIENT ? GetBaseCursor(control) : GetCursorForHit(resizeHit);
        }

        private void ResizeTargetMouseLeave(object sender, EventArgs e)
        {
            Control control = sender as Control;
            if (control != null)
            {
                control.Cursor = GetBaseCursor(control);
            }
        }

        private bool IsResizeHit(Control control, Point point)
        {
            return GetResizeHitFromControl(control, point) != WindowManager.HTCLIENT;
        }

        private int GetResizeHitFromControl(Control control, Point point)
        {
            if (_coordinator.IsLayoutLocked || control == null)
            {
                return WindowManager.HTCLIENT;
            }

            Point screenPoint = control.PointToScreen(point);
            Form form = control.FindForm();
            if (form == null) return WindowManager.HTCLIENT;
            return BorderlessResizeHitTester.GetResizeHit(form.ClientSize, form.PointToClient(screenPoint), ResizeGripThickness);
        }

        private static Cursor GetCursorForHit(int resizeHit)
        {
            switch (resizeHit)
            {
                case WindowManager.HTLEFT:
                case WindowManager.HTRIGHT:
                    return Cursors.SizeWE;
                case WindowManager.HTTOP:
                case WindowManager.HTBOTTOM:
                    return Cursors.SizeNS;
                case WindowManager.HTTOPLEFT:
                case WindowManager.HTBOTTOMRIGHT:
                    return Cursors.SizeNWSE;
                case WindowManager.HTTOPRIGHT:
                case WindowManager.HTBOTTOMLEFT:
                    return Cursors.SizeNESW;
                default:
                    return Cursors.Default;
            }
        }

        private void ResetResizeCursors(Control root)
        {
            root.Cursor = GetBaseCursor(root);
            foreach (Control child in root.Controls)
            {
                ResetResizeCursors(child);
            }
        }

        private Cursor GetBaseCursor(Control control)
        {
            if (control is MenuMoveButton) return Cursors.SizeAll;
            if (control == _lblStatus && _statusCopiesSessionLog)
            {
                return Cursors.Hand;
            }

            return Cursors.Default;
        }

        public Point GetPinnedTargetProbePointOnScreen()
        {
            Rectangle buttonBounds = _btnPinnedToggle.RectangleToScreen(_btnPinnedToggle.ClientRectangle);
            int probeX = buttonBounds.Left + (buttonBounds.Width / 2);
            int probeY = buttonBounds.Bottom + 2;
            Rectangle screenBounds = Screen.FromPoint(new Point(probeX, Math.Max(buttonBounds.Top, probeY - 1))).Bounds;
            if (probeY >= screenBounds.Bottom)
            {
                probeY = screenBounds.Bottom - 1;
            }

            return new Point(probeX, probeY);
        }

        public void SetPromptItems(IEnumerable<MainPanelPromptSelectionItem> items, IEnumerable<string> selectedIds)
        {
            List<MainPanelPromptSelectionItem> sourceItems = (items ?? Enumerable.Empty<MainPanelPromptSelectionItem>()).ToList();
            List<string> promptIds = (selectedIds ?? Enumerable.Empty<string>()).ToList();
            for (int index = 0; index < _promptSelectors.Count; index++)
            {
                string selectedId = index < promptIds.Count ? promptIds[index] : string.Empty;
                _promptSelectors[index].SetItems(sourceItems, selectedId);
            }
        }

        public string GetSelectedPromptId(int promptIndex)
        {
            if (promptIndex < 0 || promptIndex >= _promptSelectors.Count)
            {
                return string.Empty;
            }

            return _promptSelectors[promptIndex].SelectedId;
        }

        public IReadOnlyList<string> GetSelectedPromptIds()
        {
            return _promptSelectors.Select(selector => selector.SelectedId).ToList();
        }

        public void ApplyViewState(MainPanelViewState state)
        {
            MainPanelViewState effectiveState = state ?? new MainPanelViewState();
            _viewState = effectiveState;

            ApplyMenuViewState(effectiveState);

            _btnOcrRed.Enabled = effectiveState.OcrEnabled;
            _btnOcrGreen.Enabled = effectiveState.OcrEnabled;
            _btnOcrBlue.Enabled = effectiveState.OcrEnabled;
            _btnOcr.Enabled = effectiveState.OcrEnabled;
            _btnAuto.Enabled = effectiveState.AutoEnabled;
            foreach (PromptDropDownButton promptSelector in _promptSelectors)
            {
                promptSelector.Enabled = effectiveState.PromptSelectionEnabled;
                promptSelector.ExecuteEnabled = effectiveState.ManualEnabled;
            }

            _btnRecord.Enabled = effectiveState.RecordEnabled;
            _btnRecord.Text = effectiveState.RecordButtonText ?? "Start STT";
            _btnSettings.Enabled = effectiveState.SettingsEnabled;
            _lblStatus.Text = effectiveState.StatusText ?? string.Empty;
            _statusCopiesSessionLog = effectiveState.StatusCopiesSessionLog;
            _lblStatus.Cursor = GetBaseCursor(_lblStatus);
            _lblStatus.ForeColor = effectiveState.StatusCopiesSessionLog ? Color.RoyalBlue : SystemColors.ControlText;
            _btnPinnedToggle.Enabled = effectiveState.PinnedToggleEnabled;
            SetPinnedToggleVisual(effectiveState.IsPinned);
            _btnMove.Enabled = effectiveState.MoveEnabled;
            _btnMove.Visible = !effectiveState.IsLayoutLocked;
            _windowButtonRow.ColumnStyles[0].Width = effectiveState.IsLayoutLocked ? 0f : 25f;
            _btnDockToggle.ForeColor = effectiveState.IsLayoutLocked ? Color.RoyalBlue : Color.Black;
            _btnDockToggle.BackColor = effectiveState.IsLayoutLocked ? PressedTitleBarColor : TitleBarColor;
            _btnClose.Enabled = effectiveState.CloseEnabled;
            ApplyShortcutHints();
            UpdateGripBounds();
            foreach (PromptDropDownButton promptSelector in _promptSelectors)
            {
                promptSelector.Invalidate();
            }
            ApplyMenuAppearance();
        }

        private static ToolTip CreateShortcutToolTip()
        {
            return new ToolTip { ShowAlways = true, InitialDelay = 600, ReshowDelay = 100, AutoPopDelay = 5000 };
        }

        private void ApplyShortcutHints()
        {
            SetShortcutHint(_btnAuto, _viewState.AutoShortcut);
            SetShortcutHint(_btnOcrRed, _viewState.RedShortcut);
            SetShortcutHint(_btnOcrGreen, _viewState.GreenShortcut);
            SetShortcutHint(_btnOcrBlue, _viewState.BlueShortcut);
            SetShortcutHint(_btnOcr, _viewState.OcrShortcut);
            SetShortcutHint(_btnRecord, _viewState.SttShortcut);
            foreach (var selector in _promptSelectors) selector.UpdateCaption();
        }

        private static void SetShortcutHint(Button button, string hint)
        {
            // ToolTip associates its native owner with a top-level window. Each floating
            // host needs its own instance, including after the button is removed/readded.
            if (button.FindForm() is FloatingMenuForm window)
                window.ShortcutTips.SetToolTip(button, hint ?? "단축키 없음");
        }

        private static void ShowHoverHint(ToolTip tips, Control control)
        {
            string hint = tips.GetToolTip(control);
            if (control.Visible && control.Enabled && !string.IsNullOrEmpty(hint))
                tips.Show(hint, control, new Point(0, control.Height), tips.AutoPopDelay);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _shortcutTips.Dispose();
                DisposeMenuLayout();
                DisposeOwnedImages();
                DisposeOwnedFonts();
            }

            base.Dispose(disposing);
        }

        private void DisposeOwnedImages()
        {
            if (_floatingPinImage != null)
            {
                _floatingPinImage.Dispose();
                _floatingPinImage = null;
            }

            if (_pinnedPinImage != null)
            {
                _pinnedPinImage.Dispose();
                _pinnedPinImage = null;
            }
        }

        private void DisposeOwnedFonts()
        {
            if (_statusFont != null)
            {
                _statusFont.Dispose();
                _statusFont = null;
            }

            if (_itemFont != null)
            {
                _itemFont.Dispose();
                _itemFont = null;
            }

            if (_symbolIconFont != null)
            {
                _symbolIconFont.Dispose();
                _symbolIconFont = null;
            }

            if (_emojiIconFont != null)
            {
                _emojiIconFont.Dispose();
                _emojiIconFont = null;
            }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams createParams = base.CreateParams;
                createParams.ExStyle |= WindowManager.WS_EX_TOOLWINDOW | WindowManager.WS_EX_NOACTIVATE;
                return createParams;
            }
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override void OnResizeBegin(EventArgs e)
        {
            _headerResizeOrigin = Bounds;
            base.OnResizeBegin(e);
        }

        protected override void OnResizeEnd(EventArgs e)
        {
            base.OnResizeEnd(e);
            if (_coordinator.IsLayoutLocked) { Bounds = _headerResizeOrigin; return; }
            if (Bounds == _headerResizeOrigin) return;
            RunUiActionAsync(() =>
            {
                SaveMenuPosition(this, _headerResizeOrigin, GetMenuButtonGeometry());
                return Task.CompletedTask;
            });
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutRunRows();
            UpdateGripBounds();
            Invalidate();
        }

        protected override void WndProc(ref System.Windows.Forms.Message m)
        {
            if (m.Msg == WindowManager.WM_MOUSEACTIVATE)
            {
                m.Result = (IntPtr)WindowManager.MA_NOACTIVATE;
                return;
            }

            if (!_coordinator.IsLayoutLocked &&
                m.Msg == WindowManager.WM_NCHITTEST &&
                WindowState == FormWindowState.Normal)
            {
                base.WndProc(ref m);
                if ((int)m.Result == WindowManager.HTCLIENT)
                {
                    Point clientPoint = PointToClient(Cursor.Position);
                    m.Result = (IntPtr)GetResizeHit(clientPoint);
                }

                return;
            }

            base.WndProc(ref m);
        }

        private int GetResizeHit(Point clientPoint)
        {
            return BorderlessResizeHitTester.GetResizeHit(ClientSize, clientPoint, ResizeGripThickness);
        }
    }
}
