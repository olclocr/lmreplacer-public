using System;
using System.Collections.Generic; 
using System.Linq; 
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Text.RegularExpressions; 
using System.IO; 
using Newtonsoft.Json.Linq; 
using Newtonsoft.Json; 
namespace LMReplacer
{
    public partial class Form1
    {
        private OpenAiApiService _apiService;
        public OpenAiApiService ApiService => _apiService;
        private OcrService _ocrService;
        public OcrService OcrService => _ocrService;
        private OcrProcessingService _ocrProcessingService;
        internal OcrProcessingService OcrProcessingService => _ocrProcessingService;
        private readonly SettingsService _settingsService = SettingsService.Instance;
        public SettingsService SettingsService => _settingsService;
        private ServerSettings _currentServerSettings;
        public ServerSettings CurrentServerSettings => _currentServerSettings;
        public System.Drawing.Icon AppIcon => trayIcon.Icon;
        internal CommonActionService ActionService => _actionService;
        private HotkeyManager _hotkeyManager;
        private int _hotkeyCaptureSuspendDepth;
        private PopupForm _cachedPopup = null; 
        private SettingForm _settingsFormInstance;
        private MainPanelCoordinator _mainPanelCoordinator;
        private readonly CommonActionService _actionService;
        private string _pendingProtocolArg = null;
        private IpcServer _ipcServer;
        private PromptExecutionService _promptService;
        public PromptExecutionService PromptService => _promptService;
        private volatile AutoPromptSelectionDefinition _autoPromptSelectionDefinition;
        private readonly string _startupUserId;
        private readonly PromptHubImportService _promptHubImportService = new PromptHubImportService(SettingsService.Instance);
        private FileSystemWatcher _sharedConfigWatcher;
        private System.Threading.Timer _sharedConfigReloadTimer;
        private readonly object _sharedConfigReloadLock = new object();
        private DateTime _suppressSharedConfigReloadUntilUtc = DateTime.MinValue;
        private readonly PromptExecutionSessionManager _promptExecutionSessions = new PromptExecutionSessionManager();
        private readonly bool _showStartupSplash;
        private readonly bool _showMainPanelOnLoad;
        public Form1(string startupUserId = null, bool showStartupSplash = true, bool showMainPanelOnLoad = true)
        {
            _startupUserId = Program.NormalizeUserId(startupUserId);
            _showStartupSplash = showStartupSplash;
            _showMainPanelOnLoad = showMainPanelOnLoad;
            InitializeComponent();
            _actionService = new CommonActionService(this);
        }
        protected override void OnLoad(EventArgs e)
        {
            if (DesignTimeHelper.IsDesignMode(this))
            {
                base.OnLoad(e);
                return;
            }

            if (_showStartupSplash)
            {
                using (var splash = new SplashForm(_startupUserId))
                {
                    splash.ShowDialog();
                }
            }
            base.OnLoad(e);
            this.Visible = false;
            this.ShowInTaskbar = false;
            if (trayIcon.Icon == null)
            {
                try { trayIcon.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            }
            if (trayIcon.Icon != null) this.Icon = trayIcon.Icon;
            trayIcon.MouseClick += trayIcon_MouseClick;
            trayIcon.DoubleClick += trayIcon_DoubleClick;
            projectInfoToolStripMenuItem.Text = "Replacer_LM olclocr " + ApplicationVersionInfo.BuildDisplayText;
            
            _hotkeyManager = new HotkeyManager(this.Handle);
            ReloadRuntimeServices();
            InitializeSharedConfigWatcher();
            Task.Run(async () => await _ocrService.PreInitializeAsync()); 
            var openFolderItem = new ToolStripMenuItem("파일 위치 열기");
            openFolderItem.Click += (s, args) => 
            {
                if (Directory.Exists(SettingsService.AppFolderPath))
                    System.Diagnostics.Process.Start(SettingsService.AppFolderPath);
            };
            if (trayMenu.Items.Count > 0) trayMenu.Items.Insert(trayMenu.Items.Count - 1, openFolderItem);
            else trayMenu.Items.Add(openFolderItem);
            var mainPanelItem = new ToolStripMenuItem("Main Panel");
            mainPanelItem.Click += mainPanelMenuItem_Click;
            if (trayMenu.Items.Count > 0) trayMenu.Items.Insert(trayMenu.Items.Count - 1, mainPanelItem);
            else trayMenu.Items.Add(mainPanelItem);
            LoggingService.StartLogger();
            _ipcServer = new IpcServer();
            _ipcServer.MessageReceived += (msg) => {
                this.Invoke(new Action(async () => await HandleExternalMessageAsync(msg)));
            };
            _ipcServer.Start();
            if (!string.IsNullOrEmpty(_pendingProtocolArg))
            {
                Task.Run(async () => await HandleProtocolUrl(_pendingProtocolArg));
                _pendingProtocolArg = null;
            }

            if (_showMainPanelOnLoad)
            {
                ShowMainPanel();
            }
        }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _promptExecutionSessions.ForceCancelAll(PromptExecutionCancellationReason.ApplicationShutdown);
            _ipcServer?.Stop();
            _ipcServer?.Dispose();
            _sharedConfigWatcher?.Dispose();
            _sharedConfigReloadTimer?.Dispose();
            _mainPanelCoordinator?.RequestClose(true);
            LoggingService.StopLogger();
            _hotkeyManager?.Dispose();
            trayIcon?.Dispose();
            base.OnFormClosing(e);
        }
        internal PromptExecutionSession BeginPromptExecutionSession()
        {
            return _promptExecutionSessions.Begin();
        }

        internal void CompletePromptExecutionSession(PromptExecutionSession session)
        {
            _promptExecutionSessions.Complete(session);
        }

        internal void BeginPromptExecutionCommitOrThrow(PromptExecutionSession session)
        {
            if (session == null || session.BeginCommit())
            {
                return;
            }

            session.ThrowIfCancellationRequested();
            throw new OperationCanceledException($"Prompt execution session {session.Id} is no longer active.");
        }

        private bool IsCurrentPromptExecutionSession(PromptExecutionSession session)
        {
            return session != null &&
                   session.IsActive &&
                   _promptExecutionSessions.IsCurrent(session);
        }
        public void SetInitialProtocolArg(string arg) => _pendingProtocolArg = arg;
        private async Task HandleExternalMessageAsync(string message)
        {
            if (string.IsNullOrWhiteSpace(message))
            {
                return;
            }

            if (string.Equals(message, IpcServer.ShowMainPanelMessage, StringComparison.Ordinal))
            {
                ShowMainPanel();
                return;
            }

            await HandleProtocolUrl(message);
        }

