using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using CancellationToken = System.Threading.CancellationToken;

namespace LMReplacer
{
    internal sealed class MainPanelCoordinator : IDisposable, IMainPanelActionHost, IMainPanelWindowLayerHost, IMainPanelOcrCaptureHost, IMainPanelViewActions
    {
        private const int DefaultSampleRate = 16000;
        private const int DefaultChannels = 1;
        private const int StopWaitTimeoutMilliseconds = 120000;
        private const string FinalizingTranscriptStatusText = "Final transcript in progress...";
        private const string FinalizedTranscriptStatusText = "All captured speech has been transcribed.";

        private readonly Form1 _mainForm;
        private readonly MainPanelSettingsService _settingsService = new MainPanelSettingsService();
        private readonly SttSettingsService _sttSettingsService = new SttSettingsService();
        private readonly SttPromptRunner _promptRunner;
        private readonly SttCaptureService _captureService = new SttCaptureService();
        private readonly SttWebSocketClient _webSocketClient = new SttWebSocketClient();
        private readonly MainPanelSttTransportEvents _sttTransportEvents;
        private readonly SttSessionBuffer _sessionBuffer = new SttSessionBuffer();
        private readonly Timer _contextMonitorTimer = new Timer();
        private readonly PinnedTargetSelectionService _pinnedTargetSelectionService = new PinnedTargetSelectionService();
        private readonly MainPanelExternalTargetTracker _externalTargetTracker = new MainPanelExternalTargetTracker();
        private readonly MainPanelPinnedTargetResolver _pinnedTargetResolver = new MainPanelPinnedTargetResolver();
        private readonly MainPanelWindowLayerController _windowLayerController;
        private readonly MainPanelOcrCaptureController _ocrCaptureController;
        private readonly object _userActionLock = new object();
        private readonly MainPanelSttOperationController _sttOperationController;

        private readonly System.Threading.CancellationTokenSource _pinnedTextLifetime = new System.Threading.CancellationTokenSource();
        private readonly System.Threading.SemaphoreSlim _pinnedTextGate = new System.Threading.SemaphoreSlim(1, 1);
        private int _pinnedControlGeneration;
        private DateTime _nextPinnedControlRestoreUtc;
        private PinnedControlReference _pinnedControlReference;
        private string _pinnedControlCaptureError;
        private MainPanelSettings _settings;
        private SttSettings _sttSettings;
        private readonly Dictionary<CaptureOverlayColor, MainPanelOverlayForm> _overlayForms =
            new Dictionary<CaptureOverlayColor, MainPanelOverlayForm>();
        private MainPanelOverlayForm _overlayForm;
        private MainPanelControlForm _controlForm;
        private MainPanelPinnedTargetMarkerForm _pinnedTargetMarkerForm;
        private readonly List<Form> _captureHiddenMenuForms = new List<Form>();
        private bool _controlWasVisibleForCapture;
        private MainPanelState CurrentSttState => _sttOperationController.State;
        private string _statusText = "Ready.";
        private bool _statusCopiesSessionLog;
        private string _currentSessionId;
        private DateTime? _recordingStartedAt;
        private MainPanelExternalTargetContext _assistSessionContext;
        private string _transcriptText = string.Empty;
        private bool _isClosing;
        private bool _isDisposed;
        private bool _isUserActionRunning;
        private bool _isSelectingPinnedTarget;
        private bool _isCapturingPinnedControl;
        private string _activeManualPromptId;

        public const string PromptNoneId = "none";

        public MainPanelCoordinator(Form1 mainForm)
        {
            _mainForm = mainForm ?? throw new ArgumentNullException(nameof(mainForm));
            _mainForm.ActionService.RegisterMainPanelHost(this);
            _windowLayerController = new MainPanelWindowLayerController(_pinnedTargetResolver);
            _sttOperationController = new MainPanelSttOperationController(_userActionLock);
            _ocrCaptureController = new MainPanelOcrCaptureController(_mainForm.OcrProcessingService);
            _promptRunner = new SttPromptRunner(_mainForm);
            _contextMonitorTimer.Interval = 100;
            _contextMonitorTimer.Tick += ContextMonitorTimer_Tick;

            _sttTransportEvents = new MainPanelSttTransportEvents(_captureService, _webSocketClient);
            _sttTransportEvents.AudioChunkCaptured += CaptureService_AudioChunkCaptured;
            _sttTransportEvents.CaptureStopped += CaptureService_CaptureStopped;
            _sttTransportEvents.PartialTextReceived += WebSocketClient_PartialTextReceived;
            _sttTransportEvents.FinalTextReceived += WebSocketClient_FinalTextReceived;
            _sttTransportEvents.StatusReceived += WebSocketClient_StatusReceived;
            _sttTransportEvents.ErrorReceived += WebSocketClient_ErrorReceived;
            _sttTransportEvents.Terminated += WebSocketClient_Terminated;
        }

        #region Public API

        public event EventHandler Closed;

        public bool IsDisposed
        {
            get { return _isDisposed; }
        }

        public bool IsPinned
        {
            get { return _settings == null || _settings.CapturePanelPinned; }
        }

        public bool IsLayoutLocked
        {
            get { return _settings == null || _settings.LayoutLocked; }
        }

        private bool CanRunMainPanelAction
        {
            get
            {
                lock (_userActionLock)
                {
                    return CurrentSttState == MainPanelState.Idle &&
                           !_isUserActionRunning &&
                           _sttOperationController.GetCurrent() == null;
                }
            }
        }

        public void Show()
        {
            ThrowIfDisposed();

            if (AreManagedFormsMissing())
            {
                LoadState();
                _externalTargetTracker.CaptureCurrentExternalContext();
                CreateForms();
                ApplyInitialBounds();
                UpdateUiState();
            }

            foreach (MainPanelOverlayForm overlayForm in GetOverlayForms())
            {
                if (!overlayForm.Visible)
                {
                    ShowManagedForm(overlayForm);
                }
            }

            if (!_controlForm.Visible)
            {
                ShowManagedForm(_controlForm);
            }

            ApplyPanelModes();
            RefreshPromptItems();
            StartContextMonitorIfAllowed();
            UpdateUiState();
        }

        public void Activate()
        {
            if (_controlForm != null && !_controlForm.IsDisposed)
            {
                _controlForm.WindowState = FormWindowState.Normal;
                _controlForm.Activate();
            }
        }

        public bool TryActivatePinnedTargetIfMinimized()
        {
            ThrowIfDisposed();

            if (!IsPinned)
            {
                return false;
            }

            if (!_windowLayerController.TryRestoreMinimizedPinnedTarget(_settings, _externalTargetTracker.Snapshot()))
            {
                return false;
            }
            ApplyWindowLayerPolicy();
            UpdateUiState();
            return true;
        }

        public void RequestClose(bool applicationShutdown = false)
        {
            if (_isClosing || _isDisposed)
            {
                return;
            }

            _isClosing = true;
            PromptExecutionSession operation = GetCurrentSttOperation();
            if (applicationShutdown)
            {
                operation?.ForceCancel(PromptExecutionCancellationReason.ApplicationShutdown);
            }
            else
            {
                operation?.Cancel(PromptExecutionCancellationReason.MainPanelClosed);
            }

            CompleteSpeechCapture(operation, string.Empty);
            _mainForm.ActionService.UnregisterMainPanelHost(this);

            try
            {
                PersistState();
            }
            catch
            {
            }

            _contextMonitorTimer.Stop();

            try
            {
                _captureService.Stop();
            }
            catch
            {
            }

            try
            {
                _webSocketClient.Dispose();
            }
            catch
            {
            }

            foreach (MainPanelOverlayForm overlayForm in GetOverlayForms())
            {
                if (overlayForm != null && !overlayForm.IsDisposed)
                {
                    overlayForm.Close();
                }
            }

            ClearPinnedTargetMarker();

            if (_controlForm != null && !_controlForm.IsDisposed)
            {
                _controlForm.Close();
            }

            Dispose();
            Closed?.Invoke(this, EventArgs.Empty);
        }

        public void SuspendForSettingsForm()
        {
            SuspendContextMonitorForForegroundForm(_windowLayerController.SuspendForSettingsForm);
        }

        public void ResumeAfterSettingsForm()
        {
            ResumeContextMonitorAfterForegroundForm(_windowLayerController.ResumeAfterSettingsForm);
        }

        public void SuspendForPopupForm()
        {
            SuspendContextMonitorForForegroundForm(_windowLayerController.SuspendForPopupForm);
        }

        public void ResumeAfterPopupForm()
        {
            ResumeContextMonitorAfterForegroundForm(_windowLayerController.ResumeAfterPopupForm);
        }

        public async Task RunAutoPromptAsync()
        {
            await RunUserActionExclusiveAsync(
                () => _mainForm.ActionService.RunAutoPromptAsync(CommonActionSource.MainPanel, true, message => SetStatus(message), message => ShowInfo(message), true)).ConfigureAwait(false);
        }

        public Task RunManualPromptAsync()
        {
            return RunManualPromptAsync(null);
        }

        public async Task RunManualPromptAsync(string promptId)
        {
            string previousActivePromptId = _activeManualPromptId;
            _activeManualPromptId = string.IsNullOrWhiteSpace(promptId) ? null : promptId;
            try
            {
                await RunUserActionExclusiveAsync(
                    () => _mainForm.ActionService.RunManualPromptAsync(CommonActionSource.MainPanel, true, message => SetStatus(message), message => ShowInfo(message), true)).ConfigureAwait(false);
            }
            finally
            {
                _activeManualPromptId = previousActivePromptId;
            }
        }

        public async Task ToggleRecordingAsync()
        {
            await _mainForm.ActionService.ToggleSttAsync(ShowInfo).ConfigureAwait(false);
        }

        public async Task RunOcrAsync(CaptureOverlayColor color)
        {
            await RunOcrSequenceAsync(new[] { color }).ConfigureAwait(false);
        }

        public async Task RunOcrAsync()
        {
            await RunUserActionExclusiveAsync(RunInteractiveRectangleOcrCoreAsync).ConfigureAwait(false);
        }

        public async Task RunOcrSequenceAsync(IEnumerable<CaptureOverlayColor> colors)
        {
            List<CaptureOverlayColor> orderedColors = NormalizeColorSequence(colors);
            if (orderedColors.Count == 0)
            {
                return;
            }

            await RunUserActionExclusiveAsync(() => RunOcrSequenceCoreAsync(orderedColors)).ConfigureAwait(false);
        }

        private async Task RunUserActionExclusiveAsync(Func<Task> action)
        {
            if (action == null || !TryBeginUserAction())
            {
                return;
            }

            try
            {
                await action().ConfigureAwait(false);
            }
            finally
            {
                EndUserAction();
            }
        }

        private bool TryBeginUserAction()
        {
            lock (_userActionLock)
            {
                if (CurrentSttState != MainPanelState.Idle ||
                    _isUserActionRunning ||
                    _sttOperationController.GetCurrent() != null)
                {
                    return false;
                }

                _isUserActionRunning = true;
            }

            _externalTargetTracker.CaptureCurrentExternalContext();
            UpdateUiState();
            return true;
        }

        private void EndUserAction()
        {
            lock (_userActionLock)
            {
                _isUserActionRunning = false;
            }

            UpdateUiState();
        }

        private async Task RunOcrSequenceCoreAsync(IList<CaptureOverlayColor> colors)
        {
            IDictionary<string, string> capturedTexts = await CaptureOverlayTextsAsync(colors).ConfigureAwait(false);
            List<string> orderedTexts = new List<string>();
            foreach (CaptureOverlayColor color in colors)
            {
                string parameterName = CaptureOverlayColorCatalog.GetParameterName(color);
                string text;
                if (capturedTexts != null &&
                    capturedTexts.TryGetValue(parameterName, out text) &&
                    !string.IsNullOrWhiteSpace(text))
                {
                    orderedTexts.Add(text);
                }
            }

            if (orderedTexts.Count == 0)
            {
                SetStatus("OCR text was empty.");
                return;
            }

            MainPanelExternalTargetContext target = _externalTargetTracker.Snapshot();
            if (colors.Count == 1)
            {
                CaptureOverlayColor color = colors[0];
                string parameterName = CaptureOverlayColorCatalog.GetParameterName(color);
                string text;
                if (capturedTexts != null &&
                    capturedTexts.TryGetValue(parameterName, out text) &&
                    await TryRunOcrKeywordPromptAsync(
                        OcrPromptRouting.GetKeyword(color),
                        text,
                        target,
                        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                        {
                            { parameterName, text }
                        }).ConfigureAwait(false))
                {
                    SetStatus("OCR prompt started.");
                    return;
                }
            }

            PromptActionType actionType = _mainForm.CurrentServerSettings == null
                ? PromptActionType.AppendNewline
                : _mainForm.CurrentServerSettings.OcrActionType;

            if (PromptActionTypeBehavior.WritesToClipboard(actionType))
            {
                ClipboardController.SetText(string.Join(Environment.NewLine, orderedTexts));
                SetStatus("OCR text copied to clipboard.");
                return;
            }

            if (PromptActionTypeBehavior.SuppressesTextApplication(actionType))
            {
                SetStatus("OCR text output was suppressed.");
                return;
            }

            if (target == null || target.IsEmpty)
            {
                throw new InvalidOperationException("The original OCR paste target is unavailable. Paste was canceled.");
            }

            foreach (string text in orderedTexts)
            {
                await _mainForm.PerformAutoAppendAsync(
                    string.Empty,
                    text,
                    actionType,
                    true,
                    target.WindowHandle,
                    target.FocusedControlHandle).ConfigureAwait(false);
            }

            SetStatus("OCR text inserted.");
        }

        private async Task RunInteractiveRectangleOcrCoreAsync()
        {
            MainPanelExternalTargetContext target = _externalTargetTracker.Snapshot();
            Rectangle captureBounds;
            if (!TrySelectInteractiveOcrBounds(out captureBounds))
            {
                return;
            }

            SetStatus("Capturing OCR rectangle...");
            string text = await CaptureScreenRectangleTextAsync(captureBounds).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(text))
            {
                SetStatus("OCR text was empty.");
                return;
            }

            if (await TryRunOcrKeywordPromptAsync(
                OcrPromptRouting.RoiKeyword,
                text,
                target,
                null).ConfigureAwait(false))
            {
                SetStatus("OCR prompt started.");
                return;
            }

            PromptActionType actionType = _mainForm.CurrentServerSettings == null
                ? PromptActionType.AppendNewline
                : _mainForm.CurrentServerSettings.OcrActionType;

            if (PromptActionTypeBehavior.WritesToClipboard(actionType))
            {
                ClipboardController.SetText(text);
                SetStatus("OCR text copied to clipboard.");
                return;
            }

            if (PromptActionTypeBehavior.SuppressesTextApplication(actionType))
            {
                SetStatus("OCR text output was suppressed.");
                return;
            }

            if (target == null || target.IsEmpty)
            {
                throw new InvalidOperationException("The original OCR paste target is unavailable. Paste was canceled.");
            }

            await _mainForm.PerformAutoAppendAsync(
                string.Empty,
                text,
                actionType,
                true,
                target.WindowHandle,
                target.FocusedControlHandle).ConfigureAwait(false);
            SetStatus("OCR text inserted.");
        }

        private async Task<bool> TryRunOcrKeywordPromptAsync(
            string routingKeyword,
            string ocrText,
            MainPanelExternalTargetContext target,
            IDictionary<string, string> presetArguments)
        {
            if (string.IsNullOrWhiteSpace(routingKeyword) || string.IsNullOrWhiteSpace(ocrText))
            {
                return false;
            }

            IntPtr triggerHandle = target == null ? IntPtr.Zero : target.WindowHandle;
            IntPtr focusedControlHandle = target == null ? IntPtr.Zero : target.FocusedControlHandle;
            return await _mainForm.TryRunPromptByKeywordWithPresetArgumentsAsync(
                routingKeyword,
                ocrText,
                triggerHandle,
                focusedControlHandle,
                presetArguments,
                true).ConfigureAwait(false);
        }

        private bool TrySelectInteractiveOcrBounds(out Rectangle captureBounds)
        {
            captureBounds = Rectangle.Empty;
            using (MainPanelCaptureAreaSelectionForm selectionForm = new MainPanelCaptureAreaSelectionForm(CaptureOverlayColor.Red))
            {
                DialogResult result = _controlForm == null || _controlForm.IsDisposed
                    ? selectionForm.ShowDialog()
                    : selectionForm.ShowDialog(_controlForm);
                if (result != DialogResult.OK)
                {
                    return false;
                }

                captureBounds = selectionForm.SelectedBoundsOnScreen;
                return captureBounds.Width > 0 && captureBounds.Height > 0;
            }
        }

        public async Task CopyLastSessionLogAsync()
        {
            if (!_statusCopiesSessionLog)
            {
                return;
            }

            string clipboardText = SttLogService.GetLastSessionClipboardText();
            if (string.IsNullOrWhiteSpace(clipboardText))
            {
                ShowInfo("There is no STT session log to copy yet.");
                return;
            }

            ClipboardController.SetText(clipboardText);
            SetStatus(FinalizedTranscriptStatusText, true);
            await _externalTargetTracker.RestoreAsync(_externalTargetTracker.Snapshot()).ConfigureAwait(false);
        }

        public void OpenSettings()
        {
            SettingForm settingsForm = _mainForm.ShowSettingsForm();
            if (settingsForm == null)
            {
                return;
            }

            settingsForm.SelectFirstTab();
            settingsForm.TopMost = false;
            settingsForm.Activate();
            RefreshPromptItems();
        }

        public void EditPrompt(Guid promptId)
        {
            SettingForm settingsForm = _mainForm.ShowSettingsForm();
            if (!settingsForm.SelectPrompt(promptId))
                throw new InvalidOperationException("지정한 프롬프트를 찾을 수 없습니다. 버튼의 프롬프트를 다시 선택하세요.");
            settingsForm.TopMost = false;
            settingsForm.Activate();
        }

        public async Task TogglePinnedAsync()
        {
            if (_settings == null || _isSelectingPinnedTarget)
            {
                return;
            }

            if (_settings.CapturePanelPinned)
            {
                _settings.CapturePanelPinned = false;
                _pinnedControlGeneration++;
                _pinnedControlReference = null;
                _pinnedControlCaptureError = null;
                _settings.PinnedTextTarget = null;
                ClearPinnedTargetMarker();
                PersistState(true);
                ApplyPanelModes();
                UpdateUiState();
                return;
            }

            await SelectAndPinTargetAsync().ConfigureAwait(true);
        }

        public void BeginMoveControlPanel()
        {
            if (IsLayoutLocked || _controlForm == null || _controlForm.IsDisposed)
            {
                return;
            }

            WindowManager.BeginDragMove(_controlForm.Handle);
        }

        public void BeginMoveOverlay(CaptureOverlayColor color)
        {
            MainPanelOverlayForm overlayForm = GetOverlayForm(color);
            if (IsLayoutLocked || overlayForm == null || overlayForm.IsDisposed)
            {
                return;
            }

            WindowManager.BeginDragMove(overlayForm.Handle);
        }

        public void BeginSelectOverlayCaptureArea(CaptureOverlayColor color)
        {
            MainPanelOverlayForm overlayForm = GetOverlayForm(color);
            if (IsLayoutLocked || overlayForm == null || overlayForm.IsDisposed)
            {
                return;
            }

            using (MainPanelCaptureAreaSelectionForm selectionForm = new MainPanelCaptureAreaSelectionForm(color))
            {
                DialogResult result = selectionForm.ShowDialog(overlayForm);
                if (result != DialogResult.OK)
                {
                    return;
                }

                overlayForm.SetCaptureBoundsOnScreen(selectionForm.SelectedBoundsOnScreen);
                PersistState();
                ApplyWindowLayerPolicy();
            }
        }

        private async Task SelectAndPinTargetAsync()
        {
            _isSelectingPinnedTarget = true;
            _pinnedControlGeneration++;
            string previousStatus = _statusText;
            SetStatus("Click a target window or textbox to pin.");

            try
            {
                PinnedTargetSelectionResult result = await _pinnedTargetSelectionService
                    .SelectNextLeftClickAsync(GetPinnedTargetSelectionIgnoredHandles())
                    .ConfigureAwait(true);

                if (result == null)
                {
                    SetStatus(previousStatus);
                    return;
                }

                if (!UpdatePinnedTarget(result.WindowHandle))
                {
                    ClearPinnedTargetMarker();
                    SetStatus("Pinned target was unavailable.");
                    return;
                }

                _pinnedControlReference = null;
                _pinnedControlCaptureError = null;
                string textError = null;
                try
                {
                    PinnedControlResponse capture = await CapturePinnedControlAsync(
                        result, _pinnedTextLifetime.Token).ConfigureAwait(true);
                    _pinnedControlReference = capture.Target;
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is TimeoutException)
                {
                    textError = ex.Message;
                    _pinnedControlCaptureError = textError;
                    LoggingService.AppendToLog("Pinned Control Capture Failed", textError);
                }
                if (_isDisposed || _isClosing) return;
                _settings.PinnedTextTarget = _pinnedControlReference;
                _settings.CapturePanelPinned = true;
                ShowPinnedTargetMarker(result.ClickPointOnScreen);
                PersistState(true);
                ApplyPanelModes();
                SetStatus("Pinned to " + GetPinnedTargetDisplayName() + "." + (textError == null ? "" : " {pin}: " + textError));
                if (textError != null)
                    ShowInfo("창 pin은 지정했지만 텍스트박스 연결에 실패했습니다.\r\n\r\n" + textError);
            }
            finally
            {
                _isSelectingPinnedTarget = false;
                UpdateUiState();
            }
        }

        private async Task<PinnedControlResponse> CapturePinnedControlAsync(
            PinnedTargetSelectionResult selection, CancellationToken cancellationToken)
        {
            await _pinnedTextGate.WaitAsync(cancellationToken).ConfigureAwait(true);
            try
            {
                return await WithPinnedCaptureOverlaysHiddenAsync(() => PinnedControlTextService.CaptureAsync(
                    selection.WindowHandle, selection.ClickPointOnScreen, cancellationToken), cancellationToken).ConfigureAwait(true);
            }
            finally { _pinnedTextGate.Release(); }
        }