        public void ShowTrayNotification(string title, string message, int durationMs = 3000)
        {
            if (this.InvokeRequired)
            {
                this.Invoke(new Action(() => ShowTrayNotification(title, message, durationMs)));
                return;
            }
            if (trayIcon != null)
            {
                trayIcon.BalloonTipTitle = title;
                trayIcon.BalloonTipText = message;
                trayIcon.ShowBalloonTip(durationMs);
            }
        }
        private async Task HandleProtocolUrl(string url)
        {
            try
            {
                AppendToLog("Protocol Handling", $"Received URL: {url}");
                var uri = new Uri(url);
                if (uri.Host == "import")
                {
                    var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
                    string promptId = query["id"];
                    string creatorId = query["creator"];
                    if (!string.IsNullOrEmpty(promptId) && !string.IsNullOrEmpty(creatorId))
                        await ImportPromptFromHubAsync(creatorId, promptId);
                }
            }
            catch (Exception ex) { AppendToLog("Protocol Error", ex.Message); }
        }
        private async Task ImportPromptFromHubAsync(string creatorId, string promptId)
        {
            try
            {
                PromptHubResult<PromptHubImportPreparation> preparationResult =
                    await _promptHubImportService.PrepareImportAsync(
                        _currentServerSettings?.PromptHubUrl,
                        creatorId,
                        promptId);
                if (!preparationResult.Success)
                {
                    AppendToLog(
                        "Prompt Hub Import Failed",
                        preparationResult.ToDiagnosticString());
                    ShowErrorDialog("Import Error", preparationResult.ToDiagnosticString(), preparationResult.Exception);
                    return;
                }

                PromptHubImportPreparation preparation = preparationResult.Value;
                bool overwriteExisting = false;
                if (preparation.ExistingPrompt != null)
                {
                    var dialogResult = DiagnosticMessageBox.Show(
                        $"?대? ?숈씪??ID???꾨＼?꾪듃('{preparation.ExistingPrompt.Title}')媛 議댁옱?⑸땲?? ??뼱?곗떆寃좎뒿?덇퉴?",
                        "?뺤씤",
                        MessageBoxButtons.YesNo);
                    if (dialogResult == DialogResult.No)
                    {
                        return;
                    }

                    overwriteExisting = true;
                }

                PromptHubImportDecision importDecision =
                    PromptHubImportReviewDialog.ShowReview(
                        this,
                        preparation);
                if (importDecision == null)
                {
                    return;
                }

                PromptHubImportApplyResult applyResult =
                    _promptHubImportService.ApplyImport(
                        preparation,
                        overwriteExisting,
                        importDecision);
                if (!applyResult.Applied)
                {
                    return;
                }

                this.Invoke(new Action(() =>
                {
                    HotkeyRegistrationResult hotkeyResult = ReloadRuntimeServices(true);
                    if (_settingsFormInstance != null && !_settingsFormInstance.IsDisposed)
                    {
                        _settingsFormInstance.ReloadPrompts(applyResult.Prompts);
                        _settingsFormInstance.ReloadTools(applyResult.Tools);
                    }

                    DiagnosticMessageBox.Show($"'{preparation.ImportedPrompt.Title}' ?꾨＼?꾪듃 濡쒕뱶 ?꾨즺.");
                    ShowHotkeyRegistrationFailures(hotkeyResult, _settingsFormInstance);
                }));
            }
            catch (Exception ex)
            {
                ShowException("Import Error", ex);
            }
        }
        protected override void WndProc(ref System.Windows.Forms.Message m)
        {
            if (m.Msg == GlobalHotkey.WM_HOTKEY)
            {
                if (_hotkeyCaptureSuspendDepth > 0)
                {
                    return;
                }

                int hotkeyId = m.WParam.ToInt32();
                IList<CaptureOverlayColor> ocrColors = _hotkeyManager.GetOcrColorsById(hotkeyId);
                if (ocrColors.Count > 0) Task.Run(async () => await RunOcrHotkeyLogic(ocrColors));
                else if (hotkeyId == HotkeyManager.HOTKEY_ID_OCR_ROI) RunOcrRoiHotkeyLogic();
                else if (hotkeyId == HotkeyManager.HOTKEY_ID_STT) Task.Run(async () => await RunSttToggleLogic());
                else if (hotkeyId == HotkeyManager.HOTKEY_ID_AUTORUN) Task.Run(async () => await RunF1Logic());
                else
                {
                    var prompt = _hotkeyManager.GetPromptById(hotkeyId);
                    if (prompt != null) Task.Run(async () => await RunSpecificPromptLogic(prompt));
                }
            }
            base.WndProc(ref m);
        }
        private void 설정ToolStripMenuItem_Click(object sender, EventArgs e)
        {
            ShowSettingsForm();
        }
        public SettingForm ShowSettingsForm()
        {
            SuspendMainPanelForSettingsForm();
            if (_settingsFormInstance != null && !_settingsFormInstance.IsDisposed)
            {
                if (_settingsFormInstance.WindowState == FormWindowState.Minimized)
                    _settingsFormInstance.WindowState = FormWindowState.Normal;
                _settingsFormInstance.Show();
                _settingsFormInstance.Activate();
                return _settingsFormInstance;
            }
            _settingsFormInstance = new SettingForm(this);
            _settingsFormInstance.ServerSettingsSaved += SettingForm_ServerSettingsSaved;
            _settingsFormInstance.PromptSettingsSaved += SettingForm_PromptSettingsSaved;
            _settingsFormInstance.SttSettingsSaved += SettingForm_SttSettingsSaved;
            _settingsFormInstance.FormClosed += SettingForm_FormClosed;
            _settingsFormInstance.Show();
            return _settingsFormInstance;
        }

        private void SettingForm_FormClosed(object sender, FormClosedEventArgs e)
        {
            _settingsFormInstance = null;
            _mainPanelCoordinator?.ResumeAfterSettingsForm();
        }

        private void SuspendMainPanelForSettingsForm()
        {
            _mainPanelCoordinator?.SuspendForSettingsForm();
        }

        private void SuspendMainPanelForPopupForm()
        {
            _mainPanelCoordinator?.SuspendForPopupForm();
        }

        private bool IsSettingsFormOpen()
        {
            return _settingsFormInstance != null && !_settingsFormInstance.IsDisposed;
        }

        private bool IsPopupFormOpen()
        {
            return _cachedPopup != null && !_cachedPopup.IsDisposed;
        }

        private bool IsPopupFormActive()
        {
            PopupForm popup = _cachedPopup;
            if (popup == null || popup.IsDisposed || !popup.IsHandleCreated)
            {
                return false;
            }

            IntPtr popupRoot = WindowManager.GetTopLevelWindow(popup.Handle);
            IntPtr foregroundRoot = WindowManager.GetTopLevelWindow(WindowManager.GetForegroundWindow());
            return popupRoot != IntPtr.Zero && popupRoot == foregroundRoot;
        }
        private void SettingForm_ServerSettingsSaved(object sender, EventArgs e)
        {
            HotkeyRegistrationResult hotkeyResult = ReloadRuntimeServicesFromSettingsForm();
            _mainPanelCoordinator?.ReloadSttSettings();
            ShowHotkeyRegistrationFailures(hotkeyResult, sender as IWin32Window);
        }
        private void SettingForm_PromptSettingsSaved(object sender, EventArgs e)
        {
            HotkeyRegistrationResult hotkeyResult = ReloadRuntimeServicesFromSettingsForm();
            _mainPanelCoordinator?.RefreshPromptItems();
            ShowHotkeyRegistrationFailures(hotkeyResult, sender as IWin32Window);
        }
        private void SettingForm_SttSettingsSaved(object sender, EventArgs e)
        {
            _mainPanelCoordinator?.ReloadSttSettings();
        }

        internal void RefreshMainPanelButtonSettings(MainPanelSettings settings)
        {
            if (_settingsFormInstance != null && !_settingsFormInstance.IsDisposed)
                _settingsFormInstance.RefreshMainPanelButtonSettings(settings);
        }
        private void mainPanelMenuItem_Click(object sender, EventArgs e)
        {
            ShowMainPanelFromTray();
        }