        private Task<PinnedControlResponse> RestorePinnedControlAsync(PinnedControlReference target, bool readText,
            int generation, CancellationToken cancellationToken)
        {
            return PinnedControlTextService.RestoreWithCaptureScopeAsync(target, readText, capture =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_isDisposed || _isClosing || !IsPinned || _isSelectingPinnedTarget || generation != _pinnedControlGeneration)
                    throw new InvalidOperationException("pin 대상이 변경됐습니다. 프롬프트를 다시 실행하세요.");
                return WithPinnedCaptureOverlaysHiddenAsync(capture, cancellationToken);
            }, cancellationToken);
        }

        private async Task<PinnedControlResponse> WithPinnedCaptureOverlaysHiddenAsync(
            Func<Task<PinnedControlResponse>> capture, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var visibleOverlays = GetOverlayForms().Cast<Form>()
                .Concat(_pinnedTargetMarkerForm == null ? Enumerable.Empty<Form>() : new Form[] { _pinnedTargetMarkerForm })
                .Where(form => !form.IsDisposed && form.Visible).ToArray();
            _isCapturingPinnedControl = true;
            try
            {
                foreach (var overlay in visibleOverlays) overlay.Hide();
                if (visibleOverlays.Length > 0)
                    await Task.Delay(60, cancellationToken).ConfigureAwait(true);

                return await capture().ConfigureAwait(true);
            }
            finally
            {
                _isCapturingPinnedControl = false;
                if (!_isDisposed && !_isClosing)
                {
                    foreach (var overlay in visibleOverlays)
                        if (!overlay.IsDisposed) ShowManagedForm(overlay);
                    InvalidateWindowLayerPolicy();
                    ApplyWindowLayerPolicy();
                }
            }
        }

        internal async Task<string> ReadPinnedControlTextAsync(CancellationToken cancellationToken)
        {
            using (var linked = System.Threading.CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _pinnedTextLifetime.Token))
            {
                string text = null;
                await InvokeOnUiThreadAsync(async () =>
                {
                    await _pinnedTextGate.WaitAsync(linked.Token).ConfigureAwait(true);
                    int generation = _pinnedControlGeneration;
                    try
                    {
                        if (!IsPinned || _isSelectingPinnedTarget)
                            throw new InvalidOperationException("{pin}을 사용하려면 텍스트박스에 pin을 지정하세요.");
                        PinnedControlReference target = _pinnedControlReference ?? _settings?.PinnedTextTarget;
                        if (target == null)
                            throw new InvalidOperationException(_pinnedControlCaptureError == null
                                ? "{pin} 텍스트박스 연결 정보가 없습니다. pin을 다시 지정하세요."
                                : "pin 텍스트박스 연결에 실패했습니다. " + _pinnedControlCaptureError);
                        var response = await RestorePinnedControlAsync(target, true, generation, linked.Token).ConfigureAwait(true);
                        linked.Token.ThrowIfCancellationRequested();
                        if (generation != _pinnedControlGeneration || !IsPinned)
                            throw new InvalidOperationException("pin 대상이 변경됐습니다. 프롬프트를 다시 실행하세요.");
                        ApplyRestoredPinnedControl(response.Target);
                        if (response.RecapturedAtPoint) SetStatus("{pin} 저장된 좌표에 pin을 다시 지정해 복원했습니다.");
                        text = response.Text;
                    }
                    catch (InvalidOperationException ex)
                    {
                        if (generation == _pinnedControlGeneration)
                        {
                            _pinnedControlReference = null;
                            _pinnedControlCaptureError = ex.Message;
                            SetStatus("{pin} 자동 복원 대기: " + ex.Message);
                        }
                        throw;
                    }
                    finally { _pinnedTextGate.Release(); }
                }, linked.Token).ConfigureAwait(false);
                return text;
            }
        }

        private async Task TryRestorePinnedControlAsync()
        {
            if (_isDisposed || _isClosing || !IsPinned || _isSelectingPinnedTarget || _pinnedControlReference != null ||
                _settings?.PinnedTextTarget == null || _pinnedTextGate.CurrentCount == 0 || DateTime.UtcNow < _nextPinnedControlRestoreUtc)
                return;
            int generation = _pinnedControlGeneration;
            bool entered = false;
            try
            {
                await _pinnedTextGate.WaitAsync(_pinnedTextLifetime.Token).ConfigureAwait(true);
                entered = true;
                var response = await RestorePinnedControlAsync(_settings.PinnedTextTarget, false, generation, _pinnedTextLifetime.Token).ConfigureAwait(true);
                if (_isDisposed || _isClosing || !IsPinned || generation != _pinnedControlGeneration) return;
                ApplyRestoredPinnedControl(response.Target);
                SetStatus(response.RecapturedAtPoint ? "{pin} 저장된 좌표에 pin을 다시 지정해 복원했습니다." : "{pin} 텍스트박스 연결을 자동 복원했습니다.");
            }
            catch (OperationCanceledException) when (_pinnedTextLifetime.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (_isDisposed || _isClosing || generation != _pinnedControlGeneration) return;
                if (_pinnedControlCaptureError != ex.Message)
                {
                    LoggingService.AppendToLog("Pinned Control Restore Failed", ex.Message);
                    SetStatus("{pin} 자동 복원 대기: " + ex.Message);
                }
                _pinnedControlCaptureError = ex.Message;
            }
            finally
            {
                _nextPinnedControlRestoreUtc = DateTime.UtcNow.AddSeconds(5);
                if (entered) _pinnedTextGate.Release();
            }
        }

        private void ApplyRestoredPinnedControl(PinnedControlReference target)
        {
            PinnedControlReference previous = _settings.PinnedTextTarget;
            bool changed = Newtonsoft.Json.JsonConvert.SerializeObject(previous) != Newtonsoft.Json.JsonConvert.SerializeObject(target);
            var candidate = _settings.Copy();
            candidate.PinnedTextTarget = target;
            candidate.PinnedTargetProcessName = target.ProcessName;
            candidate.PinnedTargetWindowTitle = target.WindowTitle;
            if (changed)
            {
                CaptureCurrentPanelBounds(candidate);
                candidate.LastPromptId = candidate.ManualPromptId;
                _settingsService.SaveOrThrow(candidate);
            }
            _settings = candidate;
            _pinnedControlReference = target;
            _pinnedControlCaptureError = null;
            _pinnedTargetResolver.Cache(new IntPtr(target.RootHandle));
            if (target.WindowOffsetX.HasValue && target.WindowOffsetY.HasValue &&
                WindowManager.TryGetWindowBounds(new IntPtr(target.RootHandle), out Rectangle bounds) &&
                target.WindowOffsetX >= 0 && target.WindowOffsetY >= 0 && target.WindowOffsetX < bounds.Width && target.WindowOffsetY < bounds.Height)
                ShowPinnedTargetMarker(new Point(bounds.Left + target.WindowOffsetX.Value, bounds.Top + target.WindowOffsetY.Value));
        }

        private IntPtr[] GetPinnedTargetSelectionIgnoredHandles()
        {
            List<IntPtr> handles = new List<IntPtr>();
            AddIgnoredHandle(handles, _mainForm);
            AddIgnoredHandle(handles, _controlForm);
            AddIgnoredHandle(handles, _pinnedTargetMarkerForm);
            if (_controlForm != null && !_controlForm.IsDisposed)
                foreach (Form detached in _controlForm.GetMenuForms()) AddIgnoredHandle(handles, detached);
            foreach (MainPanelOverlayForm overlayForm in GetOverlayForms())
            {
                AddIgnoredHandle(handles, overlayForm);
            }

            return handles.ToArray();
        }

        private static void AddIgnoredHandle(List<IntPtr> handles, Form form)
        {
            if (handles == null || form == null || form.IsDisposed || !form.IsHandleCreated)
            {
                return;
            }

            handles.Add(form.Handle);
        }

        private string GetPinnedTargetDisplayName()
        {
            string title = _settings == null ? string.Empty : (_settings.PinnedTargetWindowTitle ?? string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(title))
            {
                return title;
            }

            string processName = _settings == null ? string.Empty : (_settings.PinnedTargetProcessName ?? string.Empty).Trim();
            return string.IsNullOrWhiteSpace(processName) ? "target window" : processName;
        }

        public void ManualPromptSelectionChanged(int promptIndex, string promptId)
        {
            if (_settings == null || !_settings.TrySelectManualPrompt(promptIndex, promptId))
            {
                return;
            }

            PersistState();
            UpdateUiState();
        }

        public void RefreshPromptItems()
        {
            if (_controlForm == null || _controlForm.IsDisposed)
            {
                return;
            }

            List<MainPanelPromptSelectionItem> items = BuildPromptSelectionItems();
            List<string> selectedPromptIds = _settings == null ? new List<string>() : _settings.GetManualPromptSelection();
            if (_controlForm.IsHandleCreated && _controlForm.InvokeRequired)
            {
                _controlForm.BeginInvoke(new Action(() => ApplyPromptItemsAndSyncSelection(items, selectedPromptIds)));
                return;
            }
            else
            {
                ApplyPromptItemsAndSyncSelection(items, selectedPromptIds);
            }
        }

        private void ApplyPromptItemsAndSyncSelection(List<MainPanelPromptSelectionItem> items, List<string> selectedPromptIds)
        {
            if (_controlForm == null || _controlForm.IsDisposed)
            {
                return;
            }

            _controlForm.SetPromptItems(items, selectedPromptIds);
            SyncEffectiveManualPromptSelection();
            UpdateUiState();
        }

        private void SyncEffectiveManualPromptSelection()
        {
            if (_settings == null || _controlForm == null || _controlForm.IsDisposed)
            {
                return;
            }

            if (_settings.SynchronizeManualPromptSelection(_controlForm.GetSelectedPromptIds()))
            {
                PersistState();
            }
        }

        public void ReloadSttSettings()
        {
            if (_isDisposed)
            {
                return;
            }

            LoadState();
            ApplyOverlaySettingsToForms(true);
            ApplyPanelModes();
            RefreshPromptItems();
            UpdateUiState();
        }

        public void UpdateMenuLayout(List<MainPanelMenuButton> order, List<MainPanelDetachedButton> detachedButtons)
        {
            if (IsLayoutLocked) return;
            var candidate = _settings.Copy();
            candidate.MenuButtonOrder = MainPanelSettings.NormalizeMenuButtonOrder(order);
            CaptureCurrentPanelBounds(candidate);
            candidate.DetachedButtons = MainPanelSettings.NormalizeDetachedButtons(detachedButtons);
            _settingsService.SaveOrThrow(candidate);
            _settings = candidate;
            UpdateUiState();
            InvalidateWindowLayerPolicy();
            ApplyWindowLayerPolicy();
        }

        public void ToggleLayoutLock()
        {
            if (_settings == null || _isDisposed) return;
            var candidate = _settings.Copy();
            candidate.LayoutLocked = !IsLayoutLocked;
            if (candidate.LayoutLocked && _controlForm != null && !_controlForm.IsDisposed)
                candidate.MenuButtonOrder = _controlForm.GetMenuButtonOrderByPosition();
            CaptureCurrentPanelBounds(candidate);
            _settingsService.SaveOrThrow(candidate);
            _settings = candidate;
            ApplyPanelModes();
            UpdateUiState();
        }

        public void SetLeftClickThrough(MainPanelMenuButton button, bool enabled)
        {
            if (_settings == null || _isDisposed) return;
            var options = _settings.GetButtonAppearance(button);
            if (options.LeftClickThrough == enabled) return;
            options.LeftClickThrough = enabled;
            SetMenuButtonAppearance(options);
        }

        public void SetMenuButtonAppearance(MainPanelButtonAppearance appearance)
        {
            if (_settings == null || _isDisposed) return;
            var candidate = _settings.Copy();
            candidate.SetButtonAppearance(appearance);
            _settingsService.SaveOrThrow(candidate);
            _settings = candidate;
            UpdateUiState();
            if (_controlForm != null && !_controlForm.IsDisposed)
            {
                InvalidateWindowLayerPolicy();
                ApplyWindowLayerPolicy();
            }
            _mainForm?.RefreshMainPanelButtonSettings(_settings);
        }

        public void SetMenuButtonVisible(MainPanelMenuButton button, bool visible, MainPanelDetachedButton placement = null)
        {
            var candidate = _settings.Copy();
            CaptureCurrentPanelBounds(candidate);
            candidate.SetMenuButtonVisible(button, visible);
            if (visible && placement != null)
                candidate.DetachedButtons = MainPanelSettings.NormalizeDetachedButtons(candidate.DetachedButtons)
                    .Where(item => item.Button != button).Concat(new[] { placement }).ToList();
            _settingsService.SaveOrThrow(candidate);
            _settings = candidate;
            RefreshPromptItems();
            UpdateUiState();
            _mainForm.RefreshMainPanelButtonSettings(_settings);
        }

        #endregion

        #region IMainPanelActionHost

        private async Task ToggleRecordingCoreAsync()
        {
            if (CurrentSttState == MainPanelState.Idle)
            {
                await StartRecordingAsync().ConfigureAwait(false);
                return;
            }

            if (CurrentSttState == MainPanelState.Recording)
            {
                await StopRecordingAsync().ConfigureAwait(false);
            }
        }

        private async Task<string> CaptureSpeechAsync(bool allowDuringUserAction, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TaskCompletionSource<string> completionSource =
                new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            bool started = await StartRecordingAsync(
                MainPanelSttOperationMode.SpeechParameter,
                completionSource,
                allowDuringUserAction).ConfigureAwait(false);
            if (!started)
            {
                return string.Empty;
            }

            using (cancellationToken.Register(CancelSpeechParameterCapture))
            {
                string transcript = await completionSource.Task.ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                return SttTextBoxLineEndingNormalizer.Normalize(transcript);
            }
        }

        async Task<ActionExecutionContext> IMainPanelActionHost.CapturePromptExecutionContextAsync(bool captureSelection, CancellationToken cancellationToken)
        {
            return await CaptureAssistActionExecutionContextAsync(
                _externalTargetTracker.Snapshot(),
                cancellationToken, captureSelection).ConfigureAwait(false);
        }
        Task<IDictionary<string, string>> IMainPanelActionHost.CaptureOverlayTextsAsync(IEnumerable<CaptureOverlayColor> colors)
        {
            return CaptureOverlayTextsAsync(colors);
        }

        Task IMainPanelActionHost.RestoreExternalContextAsync()
        {
            return _externalTargetTracker.RestoreAsync(_externalTargetTracker.Snapshot());
        }

        PromptItem IMainPanelActionHost.GetSelectedManualPrompt()
        {
            return GetSelectedManualPrompt();
        }

        Task<string> IMainPanelActionHost.CaptureSpeechAsync(bool allowDuringUserAction, CancellationToken cancellationToken)
        {
            return CaptureSpeechAsync(allowDuringUserAction, cancellationToken);
        }

        Task IMainPanelActionHost.ToggleRecordingAsync()
        {
            return ToggleRecordingCoreAsync();
        }

        #endregion

        #region Lifecycle and Settings

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            _mainForm.ActionService.UnregisterMainPanelHost(this);
            _pinnedTextLifetime.Cancel();
            _pinnedControlGeneration++;
            _pinnedControlReference = null;
            _pinnedTargetSelectionService.Dispose();
            _sttTransportEvents.Dispose();
            ClearPinnedTargetMarker();
            _contextMonitorTimer.Dispose();
            _captureService.Dispose();
            _webSocketClient.Dispose();
        }

        private void CreateForms()
        {
            _overlayForms.Clear();
            _overlayForm = null;
            foreach (CaptureOverlayColor color in CaptureOverlayColorCatalog.All)
            {
                MainPanelOverlayForm overlayForm = new MainPanelOverlayForm(this, color);
                _overlayForms[color] = overlayForm;
                if (color == CaptureOverlayColor.Red)
                {
                    _overlayForm = overlayForm;
                }
            }

            _controlForm = new MainPanelControlForm(this);
            _controlForm.MenuWindowsChanged += (s, e) =>
            {
                foreach (Form detached in _controlForm.GetDetachedMenuForms())
                    if (!detached.IsHandleCreated) ShowManagedForm(detached);
                InvalidateWindowLayerPolicy();
                ApplyWindowLayerPolicy();
                if (_windowLayerController.IsSuspendedForForegroundForm)
                    _windowLayerController.ReleaseManagedFormsForForegroundForm(this);
            };
            InvalidateWindowLayerPolicy();

            if (_mainForm.AppIcon != null)
            {
                foreach (MainPanelOverlayForm overlayForm in GetOverlayForms())
                {
                    overlayForm.Icon = _mainForm.AppIcon;
                }

                _controlForm.Icon = _mainForm.AppIcon;
            }

            foreach (MainPanelOverlayForm overlayForm in GetOverlayForms())
            {
                overlayForm.FormClosed += ChildForm_FormClosed;
            }

            _controlForm.FormClosed += ChildForm_FormClosed;
        }

        private void ChildForm_FormClosed(object sender, FormClosedEventArgs e)
        {
            if (!_isClosing)
            {
                RequestClose();
            }
        }

        private void LoadState()
        {
            _settings = _settingsService.Load() ?? new MainPanelSettings();
            _pinnedControlGeneration++;
            _pinnedControlReference = null;
            _pinnedControlCaptureError = null;
            _nextPinnedControlRestoreUtc = DateTime.MinValue;
            _sttSettings = _sttSettingsService.Load() ?? new SttSettings();
            if (string.IsNullOrWhiteSpace(_settings.ManualPromptId))
            {
                _settings.ManualPromptId = string.IsNullOrWhiteSpace(_settings.LastPromptId)
                    ? string.Empty
                    : _settings.LastPromptId;
            }

            if (string.IsNullOrWhiteSpace(_sttSettings.AutorunPromptId))
            {
                _sttSettings.AutorunPromptId = PromptNoneId;
            }

            _settings.NormalizeManualPromptSelection();
            _settings.ShowAutoSelect = MainPanelSettings.ResolveVisibility(_settings.ShowAutoSelect);
            _settings.ShowRgb = MainPanelSettings.ResolveVisibility(_settings.ShowRgb);
            _settings.ShowOcr = MainPanelSettings.ResolveVisibility(_settings.ShowOcr);
            _settings.ShowStt = MainPanelSettings.ResolveVisibility(_settings.ShowStt);

            _settings.PinnedTargetProcessName = (_settings.PinnedTargetProcessName ?? string.Empty).Trim();
            _settings.PinnedTargetWindowTitle = (_settings.PinnedTargetWindowTitle ?? string.Empty).Trim();
            _pinnedTargetResolver.Invalidate();

            NormalizeOverlaySettings();
            _settings.CaptureControlsWidth = Math.Max(MainPanelControlForm.MinimumPanelWidth, _settings.CaptureControlsWidth);
            // Old panel height included action rows; only the header is hosted here now.
            _settings.CaptureControlsHeight = _settings.DetachedButtons.Any(item => item.Width > 0 && item.Height > 0)
                ? Math.Max(MainPanelControlForm.MinimumHeaderHeight, _settings.CaptureControlsHeight) : MainPanelControlForm.DefaultHeaderHeight;
        }

        private void NormalizeOverlaySettings()
        {
            NormalizeOverlaySize(CaptureOverlayColor.Red);
            NormalizeOverlaySize(CaptureOverlayColor.Green);
            NormalizeOverlaySize(CaptureOverlayColor.Blue);
            _settings.CaptureOverlayOpacityPercent = Math.Max(0, Math.Min(100, _settings.CaptureOverlayOpacityPercent));
            _settings.CaptureOverlayThickness =
                MainPanelSettings.NormalizeCaptureOverlayThickness(_settings.CaptureOverlayThickness);
        }

        private void ApplyOverlaySettingsToForms(bool applySavedBounds)
        {
            if (_settings == null)
            {
                return;
            }

            foreach (CaptureOverlayColor color in CaptureOverlayColorCatalog.All)
            {
                MainPanelOverlayForm overlayForm = GetOverlayForm(color);
                if (overlayForm == null || overlayForm.IsDisposed)
                {
                    continue;
                }

                overlayForm.SetCaptureBorderThickness(_settings.CaptureOverlayThickness);
                if (applySavedBounds)
                {
                    overlayForm.SetCaptureBoundsOnScreen(GetOverlayBounds(color));
                }
            }
        }

        private void NormalizeOverlaySize(CaptureOverlayColor color)
        {
            Rectangle bounds = GetOverlayBounds(color);
            bounds.Width = Math.Max(10, bounds.Width);
            bounds.Height = Math.Max(10, bounds.Height);
            SetOverlayBounds(color, bounds);
        }

        private Rectangle GetOverlayBounds(CaptureOverlayColor color)
        {
            switch (color)
            {
                case CaptureOverlayColor.Green:
                    return new Rectangle(
                        _settings.CaptureOverlayGreenX,
                        _settings.CaptureOverlayGreenY,
                        _settings.CaptureOverlayGreenWidth,
                        _settings.CaptureOverlayGreenHeight);
                case CaptureOverlayColor.Blue:
                    return new Rectangle(
                        _settings.CaptureOverlayBlueX,
                        _settings.CaptureOverlayBlueY,
                        _settings.CaptureOverlayBlueWidth,
                        _settings.CaptureOverlayBlueHeight);
                default:
                    return new Rectangle(
                        _settings.CaptureOverlayRedX,
                        _settings.CaptureOverlayRedY,
                        _settings.CaptureOverlayRedWidth,
                        _settings.CaptureOverlayRedHeight);
            }
        }

        private void SetOverlayBounds(CaptureOverlayColor color, Rectangle bounds)
        {
            SetOverlayBounds(_settings, color, bounds);
        }

        private static void SetOverlayBounds(MainPanelSettings settings, CaptureOverlayColor color, Rectangle bounds)
        {
            switch (color)
            {
                case CaptureOverlayColor.Green:
                    settings.CaptureOverlayGreenX = bounds.X;
                    settings.CaptureOverlayGreenY = bounds.Y;
                    settings.CaptureOverlayGreenWidth = bounds.Width;
                    settings.CaptureOverlayGreenHeight = bounds.Height;
                    break;
                case CaptureOverlayColor.Blue:
                    settings.CaptureOverlayBlueX = bounds.X;
                    settings.CaptureOverlayBlueY = bounds.Y;
                    settings.CaptureOverlayBlueWidth = bounds.Width;
                    settings.CaptureOverlayBlueHeight = bounds.Height;
                    break;
                default:
                    settings.CaptureOverlayRedX = bounds.X;
                    settings.CaptureOverlayRedY = bounds.Y;
                    settings.CaptureOverlayRedWidth = bounds.Width;
                    settings.CaptureOverlayRedHeight = bounds.Height;
                    break;
            }
        }

        private void ShowPinnedTargetMarker(Point pinPointOnScreen)
        {
            if (_pinnedTargetMarkerForm == null || _pinnedTargetMarkerForm.IsDisposed)
            {
                _pinnedTargetMarkerForm = new MainPanelPinnedTargetMarkerForm();
                if (_mainForm.AppIcon != null)
                {
                    _pinnedTargetMarkerForm.Icon = _mainForm.AppIcon;
                }
            }

            _pinnedTargetMarkerForm.SetPinPointOnScreen(pinPointOnScreen);
            ShowManagedForm(_pinnedTargetMarkerForm);
            InvalidateWindowLayerPolicy();
        }

        private void ClearPinnedTargetMarker()
        {
            if (_pinnedTargetMarkerForm == null)
            {
                return;
            }

            try
            {
                if (!_pinnedTargetMarkerForm.IsDisposed)
                {
                    _pinnedTargetMarkerForm.Close();
                }
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Pinned Target Marker Close Failed", ex.ToString());
            }
            finally
            {
                _pinnedTargetMarkerForm = null;
            }
        }

        private MainPanelOverlayForm GetOverlayForm(CaptureOverlayColor color)
        {
            MainPanelOverlayForm overlayForm;
            return _overlayForms.TryGetValue(color, out overlayForm) ? overlayForm : null;
        }

        private IEnumerable<MainPanelOverlayForm> GetOverlayForms()
        {
            foreach (CaptureOverlayColor color in CaptureOverlayColorCatalog.All)
            {
                MainPanelOverlayForm overlayForm = GetOverlayForm(color);
                if (overlayForm != null)
                {
                    yield return overlayForm;
                }
            }
        }

        private bool AreManagedFormsMissing()
        {
            if (_controlForm == null || _controlForm.IsDisposed)
            {
                return true;
            }

            foreach (CaptureOverlayColor color in CaptureOverlayColorCatalog.All)
            {
                MainPanelOverlayForm overlayForm = GetOverlayForm(color);
                if (overlayForm == null || overlayForm.IsDisposed)
                {
                    return true;
                }
            }

            return false;
        }

        private bool AreAllOverlayFormsRestored()
        {
            foreach (CaptureOverlayColor color in CaptureOverlayColorCatalog.All)
            {
                MainPanelOverlayForm overlayForm = GetOverlayForm(color);
                if (overlayForm != null && !overlayForm.IsDisposed && !overlayForm.Visible)
                {
                    return false;
                }
            }

            return true;
        }

        private void ApplyInitialBounds()
        {
            Rectangle screenBounds = Screen.PrimaryScreen == null ? new Rectangle(100, 100, 1280, 800) : Screen.PrimaryScreen.WorkingArea;
            foreach (CaptureOverlayColor color in CaptureOverlayColorCatalog.All)
            {
                MainPanelOverlayForm overlayForm = GetOverlayForm(color);
                if (overlayForm != null && !overlayForm.IsDisposed)
                {
                    overlayForm.SetCaptureBorderThickness(_settings.CaptureOverlayThickness);
                    overlayForm.SetCaptureBoundsOnScreen(GetOverlayBounds(color));
                }
            }

            Rectangle redBounds = _overlayForm == null || _overlayForm.IsDisposed
                ? GetOverlayBounds(CaptureOverlayColor.Red)
                : _overlayForm.Bounds;
            Rectangle defaultControlBounds = new Rectangle(
                Math.Min(screenBounds.Right - _settings.CaptureControlsWidth, redBounds.Right + 12),
                redBounds.Top,
                _settings.CaptureControlsWidth,
                _settings.CaptureControlsHeight);

            MainPanelWindowPlacement.ApplySavedBounds(
                _controlForm,
                _settings.CaptureControlsX,
                _settings.CaptureControlsY,
                _settings.CaptureControlsWidth,
                _settings.CaptureControlsHeight,
                defaultControlBounds);
        }

        private void PersistState(bool throwOnError = false)
        {
            if (_settings == null)
            {
                return;
            }

            CaptureCurrentPanelBounds(_settings);
            _settings.LastPromptId = _settings.ManualPromptId;
            if (throwOnError) _settingsService.SaveOrThrow(_settings);
            else _settingsService.Save(_settings);
        }

        private void CaptureCurrentPanelBounds(MainPanelSettings settings)
        {
            foreach (CaptureOverlayColor color in CaptureOverlayColorCatalog.All)
            {
                MainPanelOverlayForm overlayForm = GetOverlayForm(color);
                if (overlayForm != null && !overlayForm.IsDisposed)
                {
                    SetOverlayBounds(settings, color, overlayForm.GetCaptureBoundsOnScreen());
                }
            }

            if (_controlForm != null && !_controlForm.IsDisposed)
            {
                Rectangle controlBounds = _controlForm.WindowState == FormWindowState.Normal ? _controlForm.Bounds : _controlForm.RestoreBounds;
                settings.CaptureControlsX = controlBounds.X;
                settings.CaptureControlsY = controlBounds.Y;
                settings.CaptureControlsWidth = controlBounds.Width;
                settings.CaptureControlsHeight = controlBounds.Height;
                settings.DetachedButtons = _controlForm.GetMenuButtonGeometry();
            }
        }

        #endregion

        #region UI State and Prompt Selection

        private void ApplyPanelModes()
        {
            if (!IsPinned)
            {
                ClearPinnedTargetMarker();
            }

            foreach (CaptureOverlayColor color in CaptureOverlayColorCatalog.All)
            {
                MainPanelOverlayForm overlayForm = GetOverlayForm(color);
                if (overlayForm != null && !overlayForm.IsDisposed)
                {
                    overlayForm.SetCaptureBorderThickness(_settings == null
                        ? MainPanelSettings.DefaultCaptureOverlayThickness
                        : _settings.CaptureOverlayThickness);
                    overlayForm.SetOverlayOpacityPercent(_settings == null ? 100 : _settings.CaptureOverlayOpacityPercent);
                    overlayForm.ApplyLayoutLock(IsLayoutLocked);
                    if (_settings != null && !_settings.IsCaptureOverlayEnabled(color)) overlayForm.Hide();
                    else if (_controlForm != null && _controlForm.Visible && !overlayForm.Visible)
                        ShowManagedForm(overlayForm);
                }
            }

            ApplyWindowLayerPolicy();
        }

        private void UpdateUiState()
        {
            if (_controlForm == null || _controlForm.IsDisposed)
            {
                return;
            }

            bool canRunMainPanelAction = CanRunMainPanelAction && !_isSelectingPinnedTarget;
            int manualPromptRowCount = MainPanelSettings.NormalizeManualPromptCount(_settings == null ? null : _settings.ManualPromptCount);
            bool hasAutoPrompt = _promptRunner.GetAvailablePrompts().Any(prompt => prompt.IsAutoTarget);
            bool hasManualPrompt = manualPromptRowCount > 0 && _promptRunner.GetAvailablePrompts().Any();

            ServerSettings shortcuts = _mainForm?.CurrentServerSettings;
            MainPanelViewState state = new MainPanelViewState
            {
                AutoShortcut = FollowingActionExecutionPlan.FormatShortcut(shortcuts?.AutoRunHotkey ?? Keys.None, shortcuts?.AutoRunModifiers ?? 0),
                RedShortcut = FollowingActionExecutionPlan.FormatShortcut(shortcuts?.OcrRedHotkey ?? Keys.None, shortcuts?.OcrRedModifiers ?? 0),
                GreenShortcut = FollowingActionExecutionPlan.FormatShortcut(shortcuts?.OcrGreenHotkey ?? Keys.None, shortcuts?.OcrGreenModifiers ?? 0),
                BlueShortcut = FollowingActionExecutionPlan.FormatShortcut(shortcuts?.OcrBlueHotkey ?? Keys.None, shortcuts?.OcrBlueModifiers ?? 0),
                OcrShortcut = FollowingActionExecutionPlan.FormatShortcut(shortcuts?.OcrRoiHotkey ?? Keys.None, shortcuts?.OcrRoiModifiers ?? 0),
                SttShortcut = FollowingActionExecutionPlan.FormatShortcut(shortcuts?.SttHotkey ?? Keys.None, shortcuts?.SttModifiers ?? 0),
                StatusText = _statusText,
                RecordButtonText = GetRecordButtonText(),
                IsPinned = IsPinned,
                IsLayoutLocked = IsLayoutLocked,
                CaptureEnabled = canRunMainPanelAction,
                OcrEnabled = canRunMainPanelAction,
                AutoEnabled = canRunMainPanelAction && hasAutoPrompt,
                ManualEnabled = canRunMainPanelAction && hasManualPrompt,
                PromptSelectionEnabled = canRunMainPanelAction,
                SettingsEnabled = true,
                RecordEnabled = canRunMainPanelAction || CurrentSttState == MainPanelState.Recording,
                PinnedToggleEnabled = !_isSelectingPinnedTarget,
                MoveEnabled = !IsLayoutLocked,
                CloseEnabled = true,
                StatusCopiesSessionLog = _statusCopiesSessionLog,
                ShowAutoSelect = MainPanelSettings.ResolveVisibility(_settings == null ? null : _settings.ShowAutoSelect),
                ManualPromptRowCount = manualPromptRowCount,
                ShowRgb = MainPanelSettings.ResolveVisibility(_settings == null ? null : _settings.ShowRgb),
                ShowRed = _settings == null || _settings.IsColorButtonVisible(CaptureOverlayColor.Red),
                ShowGreen = _settings == null || _settings.IsColorButtonVisible(CaptureOverlayColor.Green),
                ShowBlue = _settings == null || _settings.IsColorButtonVisible(CaptureOverlayColor.Blue),
                ShowOcr = MainPanelSettings.ResolveVisibility(_settings == null ? null : _settings.ShowOcr),
                ShowStt = MainPanelSettings.ResolveVisibility(_settings == null ? null : _settings.ShowStt),
                MenuButtonOrder = _settings?.MenuButtonOrder,
                DetachedButtons = _settings?.DetachedButtons,
                ButtonAppearances = _settings?.ButtonAppearances
            };

            SafeUiInvoke(() =>
            {
                _controlForm.ApplyViewState(state);
            });
        }

        private string GetRecordButtonText()
        {
            switch (CurrentSttState)
            {
                case MainPanelState.Connecting:
                    return "...";
                case MainPanelState.Recording:
                    return "Stop";
                case MainPanelState.Stopping:
                case MainPanelState.PostProcessing:
                    return "Wait";
                default:
                    return "Start STT";
            }
        }

        private List<MainPanelPromptSelectionItem> BuildPromptSelectionItems()
        {
            List<MainPanelPromptSelectionItem> items = new List<MainPanelPromptSelectionItem>();

            foreach (PromptItem prompt in _promptRunner.GetAvailablePrompts())
            {
                items.Add(new MainPanelPromptSelectionItem(prompt.Id.ToString(), prompt.Title, prompt));
            }

            return items;
        }

        private PromptItem GetSelectedManualPrompt()
        {
            string promptId = string.IsNullOrWhiteSpace(_activeManualPromptId)
                ? _settings == null ? null : _settings.ManualPromptId
                : _activeManualPromptId;
            if (string.IsNullOrWhiteSpace(promptId) || string.Equals(promptId, PromptNoneId, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return _promptRunner.GetAvailablePrompts()
                .FirstOrDefault(prompt => string.Equals(prompt.Id.ToString(), promptId, StringComparison.OrdinalIgnoreCase));
        }

        private PromptItem GetSelectedAutorunPrompt()
        {
            if (_sttSettings == null || string.IsNullOrWhiteSpace(_sttSettings.AutorunPromptId) || string.Equals(_sttSettings.AutorunPromptId, PromptNoneId, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return _promptRunner.GetAvailablePrompts()
                .FirstOrDefault(prompt => string.Equals(prompt.Id.ToString(), _sttSettings.AutorunPromptId, StringComparison.OrdinalIgnoreCase));
        }

        #endregion

        #region STT Session

        private async Task<bool> StartRecordingAsync(
            MainPanelSttOperationMode operationMode = MainPanelSttOperationMode.Assist,
            TaskCompletionSource<string> speechCaptureCompletion = null,
            bool allowDuringUserAction = false)
        {
            _externalTargetTracker.CaptureCurrentExternalContext();
            MainPanelExternalTargetContext assistTarget = _externalTargetTracker.Snapshot();
            string targetUrl = ResolveEffectiveWebSocketUrl();
            Uri uri;
            if (!Uri.TryCreate(targetUrl, UriKind.Absolute, out uri))
            {
                ShowInfo("The STT server URL is not valid.");
                return false;
            }

            PromptExecutionSession operation = TryReserveSttOperation(
                operationMode,
                speechCaptureCompletion,
                allowDuringUserAction);
            if (operation == null)
            {
                return false;
            }

            _currentSessionId = Guid.NewGuid().ToString("N");
            _sessionBuffer.Reset(_currentSessionId);
            _transcriptText = string.Empty;
            _assistSessionContext = assistTarget == null ? null : assistTarget.Clone();

            SetStatus("Connecting to STT server...");

            try
            {
                await _webSocketClient.ConnectAsync(uri, new SttStartMessage
                {
                    SessionId = _currentSessionId,
                    SampleRate = DefaultSampleRate,
                    Channels = DefaultChannels,
                    Encoding = "pcm_s16le",
                    Language = string.Empty,
                    TranscriptionOptionsText = SttTranscriptionOptions.GetEffectiveText(_sttSettings.TranscriptionOptionsText)
                }, operation.CancellationToken).ConfigureAwait(false);

                operation.ThrowIfCancellationRequested();
                _captureService.Start(DefaultSampleRate, DefaultChannels, _sttSettings.ChunkMilliseconds);
                _recordingStartedAt = DateTime.Now;
                if (!TrySetSttOperationState(operation, MainPanelState.Recording, "Recording..."))
                {
                    TryStopCapture();
                    await TryCloseWebSocketAsync("Stale Start WebSocket Close Failed").ConfigureAwait(false);
                    return false;
                }

                PersistState();
                await _externalTargetTracker.RestoreAsync(_assistSessionContext).ConfigureAwait(false);
                operation.ThrowIfCancellationRequested();
                return true;
            }
            catch (OperationCanceledException) when (operation.CancellationToken.IsCancellationRequested)
            {
                TryStopCapture();
                await TryCloseWebSocketAsync("Canceled Start WebSocket Close Failed").ConfigureAwait(false);
                CompleteSttOperation(operation, "Recording start was canceled.", false);
                return false;
            }
            catch (Exception ex)
            {
                SttLogService.Append("Start Recording Failed", ex.ToString());
                await TryCloseWebSocketAsync("Start Recording WebSocket Close Failed").ConfigureAwait(false);
                TryStopCapture();
                bool completedCurrentOperation = CompleteSttOperation(
                    operation,
                    "Unable to start recording.",
                    false);
                if (!_isClosing && completedCurrentOperation)
                {
                    _mainForm.ShowException("Speech to text", ex);
                }

                return false;
            }
        }

        private async Task StopRecordingAsync()
        {
            PromptExecutionSession operation = GetCurrentSttOperation();
            if (operation == null || !TrySetSttOperationState(operation, MainPanelState.Stopping, FinalizingTranscriptStatusText))
            {
                return;
            }

            bool speechParameterCapture = IsSpeechParameterCaptureOperation(operation);
            MainPanelExternalTargetContext stopTarget = _assistSessionContext != null && !_assistSessionContext.IsEmpty
                ? _assistSessionContext.Clone()
                : _externalTargetTracker.Snapshot();
            DateTime sessionTimestamp = _recordingStartedAt ?? DateTime.Now;
            TimeSpan recordingDuration = _recordingStartedAt.HasValue
                ? DateTime.Now - _recordingStartedAt.Value
                : TimeSpan.Zero;

            string sessionId = _currentSessionId;
            TryStopCapture();
            bool stopAcknowledged = false;
            string rawTranscript = string.Empty;
            MainPanelSttActionResult actionResult = MainPanelSttActionResult.CreateDefault();
            string completionStatus = "Recording stopped. Final transcript may be incomplete.";
            bool completionCopiesSessionLog = false;
            string transportWarning = string.Empty;

            try
            {
                try
                {
                    if (!string.IsNullOrWhiteSpace(sessionId))
                    {
                        SttStopRequestResult stopResult = await _webSocketClient.RequestStopAsync(
                            sessionId,
                            operation.CancellationToken).ConfigureAwait(false);
                        if (stopResult.HasDroppedAudio)
                        {
                            transportWarning = string.Format(
                                CultureInfo.InvariantCulture,
                                "{0} queued audio frame(s), {1} byte(s), were discarded so the stop request could be sent immediately.",
                                stopResult.DroppedAudioFrames,
                                stopResult.DroppedAudioBytes);
                            SttLogService.Append("STT Audio Backlog Discarded", transportWarning);
                        }

                        stopAcknowledged = await _webSocketClient.WaitForStoppedAsync(
                            StopWaitTimeoutMilliseconds,
                            operation.CancellationToken).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (operation.CancellationToken.IsCancellationRequested)
                {
                }
                catch (Exception ex)
                {
                    SttLogService.Append("Stop Request Failed", ex.ToString());
                }

                await TryCloseWebSocketAsync("WebSocket Close Failed").ConfigureAwait(false);
                TrySetSttOperationState(
                    operation,
                    MainPanelState.PostProcessing,
                    stopAcknowledged
                        ? FinalizedTranscriptStatusText
                        : completionStatus,
                    stopAcknowledged);
                PersistState();

                rawTranscript = SttTextBoxLineEndingNormalizer.Normalize(_transcriptText);
                operation.ThrowIfCancellationRequested();

                if (speechParameterCapture)
                {
                    actionResult = MainPanelSttActionResult.CreateSpeechParameter(rawTranscript);
                    completionStatus = actionResult.StatusText;
                    completionCopiesSessionLog = false;
                    TrySetSttOperationStatus(operation, actionResult.StatusText, false);
                }
                else if (!string.IsNullOrWhiteSpace(rawTranscript))
                {
                    actionResult = await RunStopActionAsync(
                        operation,
                        rawTranscript,
                        stopTarget).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(actionResult.StatusText))
                    {
                        TrySetSttOperationStatus(operation, actionResult.StatusText, false);
                    }

                    if (stopAcknowledged &&
                        actionResult.Succeeded &&
                        string.IsNullOrWhiteSpace(transportWarning))
                    {
                        completionStatus = FinalizedTranscriptStatusText;
                        completionCopiesSessionLog = true;
                    }
                    else if (!string.IsNullOrWhiteSpace(actionResult.StatusText))
                    {
                        completionStatus = actionResult.StatusText;
                    }
                }
                else if (stopAcknowledged)
                {
                    completionStatus = FinalizedTranscriptStatusText;
                    completionCopiesSessionLog = true;
                }
            }
            catch (OperationCanceledException) when (operation.CancellationToken.IsCancellationRequested)
            {
                rawTranscript = SttTextBoxLineEndingNormalizer.Normalize(_transcriptText);
                actionResult = MainPanelSttActionResult.CreateCanceled(operation);
                completionStatus = actionResult.StatusText;
                completionCopiesSessionLog = false;
            }
            catch (Exception ex)
            {
                SttLogService.Append("Stop Recording Failed", ex.ToString());
                rawTranscript = SttTextBoxLineEndingNormalizer.Normalize(_transcriptText);
                actionResult = new MainPanelSttActionResult
                {
                    Attempted = true,
                    Succeeded = false,
                    PromptName = "none",
                    Notes = ex.Message,
                    StatusText = "Recording stopped, but transcript postprocessing failed."
                };
                completionStatus = actionResult.StatusText;
                completionCopiesSessionLog = false;
            }
            finally
            {
                if (!string.IsNullOrWhiteSpace(transportWarning))
                {
                    actionResult.Notes = string.IsNullOrWhiteSpace(actionResult.Notes)
                        ? transportWarning
                        : actionResult.Notes + Environment.NewLine + transportWarning;
                    completionStatus = "Recording stopped, but some buffered audio was not sent.";
                    completionCopiesSessionLog = false;
                }

                try
                {
                    AppendSessionLog(
                        sessionTimestamp,
                        recordingDuration,
                        rawTranscript,
                        actionResult,
                        stopAcknowledged,
                        !operation.CancellationToken.IsCancellationRequested);
                }
                catch (Exception ex)
                {
                    SttLogService.Append("STT Session Log Append Failed", ex.ToString());
                }

                if (speechParameterCapture && !operation.CancellationToken.IsCancellationRequested)
                {
                    CompleteSpeechCapture(operation, rawTranscript);
                }

                CompleteSttOperation(
                    operation,
                    completionStatus,
                    completionCopiesSessionLog);
            }
        }

        #endregion

        #region Prompt Execution

        private async Task<MainPanelSttActionResult> RunStopActionAsync(
            PromptExecutionSession operation,
            string transcriptText,
            MainPanelExternalTargetContext assistTarget)
        {
            if (!IsCurrentSttOperation(operation) || CurrentSttState != MainPanelState.PostProcessing)
            {
                return new MainPanelSttActionResult
                {
                    Attempted = false,
                    Succeeded = false,
                    PromptName = "none",
                    Notes = "The action was ignored because the STT operation is no longer current.",
                    StatusText = "The STT operation is no longer current."
                };
            }

            operation.ThrowIfCancellationRequested();
            string currentText = transcriptText ?? string.Empty;
            if (string.IsNullOrWhiteSpace(currentText))
            {
                return new MainPanelSttActionResult
                {
                    Attempted = false,
                    Succeeded = false,
                    PromptName = "none",
                    Notes = "There was no transcript text to process.",
                    StatusText = "There was no transcript text to process."
                };
            }

            PromptItem autorunPrompt = GetSelectedAutorunPrompt();
            if (autorunPrompt != null)
            {
                ActionExecutionContext executionInput = BuildTranscriptActionExecutionContext(currentText);
                ActionExecutionContext assistTargetInput = await CaptureAssistActionExecutionContextAsync(
                    assistTarget,
                    operation.CancellationToken).ConfigureAwait(false);
                executionInput.AssistTarget = assistTargetInput.AssistTarget;
                executionInput.SelectedText = assistTargetInput.SelectedText;
                executionInput.HasSelectedText = assistTargetInput.HasSelectedText;
                return await ExecutePromptAsync(
                    autorunPrompt,
                    executionInput,
                    operation).ConfigureAwait(false);
            }

            return await PasteRawTranscriptToAssistTargetAsync(
                currentText,
                assistTarget,
                operation).ConfigureAwait(false);
        }

        private ActionExecutionContext BuildTranscriptActionExecutionContext(string transcriptText)
        {
            string normalizedTranscript = SttTextBoxLineEndingNormalizer.Normalize(transcriptText ?? string.Empty);
            return new ActionExecutionContext
            {
                TextParameter = normalizedTranscript,
                FullText = normalizedTranscript
            };
        }

        private async Task<MainPanelSttActionResult> ExecutePromptAsync(
            PromptItem selectedPrompt,
            ActionExecutionContext executionInput,
            PromptExecutionSession operation = null)
        {
            if (selectedPrompt == null)
            {
                return new MainPanelSttActionResult
                {
                    Attempted = false,
                    Succeeded = false,
                    PromptName = "none",
                    Notes = "No prompt was selected.",
                    StatusText = "No prompt was selected."
                };
            }

            ActionExecutionContext effectiveInput = executionInput ?? BuildTranscriptActionExecutionContext(string.Empty);
            await CaptureOverlayTextsForPromptAsync(selectedPrompt, effectiveInput).ConfigureAwait(false);
            string validationMessage = PromptExecutionContextHelpers.GetValidationMessage(selectedPrompt, effectiveInput, "There is no transcript text to process.");
            if (!string.IsNullOrWhiteSpace(validationMessage))
            {
                return new MainPanelSttActionResult
                {
                    Attempted = false,
                    Succeeded = false,
                    PromptName = selectedPrompt.Title,
                    Notes = validationMessage,
                    StatusText = validationMessage
                };
            }

            try
            {
                CancellationToken cancellationToken = operation == null
                    ? CancellationToken.None
                    : operation.CancellationToken;
                cancellationToken.ThrowIfCancellationRequested();
                string resultText = SttTextBoxLineEndingNormalizer.Normalize(
                    await _promptRunner.ExecuteAsync(
                        selectedPrompt,
                        effectiveInput.TextParameter,
                        string.Empty,
                        PromptExecutionContextHelpers.BuildPresetArguments(effectiveInput),
                        cancellationToken).ConfigureAwait(false));
                FollowingActionExecutionPlan followingAction = await _mainForm.ResolveFollowingActionPlanAsync(
                    selectedPrompt,
                    effectiveInput.TextParameter,
                    resultText,
                    cancellationToken).ConfigureAwait(false);
                MainPanelExternalTargetContext actionTarget = effectiveInput.AssistTarget != null && !effectiveInput.AssistTarget.IsEmpty
                    ? effectiveInput.AssistTarget.Clone()
                    : _externalTargetTracker.Snapshot();
                bool applied = await PasteTextToAssistTargetAsync(
                    resultText,
                    followingAction.ActionType,
                    effectiveInput,
                    operation).ConfigureAwait(false);
                if (applied)
                {
                    await _mainForm.PerformFollowingActionPostActionAsync(
                        followingAction,
                        selectedPrompt.Title,
                        actionTarget == null ? IntPtr.Zero : actionTarget.WindowHandle,
                        actionTarget == null ? IntPtr.Zero : actionTarget.FocusedControlHandle,
                        operation).ConfigureAwait(false);
                }

                return new MainPanelSttActionResult
                {
                    Attempted = true,
                    Succeeded = applied,
                    PromptName = selectedPrompt.Title,
                    OutputText = resultText,
                    Notes = applied
                        ? PromptActionTypeBehavior.WritesToClipboard(followingAction.ActionType)
                            ? "The prompt result was kept on the clipboard."
                            : PromptActionTypeBehavior.SuppressesTextApplication(followingAction.ActionType)
                                ? "The prompt finished without applying its result text."
                                : "The prompt result was sent to the assist target."
                        : "The prompt finished, but the assist target could not be restored.",
                    StatusText = applied
                        ? PromptActionTypeBehavior.WritesToClipboard(followingAction.ActionType)
                            ? "Prompt finished and the result was kept on the clipboard."
                            : PromptActionTypeBehavior.SuppressesTextApplication(followingAction.ActionType)
                                ? "Prompt finished without applying the result."
                                : "Prompt finished and the result was sent to the assist target."
                        : "Prompt finished, but the assist target could not be restored."
                };
            }
            catch (OperationCanceledException) when (operation != null && operation.CancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Prompt execution failed - Main panel prompt", ex.ToString());
                SttLogService.Append("Prompt Run Failed", ex.ToString());
                return new MainPanelSttActionResult
                {
                    Attempted = true,
                    Succeeded = false,
                    PromptName = selectedPrompt.Title,
                    Notes = ex.Message,
                    StatusText = "Transcript completed, but the auto-run prompt failed."
                };
            }
        }

        private async Task<MainPanelSttActionResult> PasteRawTranscriptToAssistTargetAsync(
            string transcriptText,
            MainPanelExternalTargetContext assistTarget,
            PromptExecutionSession operation)
        {
            string transcript = SttTextBoxLineEndingNormalizer.Normalize(transcriptText);
            ActionExecutionContext assistTargetInput = await CaptureAssistActionExecutionContextAsync(
                assistTarget,
                operation.CancellationToken).ConfigureAwait(false);
            bool pasted = await PasteTextToAssistTargetAsync(
                transcript,
                PromptActionType.Replace,
                assistTargetInput,
                operation).ConfigureAwait(false);

            return new MainPanelSttActionResult
            {
                Attempted = true,
                Succeeded = pasted,
                PromptName = "none",
                OutputText = transcript,
                Notes = pasted
                    ? "The raw transcript was pasted without postprocessing."
                    : "The raw transcript could not be pasted into the assist target.",
                StatusText = pasted
                    ? "Raw transcript was pasted into the assist target."
                    : "The raw transcript is ready, but the assist target could not be restored."
            };
        }

        private async Task<bool> PasteTextToAssistTargetAsync(
            string text,
            PromptActionType actionType,
            ActionExecutionContext executionInput,
            PromptExecutionSession operation = null)
        {
            CancellationToken cancellationToken = operation == null
                ? CancellationToken.None
                : operation.CancellationToken;
            cancellationToken.ThrowIfCancellationRequested();

            if (PromptActionTypeBehavior.SuppressesTextApplication(actionType))
            {
                return true;
            }

            if (PromptActionTypeBehavior.WritesToClipboard(actionType))
            {
                ClipboardController.SetText(text ?? string.Empty);
                return true;
            }

            MainPanelExternalTargetContext effectiveTarget = executionInput != null && executionInput.AssistTarget != null && !executionInput.AssistTarget.IsEmpty
                ? executionInput.AssistTarget.Clone()
                : _externalTargetTracker.Snapshot();

            if (effectiveTarget == null || effectiveTarget.IsEmpty)
            {
                LoggingService.AppendToLog(
                    "Prompt execution failed - Apply result",
                    "No assist target was available for the prompt result.");
                return false;
            }
            bool restored = await _externalTargetTracker.RestoreAsync(effectiveTarget).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (!restored)
            {
                LoggingService.AppendToLog(
                    "Prompt execution failed - Apply result",
                    $"The assist target could not be restored. WindowHandle: {effectiveTarget.WindowHandle}\nFocusedControlHandle: {effectiveTarget.FocusedControlHandle}");
                return false;
            }
            string originalText = executionInput != null && executionInput.HasSelectedText ? executionInput.SelectedText : string.Empty;
            await _mainForm.PerformAutoAppendAsync(
                originalText,
                text ?? string.Empty,
                actionType,
                false,
                effectiveTarget.WindowHandle,
                effectiveTarget.FocusedControlHandle,
                operation).ConfigureAwait(false);
            await Task.Delay(100, cancellationToken).ConfigureAwait(false);
            return true;
        }

        private async Task<ActionExecutionContext> CaptureAssistActionExecutionContextAsync(
            MainPanelExternalTargetContext assistTarget,
            CancellationToken cancellationToken = default(CancellationToken),
            bool captureSelection = true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            MainPanelExternalTargetContext effectiveTarget = assistTarget != null && !assistTarget.IsEmpty
                ? assistTarget.Clone()
                : _externalTargetTracker.Snapshot();

            ClipboardManager.ClipboardCaptureResult selectionCapture = null;
            if (captureSelection && effectiveTarget != null && !effectiveTarget.IsEmpty)
            {
                if (!await _externalTargetTracker.RestoreAsync(effectiveTarget).ConfigureAwait(false))
                {
                    throw new InvalidOperationException("The target text control could not be restored. Click the target text box and try again.");
                }
                cancellationToken.ThrowIfCancellationRequested();
                selectionCapture = await ClipboardManager.CaptureSelectedTextDetailsAsync(
                    effectiveTarget.FocusedControlHandle, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
            }

            string selectedText = selectionCapture != null && selectionCapture.HadSelection
                ? SttTextBoxLineEndingNormalizer.Normalize(selectionCapture.SelectedText)
                : string.Empty;
            cancellationToken.ThrowIfCancellationRequested();
            bool hasSelectedText = selectionCapture != null && selectionCapture.HadSelection && !string.IsNullOrEmpty(selectedText);

            return new ActionExecutionContext
            {
                TextParameter = selectedText,
                SelectedText = selectedText,
                HasSelectedText = hasSelectedText,
                TriggerWindowHandle = effectiveTarget == null ? IntPtr.Zero : effectiveTarget.WindowHandle,
                FocusedControlHandle = effectiveTarget == null ? IntPtr.Zero : effectiveTarget.FocusedControlHandle,
                AssistTarget = effectiveTarget
            };
        }

        private async Task<IDictionary<string, string>> CaptureOverlayTextsAsync(IEnumerable<CaptureOverlayColor> colors)
        {
            Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (CaptureOverlayColor color in NormalizeColorSequence(colors))
            {
                values[CaptureOverlayColorCatalog.GetParameterName(color)] =
                    await CaptureVisibleTextAsync(color).ConfigureAwait(false);
            }

            return values;
        }

        private async Task CaptureOverlayTextsForPromptAsync(PromptItem promptItem, ActionExecutionContext executionInput)
        {
            if (executionInput == null)
            {
                return;
            }

            List<CaptureOverlayColor> colors = PromptItem.GetCaptureOverlayColors(promptItem);
            if (colors.Count == 0)
            {
                return;
            }

            executionInput.OverlayTexts = await CaptureOverlayTextsAsync(colors).ConfigureAwait(false);
        }

        private async Task<string> CaptureVisibleTextAsync(CaptureOverlayColor color)
        {
            MainPanelOverlayForm overlayForm = GetOverlayForm(color);
            if (_settings == null || !_settings.IsCaptureOverlayEnabled(color)
                || overlayForm == null || overlayForm.IsDisposed || !overlayForm.Visible)
            {
                return string.Empty;
            }

            return await _ocrCaptureController.CaptureAsync(overlayForm.GetCaptureBoundsOnScreen(), overlayForm, this).ConfigureAwait(false);
        }

        private Task<string> CaptureScreenRectangleTextAsync(Rectangle captureBounds)
        {
            return _ocrCaptureController.CaptureAsync(captureBounds, null, this);
        }
        #endregion

        #region External Context

        private string ResolveEffectiveWebSocketUrl()
        {
            string configuredUrl = (_sttSettings == null ? string.Empty : _sttSettings.WebSocketUrl ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(configuredUrl))
            {
                return BuildAutoWebSocketUrl();
            }

            return configuredUrl;
        }

        private string BuildAutoWebSocketUrl()
        {
            return SttSettings.BuildAutoWebSocketUrl(_mainForm.CurrentServerSettings);
        }

        private void ContextMonitorTimer_Tick(object sender, EventArgs e)
        {
            _externalTargetTracker.CaptureCurrentExternalContext();
            ApplyWindowLayerPolicy();
            _ = TryRestorePinnedControlAsync();
        }

        #endregion

        #region Event Handlers and Session Logging

        private void CaptureService_AudioChunkCaptured(object sender, SttAudioChunkEventArgs e)
        {
            PromptExecutionSession operation = GetCurrentSttOperation();
            if (CurrentSttState != MainPanelState.Recording || operation == null)
            {
                return;
            }

            try
            {
                _webSocketClient.QueueAudio(e.Buffer, e.BytesRecorded);
            }
            catch (Exception ex)
            {
                _ = HandleBackgroundErrorAsync("Audio send failed", ex, operation);
            }
        }

        private void CaptureService_CaptureStopped(object sender, SttCaptureStoppedEventArgs e)
        {
            PromptExecutionSession operation = GetCurrentSttOperation();
            if (operation == null ||
                (CurrentSttState != MainPanelState.Recording && CurrentSttState != MainPanelState.Connecting))
            {
                SttLogService.Append(
                    "Capture Stopped",
                    e.Exception == null
                        ? "Audio capture stopped."
                        : e.Exception.ToString());
                return;
            }

            Exception exception = e.Exception ??
                new InvalidOperationException("Audio capture stopped unexpectedly.");
            _ = HandleBackgroundErrorAsync("Audio capture stopped", exception, operation);
        }

        private void WebSocketClient_PartialTextReceived(object sender, string text)
        {
            if (CurrentSttState != MainPanelState.Recording && CurrentSttState != MainPanelState.Stopping)
            {
                return;
            }

            _transcriptText = _sessionBuffer.SetLivePartial(text);
            if (CurrentSttState == MainPanelState.Stopping)
            {
                SetStatus(FinalizingTranscriptStatusText);
            }
            else
            {
                SetStatus(string.IsNullOrWhiteSpace(text)
                    ? "Recording..."
                    : string.Format(CultureInfo.InvariantCulture, "Partial: {0}", Truncate(text, 80)));
            }
        }

        private void WebSocketClient_FinalTextReceived(object sender, string text)
        {
            if (CurrentSttState != MainPanelState.Recording && CurrentSttState != MainPanelState.Stopping)
            {
                return;
            }

            _transcriptText = _sessionBuffer.AppendCommittedDelta(text);
            SetStatus(CurrentSttState == MainPanelState.Stopping ? FinalizingTranscriptStatusText : "Recording...");
        }

        private void WebSocketClient_StatusReceived(object sender, string text)
        {
            if (CurrentSttState == MainPanelState.Stopping)
            {
                SetStatus(FinalizingTranscriptStatusText);
                return;
            }

            if (CurrentSttState == MainPanelState.Recording || CurrentSttState == MainPanelState.Connecting)
            {
                SetStatus(Truncate(text, 100));
            }
        }

        private void WebSocketClient_ErrorReceived(object sender, string text)
        {
            if (CurrentSttState == MainPanelState.Stopping || CurrentSttState == MainPanelState.PostProcessing)
            {
                SttLogService.Append("STT server error", text ?? string.Empty);
                return;
            }

            _ = HandleBackgroundErrorAsync(
                "STT server error",
                new InvalidOperationException(text),
                GetCurrentSttOperation());
        }

        private void WebSocketClient_Terminated(object sender, SttTransportTerminatedEventArgs e)
        {
            string detail = string.Format(
                CultureInfo.InvariantCulture,
                "Session: {0}{1}Reason: {2}{1}Intentional: {3}{1}Message: {4}",
                e.SessionId,
                Environment.NewLine,
                e.Reason,
                e.IsIntentional,
                e.Message);
            if (e.Exception != null)
            {
                detail += Environment.NewLine + e.Exception;
            }

            SttLogService.Append("STT Transport Terminated", detail);

            if (_isClosing || e.IsIntentional)
            {
                return;
            }

            PromptExecutionSession operation = GetCurrentSttOperation();
            if (operation == null ||
                (!string.IsNullOrWhiteSpace(e.SessionId) &&
                 !string.Equals(e.SessionId, _currentSessionId, StringComparison.Ordinal)))
            {
                return;
            }

            if (CurrentSttState == MainPanelState.Recording || CurrentSttState == MainPanelState.Connecting)
            {
                Exception exception = e.Exception ?? new InvalidOperationException(e.Message);
                _ = HandleBackgroundErrorAsync("STT transport ended", exception, operation);
            }
        }

        private async Task HandleBackgroundErrorAsync(
            string title,
            Exception ex,
            PromptExecutionSession operation)
        {
            if (!TryBeginSttFailure(operation))
            {
                return;
            }

            SttLogService.Append(title, ex.ToString());
            TryStopCapture();
            await TryCloseWebSocketAsync(title + " WebSocket Close Failed").ConfigureAwait(false);

            CompleteSttOperation(
                operation,
                string.Format(CultureInfo.InvariantCulture, "{0}: {1}", title, Truncate(ex.Message, 80)),
                false);
        }

        private void AppendSessionLog(
            DateTime timestamp,
            TimeSpan recordingDuration,
            string rawTranscript,
            MainPanelSttActionResult actionResult,
            bool stopAcknowledged,
            bool includeStopAcknowledgementWarning)
        {
            MainPanelSttActionResult effectiveResult = actionResult ?? new MainPanelSttActionResult();
            string noteText = stopAcknowledged || !includeStopAcknowledgementWarning
                ? effectiveResult.Notes
                : string.IsNullOrWhiteSpace(effectiveResult.Notes)
                    ? "The server stop acknowledgement was not received before timeout."
                    : effectiveResult.Notes + Environment.NewLine + "The server stop acknowledgement was not received before timeout.";

            SttLogService.AppendSession(new SttSessionLogEntry
            {
                Timestamp = timestamp,
                RecordingDuration = recordingDuration,
                ModeLabel = IsPinned ? "Assist capture - pinned" : "Assist capture - float",
                TranscriptText = rawTranscript ?? string.Empty,
                AutorunPromptName = string.IsNullOrWhiteSpace(effectiveResult.PromptName) ? "none" : effectiveResult.PromptName,
                PostProcessingResult = effectiveResult.OutputText ?? string.Empty,
                Notes = noteText ?? string.Empty
            });
        }

        #endregion

        #region State and UI Dispatch

        private PromptExecutionSession TryReserveSttOperation(
            MainPanelSttOperationMode operationMode = MainPanelSttOperationMode.Assist,
            TaskCompletionSource<string> speechCaptureCompletion = null,
            bool allowDuringUserAction = false)
        {
            lock (_userActionLock)
            {
                return _sttOperationController.TryReserve(
                    _isClosing, _isDisposed, _isUserActionRunning, allowDuringUserAction, operationMode, speechCaptureCompletion);
            }
        }
        private PromptExecutionSession GetCurrentSttOperation()
        {
            return _sttOperationController.GetCurrent();
        }
        private bool IsCurrentSttOperation(PromptExecutionSession operation)
        {
            return _sttOperationController.IsCurrent(operation);
        }
        private bool IsSpeechParameterCaptureOperation(PromptExecutionSession operation)
        {
            return _sttOperationController.IsSpeechParameterCapture(operation);
        }
        private void CompleteSpeechCapture(PromptExecutionSession operation, string transcript)
        {
            _sttOperationController.GetSpeechCompletion(operation)?.TrySetResult(SttTextBoxLineEndingNormalizer.Normalize(transcript));
        }
        private void CancelSpeechParameterCapture()
        {
            Task ignored = CancelSpeechParameterCaptureAsync();
        }

        private async Task CancelSpeechParameterCaptureAsync()
        {
            PromptExecutionSession operation = GetCurrentSttOperation();
            if (!IsSpeechParameterCaptureOperation(operation))
            {
                return;
            }

            operation.Cancel(PromptExecutionCancellationReason.Superseded);
            CompleteSpeechCapture(operation, string.Empty);
            TryStopCapture();
            await TryCloseWebSocketAsync("Canceled Speech Capture WebSocket Close Failed").ConfigureAwait(false);
            CompleteSttOperation(operation, "Speech capture was canceled.", false);
        }

        private bool TrySetSttOperationState(
            PromptExecutionSession operation,
            MainPanelState nextState,
            string statusText,
            bool statusCopiesSessionLog = false)
        {
            if (!_sttOperationController.TrySetState(operation, nextState))
            {
                return false;
            }

            TrySetSttOperationStatus(operation, statusText, statusCopiesSessionLog);
            return true;
        }

        private bool TryBeginSttFailure(PromptExecutionSession operation)
        {
            return _sttOperationController.TryBeginFailure(operation);
        }
        private bool TrySetSttOperationStatus(
            PromptExecutionSession operation,
            string statusText,
            bool statusCopiesSessionLog)
        {
            if (!IsCurrentSttOperation(operation) || _isClosing || _isDisposed)
            {
                return false;
            }

            SetStatus(statusText, statusCopiesSessionLog);
            return true;
        }

        private bool CompleteSttOperation(
            PromptExecutionSession operation,
            string statusText,
            bool statusCopiesSessionLog)
        {
            TaskCompletionSource<string> speechCaptureCompletion;
            bool completedCurrentOperation;
            lock (_userActionLock)
            {
                completedCurrentOperation = _sttOperationController.Complete(operation, out speechCaptureCompletion);
                if (completedCurrentOperation)
                {
                    _currentSessionId = null;
                    _recordingStartedAt = null;
                    _assistSessionContext = null;
                }
            }

            operation?.Complete();
            if (!completedCurrentOperation)
            {
                SttLogService.Append("Stale STT Operation Completion Ignored", string.Format(CultureInfo.InvariantCulture, "Operation: {0}", operation == null ? string.Empty : operation.Id.ToString()));
                return false;
            }

            if (!_isClosing && !_isDisposed) SetStatus(statusText, statusCopiesSessionLog);
            speechCaptureCompletion?.TrySetResult(string.Empty);
            return true;
        }
        private void TryStopCapture()
        {
            try
            {
                _captureService.Stop();
            }
            catch (Exception ex)
            {
                SttLogService.Append("Audio Capture Stop Failed", ex.ToString());
            }
        }

        private async Task TryCloseWebSocketAsync(string failureTitle)
        {
            try
            {
                await _webSocketClient.CloseAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                SttLogService.Append(failureTitle, ex.ToString());
            }
        }

        private void SetStatus(string statusText, bool statusCopiesSessionLog = false)
        {
            _statusText = statusText ?? string.Empty;
            _statusCopiesSessionLog = statusCopiesSessionLog;
            UpdateUiState();
        }

        private void SafeUiInvoke(Action action)
        {
            if (action == null)
            {
                return;
            }

            if (_controlForm == null || _controlForm.IsDisposed || !_controlForm.IsHandleCreated)
            {
                return;
            }

            if (_controlForm.InvokeRequired)
            {
                _controlForm.BeginInvoke(action);
                return;
            }

            action();
        }

        private void ShowManagedForm(Form form)
        {
            if (form is MainPanelOverlayForm overlay &&
                (_isCapturingPinnedControl || (_settings != null && !_settings.IsCaptureOverlayEnabled(overlay.OverlayColor))))
                return;
            if (form == null || form.IsDisposed)
            {
                return;
            }

            bool hasMainForm = _mainForm != null && !_mainForm.IsDisposed && _mainForm.IsHandleCreated;
            bool shownNow = false;

            if (!form.Visible)
            {
                if (hasMainForm && form.Owner == null)
                {
                    form.Show(_mainForm);
                }
                else
                {
                    form.Show();
                }

                shownNow = true;
            }

            if (form.Visible && form.WindowState == FormWindowState.Minimized)
            {
                form.WindowState = FormWindowState.Normal;
            }

            if (shownNow && hasMainForm && form.IsHandleCreated)
            {
                WindowManager.TryMoveWindowToMatchDesktop(form.Handle, _mainForm.Handle);
            }
        }

        #endregion

        #region Window Layer and Pinned Target

        private void ApplyWindowLayerPolicy()
        {
            if (_isCapturingPinnedControl) return;
            _windowLayerController.Apply(_settings, IsPinned, _externalTargetTracker.Snapshot(), this);
        }

        private void InvalidateWindowLayerPolicy()
        {
            _windowLayerController.Invalidate();
        }

        private bool IsContextMonitorSuspendedForForegroundForm
        {
            get { return _windowLayerController.IsSuspendedForForegroundForm; }
        }

        private void StartContextMonitorIfAllowed()
        {
            if (IsContextMonitorSuspendedForForegroundForm || _isClosing || _isDisposed)
            {
                return;
            }

            _contextMonitorTimer.Start();
        }

        private void SuspendContextMonitorForForegroundForm(Action suspend)
        {
            if (_isDisposed || suspend == null)
            {
                return;
            }

            suspend();
            _contextMonitorTimer.Stop();
            _windowLayerController.ReleaseManagedFormsForForegroundForm(this);
        }

        private void ResumeContextMonitorAfterForegroundForm(Func<bool> resume)
        {
            if (_isDisposed || resume == null || !resume())
            {
                return;
            }

            InvalidateWindowLayerPolicy();
            ApplyWindowLayerPolicy();
            StartContextMonitorIfAllowed();
        }

        private bool UpdatePinnedTarget(IntPtr targetHandle)
        {
            if (WindowManager.TryGetWindowIdentity(targetHandle, out string processName, out string windowTitle))
            {
                _settings.PinnedTargetProcessName = processName;
                _settings.PinnedTargetWindowTitle = windowTitle;
                _pinnedTargetResolver.Cache(targetHandle);
                return true;
            }

            _settings.PinnedTargetProcessName = string.Empty;
            _settings.PinnedTargetWindowTitle = string.Empty;
            _pinnedTargetResolver.Invalidate();
            return false;
        }

        IEnumerable<Form> IMainPanelWindowLayerHost.GetManagedFormsForWindowLayer()
        {
            foreach (MainPanelOverlayForm overlayForm in GetOverlayForms())
            {
                if (_settings == null || _settings.IsCaptureOverlayEnabled(overlayForm.OverlayColor))
                    yield return overlayForm;
            }

            yield return _controlForm;
            if (_controlForm != null && !_controlForm.IsDisposed)
                foreach (Form detached in _controlForm.GetMenuForms()) yield return detached;
            yield return _pinnedTargetMarkerForm;
        }

        void IMainPanelWindowLayerHost.ShowManagedFormForWindowLayer(Form form)
        {
            ShowManagedForm(form);
        }
        IEnumerable<MainPanelOverlayForm> IMainPanelOcrCaptureHost.GetOverlayFormsForOcrCapture()
        {
            return GetOverlayForms();
        }

        bool IMainPanelOcrCaptureHost.ShouldHideControlFormForOcrCapture(Rectangle captureBounds)
        {
            return ShouldHideControlFormForCapture(captureBounds);
        }

        void IMainPanelOcrCaptureHost.SetControlFormVisibleForOcrCapture(bool visible)
        {
            SetControlFormVisibleForCapture(visible);
        }

        void IMainPanelOcrCaptureHost.RestoreOverlayFormAfterOcrCapture(MainPanelOverlayForm overlayForm)
        {
            ShowManagedForm(overlayForm);
        }

        void IMainPanelOcrCaptureHost.ReapplyWindowLayerAfterOcrCapture()
        {
            InvalidateWindowLayerPolicy();
            ApplyWindowLayerPolicy();
        }
        private bool ShouldHideControlFormForCapture(Rectangle captureBounds)
        {
            if (_controlForm == null || _controlForm.IsDisposed || !_controlForm.IsHandleCreated)
            {
                return false;
            }

            if (_controlForm.InvokeRequired)
            {
                return (bool)_controlForm.Invoke(new Func<Rectangle, bool>(ShouldHideControlFormForCapture), captureBounds);
            }

            return (_controlForm.Visible && _controlForm.Bounds.IntersectsWith(captureBounds))
                || _controlForm.GetMenuForms().Any(form => form.Visible && form.Bounds.IntersectsWith(captureBounds));
        }

        private void SetControlFormVisibleForCapture(bool visible)
        {
            if (_controlForm == null || _controlForm.IsDisposed || !_controlForm.IsHandleCreated)
            {
                return;
            }

            if (_controlForm.InvokeRequired)
            {
                _controlForm.Invoke(new Action<bool>(SetControlFormVisibleForCapture), visible);
                return;
            }

            if (visible)
            {
                if (_controlWasVisibleForCapture) ShowManagedForm(_controlForm);
                foreach (Form detached in _captureHiddenMenuForms)
                    if (!detached.IsDisposed) ShowManagedForm(detached);
                _captureHiddenMenuForms.Clear();
                InvalidateWindowLayerPolicy();
                ApplyWindowLayerPolicy();
                UpdateUiState();
                return;
            }

            _controlWasVisibleForCapture = _controlForm.Visible;
            _captureHiddenMenuForms.Clear();
            foreach (Form detached in _controlForm.GetMenuForms().Where(form => form.Visible).ToArray())
            {
                _captureHiddenMenuForms.Add(detached);
                detached.Hide();
            }
            _controlForm.Hide();
        }

        #endregion

        #region Utilities

        private async Task InvokeOnUiThreadAsync(Func<Task> action, CancellationToken cancellationToken = default(CancellationToken))
        {
            if (action == null)
            {
                return;
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (_controlForm == null || _controlForm.IsDisposed || !_controlForm.IsHandleCreated)
                throw new ObjectDisposedException(nameof(MainPanelCoordinator));
            TaskCompletionSource<bool> completionSource = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (cancellationToken.Register(() => completionSource.TrySetCanceled()))
            {
                SafeUiInvoke(async () =>
                {
                    try
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        await action().ConfigureAwait(true);
                        completionSource.TrySetResult(true);
                    }
                    catch (Exception ex)
                    {
                        completionSource.TrySetException(ex);
                    }
                });

                await completionSource.Task.ConfigureAwait(false);
            }
        }

        private void ShowInfo(string message)
        {
            if (_controlForm != null && !_controlForm.IsDisposed && _controlForm.IsHandleCreated && _controlForm.InvokeRequired)
            {
                _controlForm.Invoke(new Action(() => ShowInfo(message)));
                return;
            }

            DiagnosticMessageBox.Show(message, "LM Replacer", MessageBoxButtons.OK, MessageBoxIcon.Information, _controlForm);
        }

        private static string Truncate(string text, int maxLength)
        {
            string value = text ?? string.Empty;
            if (value.Length <= maxLength)
            {
                return value;
            }

            return value.Substring(0, Math.Max(0, maxLength - 3)) + "...";
        }

        private static List<CaptureOverlayColor> NormalizeColorSequence(IEnumerable<CaptureOverlayColor> colors)
        {
            HashSet<CaptureOverlayColor> requested = new HashSet<CaptureOverlayColor>(colors ?? Enumerable.Empty<CaptureOverlayColor>());
            List<CaptureOverlayColor> ordered = new List<CaptureOverlayColor>();
            foreach (CaptureOverlayColor color in CaptureOverlayColorCatalog.All)
            {
                if (requested.Contains(color))
                {
                    ordered.Add(color);
                }
            }

            return ordered;
        }

        private void ThrowIfDisposed()
        {
            if (_isDisposed)
            {
                throw new ObjectDisposedException(GetType().FullName);
            }
        }

        #endregion

        #region Nested Types

        #endregion
    }
}