        private void trayIcon_MouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                ShowMainPanelFromTray();
            }
        }

        private void trayIcon_DoubleClick(object sender, EventArgs e)
        {
            ShowMainPanelFromTray();
        }

        private void ShowMainPanelFromTray()
        {
            ShowMainPanel(activatePinnedTargetWhenHidden: true);
        }

        private void ApplyForegroundFormSuspension(bool suspendForSettingsForm, bool suspendForPopupForm)
        {
            if (suspendForSettingsForm)
            {
                _mainPanelCoordinator?.SuspendForSettingsForm();
            }

            if (suspendForPopupForm)
            {
                _mainPanelCoordinator?.SuspendForPopupForm();
            }
        }

        private void ShowMainPanel(bool activatePinnedTargetWhenHidden = false)
        {
            try
            {
                bool suspendForSettingsForm = IsSettingsFormOpen();
                bool suspendForPopupForm = IsPopupFormActive();
                if (_mainPanelCoordinator != null && !_mainPanelCoordinator.IsDisposed)
                {
                    ApplyForegroundFormSuspension(suspendForSettingsForm, suspendForPopupForm);
                    _mainPanelCoordinator.Show();
                    if (activatePinnedTargetWhenHidden && _mainPanelCoordinator.TryActivatePinnedTargetIfMinimized())
                    {
                        return;
                    }

                    _mainPanelCoordinator.Activate();
                    return;
                }

                _mainPanelCoordinator = new MainPanelCoordinator(this);
                _mainPanelCoordinator.Closed += (s, args) => _mainPanelCoordinator = null;
                ApplyForegroundFormSuspension(suspendForSettingsForm, suspendForPopupForm);

                _mainPanelCoordinator.Show();
                if (activatePinnedTargetWhenHidden && _mainPanelCoordinator.TryActivatePinnedTargetIfMinimized())
                {
                    return;
                }

                _mainPanelCoordinator.Activate();
            }
            catch (Exception ex)
            {
                ShowException("Main Panel 창을 열 수 없습니다.", ex);
            }
        }

        internal bool EnsureMainPanelVisible()
        {
            if (IsDisposed)
            {
                return false;
            }

            if (InvokeRequired)
            {
                try
                {
                    bool result = false;
                    Invoke(new Action(() => result = EnsureMainPanelVisible()));
                    return result;
                }
                catch (ObjectDisposedException)
                {
                    return false;
                }
                catch (InvalidOperationException)
                {
                    return false;
                }
            }

            ShowMainPanel();
            return _mainPanelCoordinator != null && !_mainPanelCoordinator.IsDisposed;
        }

        private void homepage_Click(object sender, EventArgs e)
        {
            try { if (!string.IsNullOrEmpty(_currentServerSettings.PromptHubUrl)) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = _currentServerSettings.PromptHubUrl, UseShellExecute = true }); }
            catch (Exception ex) { ShowException("홈페이지 이동 오류", ex); }
        }
        private void 종료ToolStripMenuItem_Click(object sender, EventArgs e) => Application.Exit();
        private async Task RunF1Logic()
        {
            await _actionService.RunAutoPromptAsync(CommonActionSource.Foreground, false);
        }
        private async Task RunSttToggleLogic()
        {
            await _actionService.ToggleSttAsync();
        }
        private async Task RunOcrHotkeyLogic(IList<CaptureOverlayColor> colors)
        {
            if (_mainPanelCoordinator == null || _mainPanelCoordinator.IsDisposed)
            {
                ShowMainPanel();
            }

            if (_mainPanelCoordinator == null || _mainPanelCoordinator.IsDisposed)
            {
                ShowError("OCR 실패", "Main Panel is not available.");
                return;
            }

            await _mainPanelCoordinator.RunOcrSequenceAsync(colors);
        }

        private async void RunOcrRoiHotkeyLogic()
        {
            try
            {
                if (_mainPanelCoordinator == null || _mainPanelCoordinator.IsDisposed)
                {
                    ShowMainPanel();
                }

                if (_mainPanelCoordinator == null || _mainPanelCoordinator.IsDisposed)
                {
                    ShowError("OCR 실패", "Main Panel is not available.");
                    return;
                }

                await _mainPanelCoordinator.RunOcrAsync();
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("OCR ROI Hotkey Error", ex.ToString());
                ShowException("OCR 실패", ex);
            }
        }
        private async Task ProcessTextLogicAsync(string selectedText, string classificationText, IntPtr triggerHandle, IntPtr focusedControlHandle, IDictionary<string, string> presetArguments, bool autoSubmitWhenReady, PromptExecutionSession session)
        {
            bool sessionHandedOff = false;
            string promptRoutingText = classificationText ?? string.Empty;
            var allPrompts = _settingsService.LoadPrompts();
            PromptItem keywordMatch = FindPromptByKeyword(allPrompts, promptRoutingText);
            session.ThrowIfCancellationRequested();
            if (keywordMatch != null)
            {
                sessionHandedOff = true;
                await ExecutePromptAndShowPopup(keywordMatch, selectedText, false, triggerHandle, focusedControlHandle, presetArguments, autoSubmitWhenReady, session);
                return;
            }
            var autoPrompts = allPrompts.Where(p => p.IsAutoTarget).ToList();
            if (!autoPrompts.Any())
            {
                CompletePromptExecutionSession(session);
                return;
            }
            try {
                var chosenPrompt = await _promptService.IdentifyPromptByAiAsync(promptRoutingText, autoPrompts, _currentServerSettings, session.CancellationToken);
                session.ThrowIfCancellationRequested();
                if (chosenPrompt != null) 
                {
                    sessionHandedOff = true;
                    await ExecutePromptAndShowPopup(chosenPrompt, selectedText, true, triggerHandle, focusedControlHandle, presetArguments, autoSubmitWhenReady, session);
                }
                else 
                {
                    ShowTrayNotification("AI 분류 실험", "선택된 텍스트에 적합한 프롬프트를 찾지 못했거나 서버 응답에 문제가 있습니다.", 5000);
                    CompletePromptExecutionSession(session);
                }
            } catch (OperationCanceledException ex) {
                if (!session.CancellationToken.IsCancellationRequested)
                {
                    AppendToLog("AI 분류 오류", ex.Message);
                    ShowTrayNotification("AI 분류 오류", $"서버 접속 중 에러 발생: {ex.Message}", 5000);
                }
                if (!sessionHandedOff)
                {
                    CompletePromptExecutionSession(session);
                }
            } catch (Exception ex) { 
                AppendToLog("AI 분류 오류", ex.Message); 
                ShowTrayNotification("AI 분류 오류", $"서버 접속 중 에러 발생: {ex.Message}", 5000);
                if (!sessionHandedOff)
                {
                    CompletePromptExecutionSession(session);
                }
            }
        }
        public async Task RunAutoPromptWithPresetArgumentsAsync(string selectedText, string classificationText, IntPtr triggerHandle, IntPtr focusedControlHandle, IDictionary<string, string> presetArguments, bool autoSubmitWhenReady = false)
        {
            PromptExecutionSession session = BeginPromptExecutionSession();
            try
            {
                await ProcessTextLogicAsync(selectedText, classificationText, triggerHandle, focusedControlHandle, presetArguments, autoSubmitWhenReady, session);
            }
            catch
            {
                CompletePromptExecutionSession(session);
                throw;
            }
        }
        internal AutoPromptSelectionDefinition GetAutoPromptSelectionDefinition()
        {
            return _autoPromptSelectionDefinition ??
                AutoPromptSelectionDefinitionBuilder.Build(Enumerable.Empty<PromptItem>());
        }

        internal Task<AutoPromptResolution> ResolveAutoPromptAsync(string classificationText, PromptExecutionSession session)
        {
            AutoPromptSelectionDefinition definition = GetAutoPromptSelectionDefinition();
            IDictionary<string, AutoPromptInputValue> inputValues =
                new Dictionary<string, AutoPromptInputValue>(StringComparer.OrdinalIgnoreCase)
                {
                    { AutoPromptInputTypeCatalog.Text, AutoPromptInputValue.FromText(AutoPromptInputTypeCatalog.Text, classificationText) }
                };
            return ResolveAutoPromptAsync(definition, inputValues, classificationText, session);
        }

        internal async Task<AutoPromptResolution> ResolveAutoPromptAsync(
            AutoPromptSelectionDefinition definition,
            IDictionary<string, AutoPromptInputValue> inputValues,
            string keywordText,
            PromptExecutionSession session)
        {
            session.ThrowIfCancellationRequested();
            if (definition == null || !definition.Candidates.Any())
            {
                if (definition != null && definition.Diagnostics.Any())
                {
                    ShowTrayNotification("Auto prompt settings", "No valid auto prompt is configured. Check the prompt input conditions.", 5000);
                }

                return null;
            }

            PromptItem keywordMatch = FindPromptByKeyword(
                definition.Candidates.Select(candidate => candidate.Prompt),
                keywordText ?? string.Empty);
            if (keywordMatch != null)
            {
                return new AutoPromptResolution
                {
                    Prompt = keywordMatch,
                    IsAutoMode = false
                };
            }

            AutoPromptSelectionDefinition usableDefinition =
                AutoPromptSelectionDefinitionBuilder.FilterForUsableInputs(definition, inputValues);
            if (!usableDefinition.Candidates.Any())
            {
                ShowTrayNotification(
                    "Auto prompt",
                    "No auto prompt can be evaluated because a required input is unavailable.",
                    5000);
                return null;
            }

            try
            {
                PromptItem chosenPrompt = await _promptService.IdentifyPromptByAiAsync(
                    usableDefinition,
                    inputValues,
                    _currentServerSettings,
                    session.CancellationToken);
                session.ThrowIfCancellationRequested();
                if (chosenPrompt == null)
                {
                    ShowTrayNotification("Auto prompt", "No matching auto prompt was found.", 5000);
                    return null;
                }

                return new AutoPromptResolution
                {
                    Prompt = chosenPrompt,
                    IsAutoMode = true
                };
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                AppendToLog("Auto prompt classification error", ex.Message);
                ShowTrayNotification("Auto prompt error", $"Prompt classification failed: {ex.Message}", 5000);
                return null;
            }
        }

        private static PromptItem FindPromptByKeyword(IEnumerable<PromptItem> prompts, string routingText)
        {
            string matchedKeyword;
            return FindPromptByKeyword(prompts, routingText, out matchedKeyword);
        }

        private static PromptItem FindPromptByKeyword(IEnumerable<PromptItem> prompts, string routingText, out string matchedKeyword)
        {
            matchedKeyword = null;
            string promptRoutingText = routingText ?? string.Empty;
            PromptItem keywordMatch = null;

            foreach (var prompt in prompts ?? Enumerable.Empty<PromptItem>())
            {
                if (prompt.Keywords == null) continue;
                foreach (var keyword in prompt.Keywords.OrderByDescending(value => value.Length))
                {
                    if (!string.IsNullOrWhiteSpace(keyword) && promptRoutingText.Trim().Equals(keyword.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        if (matchedKeyword == null || keyword.Length > matchedKeyword.Length)
                        {
                            keywordMatch = prompt;
                            matchedKeyword = keyword;
                        }
                    }
                }
            }

            return keywordMatch;
        }

        internal async Task<bool> TryRunPromptByKeywordWithPresetArgumentsAsync(
            string routingText,
            string selectedText,
            IntPtr triggerHandle,
            IntPtr focusedControlHandle,
            IDictionary<string, string> presetArguments,
            bool autoSubmitWhenReady = false)
        {
            PromptItem keywordMatch = FindPromptByKeyword(_settingsService.LoadPrompts(), routingText);
            if (keywordMatch == null)
            {
                return false;
            }

            PromptExecutionSession session = BeginPromptExecutionSession();
            try
            {
                await ExecutePromptAndShowPopup(
                    keywordMatch,
                    selectedText,
                    false,
                    triggerHandle,
                    focusedControlHandle,
                    presetArguments,
                    autoSubmitWhenReady,
                    session);
                return true;
            }
            catch
            {
                CompletePromptExecutionSession(session);
                throw;
            }
        }

        internal async Task RunResolvedPromptWithPresetArgumentsAsync(AutoPromptResolution resolution, string selectedText, IntPtr triggerHandle, IntPtr focusedControlHandle, IDictionary<string, string> presetArguments, bool autoSubmitWhenReady, PromptExecutionSession session)
        {
            if (resolution == null || resolution.Prompt == null)
            {
                CompletePromptExecutionSession(session);
                return;
            }

            await ExecutePromptAndShowPopup(
                resolution.Prompt,
                selectedText,
                resolution.IsAutoMode,
                triggerHandle,
                focusedControlHandle,
                presetArguments,
                autoSubmitWhenReady,
                session);
        }
        public async Task RunManualPromptWithPresetArgumentsAsync(PromptItem item, string selectedText, IntPtr triggerHandle, IntPtr focusedControlHandle, IDictionary<string, string> presetArguments, bool autoSubmitWhenReady = false)
        {
            PromptExecutionSession session = BeginPromptExecutionSession();
            try
            {
                await RunManualPromptWithPresetArgumentsAsync(item, selectedText, triggerHandle, focusedControlHandle, presetArguments, autoSubmitWhenReady, session);
            }
            catch
            {
                CompletePromptExecutionSession(session);
                throw;
            }
        }
        internal async Task RunManualPromptWithPresetArgumentsAsync(PromptItem item, string selectedText, IntPtr triggerHandle, IntPtr focusedControlHandle, IDictionary<string, string> presetArguments, bool autoSubmitWhenReady, PromptExecutionSession session)
        {
            await ExecutePromptAndShowPopup(item, selectedText, false, triggerHandle, focusedControlHandle, presetArguments, autoSubmitWhenReady, session);
        }
        private async Task RunSpecificPromptLogic(PromptItem item)
        {
            await _actionService.RunPromptAsync(item, CommonActionSource.Foreground, false);
        }

        private PopupForm CreateExecutionPopup(PromptExecutionSession session)
        {
            if (!IsCurrentPromptExecutionSession(session))
            {
                return null;
            }

            CloseCachedPopup();
            if (!IsCurrentPromptExecutionSession(session))
            {
                return null;
            }

            var popup = new PopupForm(this, _settingsService.LoadPrompts());
            popup.AttachExecutionSession(session);
            popup.FormClosed += PopupForm_FormClosed;
            popup.Activated += PopupForm_Activated;
            popup.Deactivate += PopupForm_Deactivate;
            _cachedPopup = popup;
            return popup;
        }

        private void PopupForm_Activated(object sender, EventArgs e)
        {
            if (ReferenceEquals(_cachedPopup, sender))
            {
                SuspendMainPanelForPopupForm();
            }
        }

        private void PopupForm_Deactivate(object sender, EventArgs e)
        {
            if (ReferenceEquals(_cachedPopup, sender))
            {
                _mainPanelCoordinator?.ResumeAfterPopupForm();
            }
        }

        private void PopupForm_FormClosed(object sender, FormClosedEventArgs e)
        {
            PopupForm popup = sender as PopupForm;
            if (popup != null)
            {
                popup.FormClosed -= PopupForm_FormClosed;
                popup.Activated -= PopupForm_Activated;
                popup.Deactivate -= PopupForm_Deactivate;
            }

            if (ReferenceEquals(_cachedPopup, popup))
            {
                _cachedPopup = null;
            }

            if (!IsPopupFormOpen())
            {
                _mainPanelCoordinator?.ResumeAfterPopupForm();
            }
        }

        private static string GetPresetArgumentValue(IDictionary<string, string> presetArguments, string argumentName)
        {
            if (presetArguments == null || string.IsNullOrWhiteSpace(argumentName))
            {
                return string.Empty;
            }

            string value;
            if (presetArguments.TryGetValue(argumentName, out value))
            {
                return value ?? string.Empty;
            }

            var matchedPair = presetArguments.FirstOrDefault(pair => string.Equals(pair.Key, argumentName, StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrEmpty(matchedPair.Key))
            {
                return string.Empty;
            }

            return matchedPair.Value ?? string.Empty;
        }

        private void CloseCachedPopup()
        {
            var popup = _cachedPopup;
            _cachedPopup = null;

            if (popup == null || popup.IsDisposed)
            {
                return;
            }

            popup.Close();
        }

        internal bool TryFillPopupFocusedArgument(string text)
        {
            return _cachedPopup != null &&
                   !_cachedPopup.IsDisposed &&
                   _cachedPopup.Visible &&
                   _cachedPopup.TryFillFocusedArgument(text);
        }

        internal async Task<string> ResolveClipboardPlaceholderAsync(CancellationToken cancellationToken)
        {
            if (_ocrProcessingService == null)
            {
                throw new InvalidOperationException("OCR service is not initialized.");
            }

            var resolver = new ClipboardPlaceholderResolver(_ocrProcessingService);
            return await resolver.ResolveAsync(cancellationToken).ConfigureAwait(false);
        }

        internal async Task<IDictionary<string, string>> ResolveReservedArgumentsAsync(
            PromptItem item,
            IDictionary<string, string> presetArguments,
            CancellationToken cancellationToken)
        {
            bool clipboardRequired = PromptItem.UsesClipboardParameter(item) && !ContainsArgumentKey(presetArguments, "clipboard");
            bool pinRequired = PromptItem.UsesReservedParameter(item, "pin");
            if (!clipboardRequired && !pinRequired)
            {
                return presetArguments;
            }

            Dictionary<string, string> values = presetArguments == null
                ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(presetArguments, StringComparer.OrdinalIgnoreCase);
            if (pinRequired)
            {
                MainPanelCoordinator panel = _mainPanelCoordinator;
                values["pin"] = panel == null || panel.IsDisposed
                    ? await PinnedControlTextService.ReadSavedAsync(cancellationToken).ConfigureAwait(false)
                    : await panel.ReadPinnedControlTextAsync(cancellationToken).ConfigureAwait(false);
            }
            if (clipboardRequired)
                values["clipboard"] = await ResolveClipboardPlaceholderAsync(cancellationToken).ConfigureAwait(false);
            return values;
        }

        private static bool ContainsArgumentKey(IDictionary<string, string> values, string key)
        {
            return values != null &&
                   values.Keys.Any(candidate => string.Equals(candidate, key, StringComparison.OrdinalIgnoreCase));
        }

        private HistoryItem BuildInitialHistoryEntry(PromptItem item, string finalPrompt, string resolvedSystemPrompt, IDictionary<string, string> presetArguments, bool isAutoMode, string selectedText, string fullText)
        {
            var factory = new PromptHistoryEntryFactory(_currentServerSettings, _settingsService);
            return factory.CreateInitial(
                item,
                finalPrompt,
                resolvedSystemPrompt,
                presetArguments == null
                    ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, string>(presetArguments, StringComparer.OrdinalIgnoreCase),
                isAutoMode,
                selectedText,
                fullText);
        }

        private async Task ExecutePromptAndShowPopup(PromptItem item, string selectedText, bool isAutoMode, IntPtr triggerHandle, IntPtr focusedControlHandle, IDictionary<string, string> presetArguments, bool autoSubmitWhenReady, PromptExecutionSession session)
        {
            string fullText = null;
            string finalPrompt = null;
            string resolvedSystemPrompt = null;
            PopupForm popup = null;
            bool hasArguments = false;
            bool shouldAutoExecute = false;

            try
            {
                session.ThrowIfCancellationRequested();
                presetArguments = await ResolveReservedArgumentsAsync(
                    item,
                    presetArguments,
                    session.CancellationToken).ConfigureAwait(false);
                session.ThrowIfCancellationRequested();
                resolvedSystemPrompt = SystemPromptCatalog.Resolve(item, _currentServerSettings);
                finalPrompt = PromptItem.ReplaceReservedParameters(
                    item.Prompt,
                    selectedText,
                    fullText,
                    item.RagContent,
                    presetArguments);
                hasArguments = PromptItem.GetEffectiveArguments(item).Any();
                shouldAutoExecute = !hasArguments;
                session.ThrowIfCancellationRequested();
                this.Invoke(new Action(() =>
                {
                    if (!IsCurrentPromptExecutionSession(session))
                    {
                        return;
                    }

                    popup = CreateExecutionPopup(session);
                    if (popup == null)
                    {
                        return;
                    }

                    popup.SetupForPrompt(item, selectedText, fullText, isAutoMode, true, triggerHandle, focusedControlHandle);
                    if (presetArguments != null)
                    {
                        popup.SetArgumentValues(presetArguments);
                    }
                    if (hasArguments && autoSubmitWhenReady && popup.HasAllArgumentsFilled())
                    {
                        shouldAutoExecute = true;
                    }
                    if (shouldAutoExecute)
                    {
                        popup.SetLoadingState();
                    }
                }));
                session.ThrowIfCancellationRequested();
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog(
                    "Prompt execution failed - Build prompt message",
                    $"Prompt: {item?.Title}\n{ex}");
                CompletePromptExecutionSession(session);
                throw;
            }

            if (popup == null)
            {
                CompletePromptExecutionSession(session);
                return;
            }

            if (hasArguments)
            {
                if (shouldAutoExecute)
                {
                    popup.AutoSubmitArguments();
                }
                return;
            }

            var newEntry = BuildInitialHistoryEntry(item, finalPrompt, resolvedSystemPrompt, presetArguments, isAutoMode, selectedText, fullText);

            OpenAiApiResponse finalResponse = null;
            try
            {
                System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                finalResponse = await _promptService.ExecuteApiWithToolLoopAsync(
                    finalPrompt,
                    item,
                    _currentServerSettings,
                    session.CancellationToken);
                sw.Stop();
                session.ThrowIfCancellationRequested();

                if (finalResponse?.Choices == null || !finalResponse.Choices.Any())
                {
                    LoggingService.AppendToLog(
                        "Prompt execution failed - Apply API response",
                        $"Prompt: {item?.Title}\nReason: API response did not include choices.\nRaw response:\n{finalResponse?.RawJson}");
                    BeginPromptExecutionCommitOrThrow(session);
                    session.ThrowIfCancellationRequested();
                    this.Invoke(new Action(() => popup.FinalizeWithError(newEntry, "Error", "No response from API")));
                    return;
                }

                string result = _promptService.ApplyResponseStrategy(finalResponse.Choices[0].Message.Content, _currentServerSettings);
                Exception autoAppendException = null;
                bool postActionExecuted = false;
                FollowingActionExecutionPlan followingAction = await ResolveFollowingActionPlanAsync(
                    item,
                    selectedText,
                    result,
                    session.CancellationToken);
                session.ThrowIfCancellationRequested();
                try
                {
                    await PerformAutoAppendAsync(
                        selectedText,
                        result,
                        followingAction.ActionType,
                        false,
                        triggerHandle,
                        focusedControlHandle,
                        session);
                    postActionExecuted = await PerformFollowingActionPostActionAsync(
                        followingAction,
                        item.Title,
                        triggerHandle,
                        focusedControlHandle,
                        session);
                    followingAction.PostActionExecuted = postActionExecuted;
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
                        $"Prompt: {item?.Title}\nAction: Auto append or following action\n{appendEx}");
                }
                followingAction.ApplyToHistory(newEntry);

                BeginPromptExecutionCommitOrThrow(session);
                session.ThrowIfCancellationRequested();
                this.Invoke(new Action(() =>
                {
                    popup.FinalizeWithResponse(newEntry, result, finalResponse.RawJson, null, finalResponse.FullTranscript, null, finalResponse, sw.ElapsedMilliseconds);
                    if (postActionExecuted)
                    {
                        popup.PulseTopOnceAfterExternalAction();
                    }
                    if (autoAppendException != null)
                    {
                        popup.AddSupplementalErrorHistoryEntry(newEntry, "Auto Append Error", autoAppendException.Message);
                    }
                }));

                if (autoAppendException == null &&
                    !string.IsNullOrEmpty(_currentServerSettings.PromptHubUrl) &&
                    !string.IsNullOrEmpty(item.CreatorId))
                {
                    new RuntimeHubClient(
                        _currentServerSettings.PromptHubUrl).RecordUsageInBackground(
                        item.Id,
                        item.CreatorId,
                        _currentServerSettings.UserId,
                        session.CancellationToken);
                }
            }
            catch (OperationCanceledException ex)
            {
                if (!session.CancellationToken.IsCancellationRequested)
                {
                    try
                    {
                        BeginPromptExecutionCommitOrThrow(session);
                        this.Invoke(new Action(() => popup.FinalizeWithError(newEntry, "Exception", ex.Message, finalResponse?.RawJson, finalResponse?.FullTranscript)));
                    }
                    catch (OperationCanceledException)
                    {
                    }
                }
            }
            catch (PromptExecutionException ex)
            {
                finalResponse = ex.Response ?? finalResponse;
                LoggingService.AppendToLog(
                    "Prompt execution failed - Popup prompt",
                    $"Prompt: {item?.Title}\n{ex}");
                try
                {
                    BeginPromptExecutionCommitOrThrow(session);
                    session.ThrowIfCancellationRequested();
                    this.Invoke(new Action(() => popup.FinalizeWithError(newEntry, "Exception", ex.Message, finalResponse?.RawJson, finalResponse?.FullTranscript)));
                }
                catch (OperationCanceledException)
                {
                }
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog(
                    "Prompt execution failed - Popup prompt",
                    $"Prompt: {item?.Title}\n{ex}");
                try
                {
                    BeginPromptExecutionCommitOrThrow(session);
                    session.ThrowIfCancellationRequested();
                    this.Invoke(new Action(() => popup.FinalizeWithError(newEntry, "Exception", ex.Message, finalResponse?.RawJson, finalResponse?.FullTranscript)));
                }
                catch (OperationCanceledException)
                {
                }
            }
            finally
            {
                CompletePromptExecutionSession(session);
            }
        }
        public Task<OpenAiApiResponse> ExecuteApiWithToolLoop(string finalPrompt, PromptItem item)
        {
            return ExecuteApiWithToolLoop(finalPrompt, item, CancellationToken.None);
        }

        internal async Task<OpenAiApiResponse> ExecuteApiWithToolLoop(string finalPrompt, PromptItem item, CancellationToken cancellationToken)
        {
            return await _promptService.ExecuteApiWithToolLoopAsync(finalPrompt, item, _currentServerSettings, cancellationToken);
        }
        public HotkeyRegistrationResult RegisterAllHotkeys()
        {
            if (_hotkeyManager == null || _hotkeyCaptureSuspendDepth > 0)
            {
                return new HotkeyRegistrationResult();
            }

            return _hotkeyManager.RegisterAll(_settingsService.LoadServerSettings(), _settingsService.LoadPrompts());
        }

        internal void SuspendRegisteredHotkeysForCapture()
        {
            _hotkeyCaptureSuspendDepth++;
            if (_hotkeyCaptureSuspendDepth == 1)
            {
                _hotkeyManager?.UnregisterAll();
            }
        }

        internal void ResumeRegisteredHotkeysAfterCapture(IWin32Window owner = null)
        {
            if (_hotkeyCaptureSuspendDepth <= 0)
            {
                return;
            }

            _hotkeyCaptureSuspendDepth--;
            if (_hotkeyCaptureSuspendDepth > 0 || _hotkeyManager == null || IsDisposed || Disposing)
            {
                return;
            }

            HotkeyRegistrationResult result = RegisterAllHotkeys();
            ShowHotkeyRegistrationFailures(result, owner ?? this);
        }

        public void AppendToLog(string title, string details = "") => LoggingService.AppendToLog(title, details);
        public void ShowError(string message, string details = "")
        {
            ShowErrorDialog(message, details, null);
        }

        internal void ShowException(string message, Exception exception,
            [CallerMemberName] string member = "", [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        {
            ShowErrorDialog(message, exception.Message, exception, member, file, line);
        }

        private void ShowErrorDialog(string message, string details, Exception exception,
            [CallerMemberName] string member = "", [CallerFilePath] string file = "", [CallerLineNumber] int line = 0)
        {
            if (!string.IsNullOrEmpty(details)) AppendToLog($"[ERROR] {message}", details);
            this.Invoke(new Action(() => DiagnosticMessageBox.Show(message, "오류",
                icon: MessageBoxIcon.Error, exception: exception, details: details, member: member, file: file, line: line)));
        }
        private HotkeyRegistrationResult ReloadRuntimeServicesFromSettingsForm()
        {
            SuppressSharedConfigReloadsBriefly();
            return ReloadRuntimeServices(true);
        }

        private HotkeyRegistrationResult ReloadRuntimeServices(bool invalidateCache = false)
        {
            if (invalidateCache)
            {
                _settingsService.InvalidateCache();
            }

            _currentServerSettings = _settingsService.LoadServerSettings();
            _apiService = new OpenAiApiService(_currentServerSettings);
            _ocrService = new OcrService(_currentServerSettings);
            _ocrProcessingService = new OcrProcessingService(_ocrService);
            _promptService = new PromptExecutionService(_apiService, _settingsService);
            _autoPromptSelectionDefinition = AutoPromptSelectionDefinitionBuilder.Build(_settingsService.LoadPrompts());
            foreach (AutoPromptSelectionDiagnostic diagnostic in _autoPromptSelectionDefinition.Diagnostics)
            {
                AppendToLog(
                    "Auto prompt settings validation",
                    "PromptId=" + diagnostic.PromptId + "; Title=" + diagnostic.PromptTitle + "; " + diagnostic.Message);
            }
            _ = WebHubBannerService.RefreshBannerCacheAsync(_currentServerSettings?.PromptHubUrl);

            if (_hotkeyManager != null)
            {
                return RegisterAllHotkeys();
            }

            return new HotkeyRegistrationResult();
        }

        private void ShowHotkeyRegistrationFailures(HotkeyRegistrationResult result, IWin32Window owner = null)
        {
            if (result == null || !result.HasFailures)
            {
                return;
            }

            string failedHotkeys = string.Join(
                Environment.NewLine,
                result.Failures.Select(failure => $"- {failure.DisplayName}: {failure.ErrorMessage}"));
            string message =
                "설정은 저장되었지만 다음 단축키를 등록하지 못했습니다."
                + Environment.NewLine + Environment.NewLine
                + failedHotkeys
                + Environment.NewLine + Environment.NewLine
                + $"성공 {result.RegisteredCount}개 / 시도 {result.AttemptedCount}개";

            DiagnosticMessageBox.Show(message, "단축키 등록 확인 필요", MessageBoxButtons.OK, MessageBoxIcon.Warning, owner ?? this);
        }

        private void InitializeSharedConfigWatcher()
        {
            _sharedConfigWatcher = new FileSystemWatcher(SettingsService.AppFolderPath)
            {
                Filter = "*.json",
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.CreationTime | NotifyFilters.Size
            };

            _sharedConfigWatcher.Changed += HandleSharedConfigFileChanged;
            _sharedConfigWatcher.Created += HandleSharedConfigFileChanged;
            _sharedConfigWatcher.Deleted += HandleSharedConfigFileChanged;
            _sharedConfigWatcher.Renamed += HandleSharedConfigFileRenamed;
            _sharedConfigWatcher.EnableRaisingEvents = true;
        }

        private void HandleSharedConfigFileChanged(object sender, FileSystemEventArgs e)
        {
            if (IsSharedConfigFile(e.FullPath))
            {
                QueueRuntimeReload();
            }
        }

        private void HandleSharedConfigFileRenamed(object sender, RenamedEventArgs e)
        {
            if (IsSharedConfigFile(e.FullPath))
            {
                QueueRuntimeReload();
            }
        }

        private bool IsSharedConfigFile(string fullPath)
        {
            return string.Equals(fullPath, SettingsService.PromptsFilePath, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(fullPath, SettingsService.ServerConfigFilePath, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(fullPath, SettingsService.ToolsFilePath, StringComparison.OrdinalIgnoreCase);
        }

        private void SuppressSharedConfigReloadsBriefly()
        {
            lock (_sharedConfigReloadLock)
            {
                _suppressSharedConfigReloadUntilUtc = DateTime.UtcNow.AddMilliseconds(1000);
                _sharedConfigReloadTimer?.Dispose();
                _sharedConfigReloadTimer = null;
            }
        }

        private bool IsSharedConfigReloadSuppressed()
        {
            lock (_sharedConfigReloadLock)
            {
                return DateTime.UtcNow < _suppressSharedConfigReloadUntilUtc;
            }
        }

        private void QueueRuntimeReload()
        {
            lock (_sharedConfigReloadLock)
            {
                if (DateTime.UtcNow < _suppressSharedConfigReloadUntilUtc)
                {
                    return;
                }

                _sharedConfigReloadTimer?.Dispose();
                _sharedConfigReloadTimer = new System.Threading.Timer(_ =>
                {
                    try
                    {
                        if (IsDisposed || IsSharedConfigReloadSuppressed())
                        {
                            return;
                        }

                        if (InvokeRequired)
                        {
                            BeginInvoke(new Action(() =>
                            {
                                if (!IsSharedConfigReloadSuppressed())
                                {
                                    ReloadRuntimeServices(true);
                                }
                            }));
                        }
                        else
                        {
                            ReloadRuntimeServices(true);
                        }
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                }, null, 250, Timeout.Infinite);
            }
        }
        public Task<FollowingActionExecutionPlan> ResolveFollowingActionPlanAsync(PromptItem item, string selectedText, string resultText)
        {
            return ResolveFollowingActionPlanAsync(
                item,
                selectedText,
                resultText,
                CancellationToken.None);
        }

        internal async Task<FollowingActionExecutionPlan> ResolveFollowingActionPlanAsync(PromptItem item, string selectedText, string resultText, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            FollowingActionExecutionPlan Complete(FollowingActionExecutionPlan plan)
            {
                LoggingService.AppendToLog("Following Action Resolved",
                    $"Mode: {plan.SelectionMode}\nPreset: {plan.PresetName}\nActionType: {plan.ActionType}\nPopupSkip: {plan.PopupSkip}");
                return plan;
            }
            if (item == null)
            {
                return Complete(FollowingActionExecutionPlan.None());
            }

            List<FollowingActionPreset> presets = item.FollowingActionPresets?
                .Where(preset => preset != null && !string.IsNullOrWhiteSpace(preset.Name))
                .ToList() ?? new List<FollowingActionPreset>();

            if (item.UseAiFollowingAction)
            {
                if (presets.Count == 0)
                {
                    return Complete(FollowingActionExecutionPlan.None("AI 선택 실패", "선택 가능한 후속 액션 프리셋이 없습니다."));
                }

                FollowingActionSelectionResult selection = await _promptService.SelectFollowingActionByAiAsync(
                    item,
                    selectedText,
                    resultText,
                    _currentServerSettings,
                    cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                if (selection != null && selection.Succeeded && selection.Preset != null)
                {
                    return Complete(FollowingActionExecutionPlan.FromPreset(selection.Preset, true));
                }

                string error = selection == null ? "AI 선택 결과가 비어 있습니다." : selection.Error;
                return Complete(FollowingActionExecutionPlan.None("AI 선택 실패", error));
            }

            if (item.SelectedFollowingActionPresetId.HasValue)
            {
                Guid selectedId = item.SelectedFollowingActionPresetId.Value;
                FollowingActionPreset preset = presets.FirstOrDefault(candidate => candidate.Id == selectedId);
                if (preset != null)
                {
                    return Complete(FollowingActionExecutionPlan.FromPreset(preset, false));
                }
            }

            return Complete(FollowingActionExecutionPlan.FromPromptDefaults(item));
        }

        public Task PerformAutoAppendAsync(
            string originalText,
            string newText,
            PromptActionType actionType,
            bool isDirectOcr = false,
            IntPtr targetWindowHandle = default(IntPtr),
            IntPtr targetFocusedControlHandle = default(IntPtr))
        {
            return PerformAutoAppendAsync(
                originalText,
                newText,
                actionType,
                isDirectOcr,
                targetWindowHandle,
                targetFocusedControlHandle,
                null);
        }

        internal Task PerformAutoAppendAsync(
            string originalText,
            string newText,
            PromptActionType actionType,
            bool isDirectOcr,
            IntPtr targetWindowHandle,
            IntPtr targetFocusedControlHandle,
            PromptExecutionSession session)
        {
            CancellationToken cancellationToken = session == null
                ? CancellationToken.None
                : session.CancellationToken;
            cancellationToken.ThrowIfCancellationRequested();

            if (PromptActionTypeBehavior.SuppressesTextApplication(actionType))
            {
                return Task.CompletedTask;
            }

            if (PromptActionTypeBehavior.WritesToClipboard(actionType))
            {
                ClipboardController.SetText(newText ?? string.Empty);
                return Task.CompletedTask;
            }

            if (!PromptActionTypeBehavior.AppliesToTarget(actionType))
            {
                throw new ArgumentOutOfRangeException(nameof(actionType), actionType, "Unsupported prompt action type.");
            }

            return Task.Run(async () => {
                string baseText = originalText ?? string.Empty;
                string replacementText = newText ?? string.Empty;
                string final = "";
                switch (actionType) {
                    case PromptActionType.AppendNewline: final = string.IsNullOrEmpty(baseText) ? Environment.NewLine + replacementText : baseText + Environment.NewLine + replacementText; break;
                    case PromptActionType.AppendSpace: final = baseText + (string.IsNullOrEmpty(baseText) ? "" : " ") + replacementText; break;
                    case PromptActionType.Replace: final = replacementText; break;
                }
                cancellationToken.ThrowIfCancellationRequested();
                if (!isDirectOcr) await Task.Delay(300, cancellationToken);
                await EnsurePasteTargetAsync(targetWindowHandle, targetFocusedControlHandle, cancellationToken).ConfigureAwait(false);

                using (ClipboardSnapshot snapshot = ClipboardController.TryCaptureSnapshot(out _))
                {
                    BeginPromptExecutionCommitOrThrow(session);
                    session?.ThrowIfCancellationRequested();

                    uint expectedSequenceNumber = snapshot?.SequenceNumber ?? 0;
                    try
                    {
                        expectedSequenceNumber = ClipboardController.SetTemporaryText(final);
                        if (targetWindowHandle != IntPtr.Zero
                            && !WindowManager.IsPasteTargetActive(targetWindowHandle, targetFocusedControlHandle))
                        {
                            throw new InvalidOperationException("The original paste target is no longer active. Paste was canceled.");
                        }

                        ClipboardController.EnsureTemporaryTextCurrent(final, expectedSequenceNumber);
                        SendKeys.SendWait("^v");
                        await Task.Delay(100).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        LoggingService.AppendToLog(
                            "Prompt execution failed - Apply result",
                            $"ActionType: {actionType}\nTargetWindowHandle: {targetWindowHandle}\nFocusedControlHandle: {targetFocusedControlHandle}\n{ex}");
                        throw new ClipboardOperationException("The text could not be pasted.", ex);
                    }
                    finally
                    {
                        ClipboardController.TryRestoreSnapshot(snapshot, expectedSequenceNumber);
                    }
                }
            });
        }

        private static async Task EnsurePasteTargetAsync(IntPtr targetWindowHandle, IntPtr targetFocusedControlHandle, CancellationToken cancellationToken = default(CancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (targetWindowHandle == IntPtr.Zero)
            {
                throw new InvalidOperationException("No paste target was captured. Paste was canceled.");
            }

            if (!WindowManager.TryRestoreForegroundWindow(targetWindowHandle, targetFocusedControlHandle))
            {
                throw new InvalidOperationException("The original paste target could not be restored. Paste was canceled.");
            }

            await Task.Delay(80, cancellationToken).ConfigureAwait(false);
            if (!WindowManager.IsPasteTargetActive(targetWindowHandle, targetFocusedControlHandle))
            {
                throw new InvalidOperationException("The original paste target is no longer active. Paste was canceled.");
            }
        }

        public Task<bool> PerformPromptPostActionAsync(PromptItem item)
        {
            if (item == null || item.PostActionHotkey == Keys.None)
            {
                return Task.FromResult(false);
            }

            return PerformPostActionShortcutAsync(
                item.PostActionHotkey,
                item.PostActionHotkeyModifiers,
                item.PostActionDelaySeconds,
                item.Title);
        }

        public Task<bool> PerformFollowingActionPostActionAsync(
            FollowingActionExecutionPlan plan,
            string promptTitle,
            IntPtr targetWindowHandle = default(IntPtr),
            IntPtr targetFocusedControlHandle = default(IntPtr))
        {
            return PerformFollowingActionPostActionAsync(
                plan,
                promptTitle,
                targetWindowHandle,
                targetFocusedControlHandle,
                null);
        }

        internal Task<bool> PerformFollowingActionPostActionAsync(
            FollowingActionExecutionPlan plan,
            string promptTitle,
            IntPtr targetWindowHandle,
            IntPtr targetFocusedControlHandle,
            PromptExecutionSession session)
        {
            if (plan == null || plan.PostActionHotkey == Keys.None)
            {
                return Task.FromResult(false);
            }

            return PerformPostActionShortcutAsync(
                plan.PostActionHotkey,
                plan.PostActionHotkeyModifiers,
                plan.PostActionDelaySeconds,
                promptTitle,
                targetWindowHandle,
                targetFocusedControlHandle,
                session);
        }

        private Task<bool> PerformPostActionShortcutAsync(
            Keys key,
            uint modifiers,
            decimal delaySecondsValue,
            string promptTitle,
            IntPtr targetWindowHandle = default(IntPtr),
            IntPtr targetFocusedControlHandle = default(IntPtr),
            PromptExecutionSession session = null)
        {
            if (key == Keys.None)
            {
                return Task.FromResult(false);
            }

            string sendKeys = BuildSendKeysShortcut(key, modifiers);
            if (string.IsNullOrEmpty(sendKeys))
            {
                LoggingService.AppendToLog("Prompt Post Action Skipped", $"Unsupported shortcut: {key}");
                return Task.FromResult(false);
            }

            decimal delaySeconds = Math.Max(0m, Math.Min(2m, delaySecondsValue));
            int delayMilliseconds = (int)Math.Round(delaySeconds * 1000m, MidpointRounding.AwayFromZero);

            return Task.Run(async () =>
            {
                try
                {
                    CancellationToken cancellationToken = session == null
                        ? CancellationToken.None
                        : session.CancellationToken;
                    cancellationToken.ThrowIfCancellationRequested();
                    if (delayMilliseconds > 0)
                    {
                        await Task.Delay(delayMilliseconds, cancellationToken).ConfigureAwait(false);
                    }

                    await EnsurePasteTargetAsync(targetWindowHandle, targetFocusedControlHandle, cancellationToken).ConfigureAwait(false);
                    BeginPromptExecutionCommitOrThrow(session);
                    session?.ThrowIfCancellationRequested();
                    SendKeys.SendWait(sendKeys);
                    LoggingService.AppendToLog(
                        "Prompt Post Action Executed",
                        $"Prompt: {promptTitle}\nShortcut: {FormatPostActionShortcut(key, modifiers)}\nDelaySeconds: {delaySeconds:0.0}");
                    return true;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    LoggingService.AppendToLog(
                        "Prompt execution failed - Apply result",
                        $"Prompt: {promptTitle}\nPostActionShortcut: {FormatPostActionShortcut(key, modifiers)}\n{ex}");
                    throw;
                }
            });
        }

        private static string BuildSendKeysShortcut(Keys key, uint modifiers)
        {
            return WindowsShortcutPolicy.BuildSendKeysShortcut(key, modifiers);
        }

        private static string FormatPostActionShortcut(Keys key, uint modifiers)
        {
            if (key == Keys.None)
            {
                return "None";
            }

            return FollowingActionExecutionPlan.FormatShortcut(key, modifiers);
        }

    }
}
