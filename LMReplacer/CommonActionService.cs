using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace LMReplacer
{
    internal enum CommonActionSource
    {
        Foreground,
        MainPanel
    }

    internal interface IMainPanelActionHost
    {
        Task<ActionExecutionContext> CapturePromptExecutionContextAsync(bool captureSelection, CancellationToken cancellationToken);
        Task<IDictionary<string, string>> CaptureOverlayTextsAsync(IEnumerable<CaptureOverlayColor> colors);
        Task RestoreExternalContextAsync();
        PromptItem GetSelectedManualPrompt();
        Task<string> CaptureSpeechAsync(bool allowDuringUserAction, CancellationToken cancellationToken);
        Task ToggleRecordingAsync();
    }

    internal sealed class ActionExecutionContext
    {
        public string TextParameter { get; set; } = string.Empty;
        public string SelectedText { get; set; } = string.Empty;
        public string FullText { get; set; } = string.Empty;
        public string SpeechText { get; set; } = string.Empty;
        public IDictionary<string, string> OverlayTexts { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public bool HasSelectedText { get; set; }
        public IntPtr TriggerWindowHandle { get; set; }
        public IntPtr FocusedControlHandle { get; set; }
        public MainPanelExternalTargetContext AssistTarget { get; set; }
    }

    internal sealed class AutoPromptResolution
    {
        public PromptItem Prompt { get; set; }
        public bool IsAutoMode { get; set; }
    }

    internal sealed class CommonActionService
    {
        private readonly Form1 _mainForm;
        private IMainPanelActionHost _mainPanelHost;

        public CommonActionService(Form1 mainForm)
        {
            _mainForm = mainForm ?? throw new ArgumentNullException(nameof(mainForm));
        }

        public void RegisterMainPanelHost(IMainPanelActionHost host)
        {
            _mainPanelHost = host;
        }

        public void UnregisterMainPanelHost(IMainPanelActionHost host)
        {
            if (ReferenceEquals(_mainPanelHost, host))
            {
                _mainPanelHost = null;
            }
        }

        public async Task RunAutoPromptAsync(CommonActionSource source, bool requireExplicitSelection, Action<string> setStatus = null, Action<string> showInfo = null, bool autoSubmitWhenReady = false)
        {
            PromptExecutionSession session = _mainForm.BeginPromptExecutionSession();
            bool sessionHandedOff = false;
            try
            {
                AutoPromptSelectionDefinition definition = _mainForm.GetAutoPromptSelectionDefinition();
                if (definition.Candidates.Count == 0)
                {
                    showInfo?.Invoke(definition.Diagnostics.Count > 0
                        ? "No valid auto prompt is configured. Check the prompt input conditions."
                        : "No auto prompt is configured.");
                    return;
                }

                bool captureSelection = definition.UsedInputTypes.Contains(AutoPromptInputTypeCatalog.Text) ||
                    HasKeywordRouting(definition);
                ActionExecutionContext context = await CaptureExecutionContextAsync(source, captureSelection, session.CancellationToken).ConfigureAwait(false);
                session.ThrowIfCancellationRequested();
                IDictionary<string, AutoPromptInputValue> inputValues =
                    await CaptureAutoPromptInputValuesAsync(definition, context).ConfigureAwait(false);
                session.ThrowIfCancellationRequested();

                string keywordText = captureSelection ? GetPromptDispatchText(context) : string.Empty;
                AutoPromptResolution resolution = await _mainForm.ResolveAutoPromptAsync(
                    definition,
                    inputValues,
                    keywordText,
                    session).ConfigureAwait(false);
                session.ThrowIfCancellationRequested();
                if (resolution == null || resolution.Prompt == null)
                {
                    return;
                }

                if (!EnsureMainPanelForSpeechPrompt(resolution.Prompt, showInfo))
                {
                    return;
                }

                await CaptureOverlayTextsForPromptAsync(resolution.Prompt, context).ConfigureAwait(false);
                session.ThrowIfCancellationRequested();
                await CaptureSpeechForPromptAsync(
                    resolution.Prompt,
                    context,
                    source == CommonActionSource.MainPanel,
                    session.CancellationToken,
                    setStatus,
                    showInfo).ConfigureAwait(false);
                session.ThrowIfCancellationRequested();

                string inputValidationMessage =
                    GetPromptInputValidationMessage(
                        context,
                        requireExplicitSelection,
                        resolution.Prompt);
                if (!string.IsNullOrEmpty(inputValidationMessage))
                {
                    showInfo?.Invoke(inputValidationMessage);
                    return;
                }

                setStatus?.Invoke("Running auto prompt...");
                sessionHandedOff = true;
                await _mainForm.RunResolvedPromptWithPresetArgumentsAsync(
                    resolution,
                    context.SelectedText,
                    context.TriggerWindowHandle,
                    context.FocusedControlHandle,
                    BuildPresetArguments(context),
                    autoSubmitWhenReady,
                    session).ConfigureAwait(false);
                if (!session.IsCanceled)
                {
                    setStatus?.Invoke("Auto prompt completed.");
                }
            }
            catch (OperationCanceledException ex)
            {
                if (!session.CancellationToken.IsCancellationRequested)
                {
                    _mainForm.AppendToLog("Auto prompt failed", ex.ToString());
                    _mainForm.ShowException("Auto prompt failed", ex);
                }
            }
            catch (Exception ex)
            {
                _mainForm.AppendToLog("Auto prompt failed", ex.ToString());
                _mainForm.ShowException("Auto prompt failed", ex);
            }
            finally
            {
                if (!sessionHandedOff)
                {
                    _mainForm.CompletePromptExecutionSession(session);
                }
            }
        }

        public async Task RunManualPromptAsync(CommonActionSource source, bool requireExplicitSelection, Action<string> setStatus = null, Action<string> showInfo = null, bool autoSubmitWhenReady = false)
        {
            PromptItem manualPrompt = _mainPanelHost == null ? null : _mainPanelHost.GetSelectedManualPrompt();
            if (manualPrompt == null)
            {
                showInfo?.Invoke("Select a manual prompt first.");
                return;
            }

            await RunPromptAsync(
                manualPrompt,
                source,
                requireExplicitSelection,
                autoSubmitWhenReady,
                setStatus,
                showInfo,
                "Running manual prompt...",
                "Manual prompt completed.").ConfigureAwait(false);
        }

        public async Task RunPromptAsync(
            PromptItem prompt,
            CommonActionSource source,
            bool requireExplicitSelection,
            bool autoSubmitWhenReady = false,
            Action<string> setStatus = null,
            Action<string> showInfo = null,
            string runningStatus = null,
            string completedStatus = null)
        {
            if (prompt == null)
            {
                return;
            }

            PromptExecutionSession session = _mainForm.BeginPromptExecutionSession();
            bool sessionHandedOff = false;
            try
            {
                ActionExecutionContext context = await CaptureExecutionContextAsync(source, PromptUsesTextPlaceholder(prompt), session.CancellationToken).ConfigureAwait(false);
                if (!EnsureMainPanelForSpeechPrompt(prompt, showInfo))
                {
                    return;
                }

                await CaptureOverlayTextsForPromptAsync(prompt, context).ConfigureAwait(false);
                session.ThrowIfCancellationRequested();
                await CaptureSpeechForPromptAsync(
                    prompt,
                    context,
                    source == CommonActionSource.MainPanel,
                    session.CancellationToken,
                    setStatus,
                    showInfo).ConfigureAwait(false);
                session.ThrowIfCancellationRequested();
                string inputValidationMessage =
                    GetPromptInputValidationMessage(
                        context,
                        requireExplicitSelection,
                        prompt);
                if (!string.IsNullOrEmpty(inputValidationMessage))
                {
                    showInfo?.Invoke(inputValidationMessage);
                    return;
                }

                if (!string.IsNullOrWhiteSpace(runningStatus))
                {
                    setStatus?.Invoke(runningStatus);
                }

                sessionHandedOff = true;
                await _mainForm.RunManualPromptWithPresetArgumentsAsync(
                    prompt,
                    context.SelectedText,
                    context.TriggerWindowHandle,
                    context.FocusedControlHandle,
                    BuildPresetArguments(context),
                    autoSubmitWhenReady,
                    session).ConfigureAwait(false);

                if (!session.IsCanceled && !string.IsNullOrWhiteSpace(completedStatus))
                {
                    setStatus?.Invoke(completedStatus);
                }
            }
            catch (OperationCanceledException ex)
            {
                if (!session.CancellationToken.IsCancellationRequested)
                {
                    _mainForm.AppendToLog("Prompt execution failed", ex.ToString());
                    _mainForm.ShowException("Prompt execution failed", ex);
                }
            }
            catch (Exception ex)
            {
                _mainForm.AppendToLog("Prompt execution failed", ex.ToString());
                _mainForm.ShowException("Prompt execution failed", ex);
            }
            finally
            {
                if (!sessionHandedOff)
                {
                    _mainForm.CompletePromptExecutionSession(session);
                }
            }
        }

        public async Task ToggleSttAsync(Action<string> showInfo = null)
        {
            if (_mainPanelHost == null)
            {
                showInfo?.Invoke("Open Main Panel first.");
                return;
            }

            try
            {
                await _mainPanelHost.ToggleRecordingAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _mainForm.AppendToLog("STT toggle failed", ex.ToString());
                _mainForm.ShowException("STT toggle failed", ex);
            }
        }

        private async Task<ActionExecutionContext> CaptureExecutionContextAsync(CommonActionSource source, bool captureSelection, CancellationToken cancellationToken)
        {
            if (source == CommonActionSource.MainPanel && _mainPanelHost != null)
            {
                return await _mainPanelHost.CapturePromptExecutionContextAsync(captureSelection, cancellationToken).ConfigureAwait(false);
            }

            IntPtr triggerWindowHandle = WindowManager.GetForegroundWindow();
            IntPtr focusedControlHandle = WindowManager.GetFocusedControlHandle();
            ClipboardManager.ClipboardCaptureResult capture = captureSelection
                ? await ClipboardManager.CaptureSelectedTextDetailsAsync(focusedControlHandle, cancellationToken).ConfigureAwait(false)
                : null;
            string selectedText = capture != null && capture.HadSelection
                ? SttTextBoxLineEndingNormalizer.Normalize(capture.SelectedText)
                : string.Empty;
            bool hasSelectedText = capture != null && capture.HadSelection && !string.IsNullOrWhiteSpace(selectedText);

            return new ActionExecutionContext
            {
                SelectedText = selectedText,
                HasSelectedText = hasSelectedText,
                TriggerWindowHandle = triggerWindowHandle,
                FocusedControlHandle = focusedControlHandle
            };
        }

        private static string GetPromptInputValidationMessage(
            ActionExecutionContext context,
            bool requireExplicitSelection,
            PromptItem prompt)
        {
            if (prompt == null || context == null)
            {
                return "Select text first.";
            }

            if (PromptUsesTextPlaceholder(prompt) &&
                (string.IsNullOrWhiteSpace(context.SelectedText) ||
                 (requireExplicitSelection && !context.HasSelectedText)))
            {
                return "Select text first.";
            }

            if (PromptUsesSpeechPlaceholder(prompt) && string.IsNullOrWhiteSpace(context.SpeechText))
            {
                return "There is no speech transcript to process.";
            }

            foreach (CaptureOverlayColor color in PromptItem.GetCaptureOverlayColors(prompt))
            {
                string parameterName = CaptureOverlayColorCatalog.GetParameterName(color);
                string value;
                if (context.OverlayTexts == null ||
                    !context.OverlayTexts.TryGetValue(parameterName, out value) ||
                    string.IsNullOrWhiteSpace(value))
                {
                    return "Capture " + parameterName + " overlay text first.";
                }
            }

            return string.Empty;
        }

        private static bool PromptUsesTextPlaceholder(PromptItem prompt)
        {
            return PromptItem.UsesTextParameter(prompt);
        }

        private static bool PromptUsesSpeechPlaceholder(PromptItem prompt)
        {
            return PromptItem.UsesSpeechParameter(prompt);
        }

        private bool EnsureMainPanelForSpeechPrompt(PromptItem prompt, Action<string> showInfo)
        {
            if (!PromptUsesSpeechPlaceholder(prompt))
            {
                return true;
            }

            if (_mainPanelHost != null)
            {
                return true;
            }

            if (_mainForm.EnsureMainPanelVisible() && _mainPanelHost != null)
            {
                return true;
            }

            showInfo?.Invoke("Open Main Panel first.");
            return false;
        }

        private async Task CaptureSpeechForPromptAsync(
            PromptItem prompt,
            ActionExecutionContext context,
            bool allowDuringUserAction,
            CancellationToken cancellationToken,
            Action<string> setStatus,
            Action<string> showInfo)
        {
            if (!PromptUsesSpeechPlaceholder(prompt) || context == null)
            {
                return;
            }

            if (!EnsureMainPanelForSpeechPrompt(prompt, showInfo))
            {
                return;
            }

            setStatus?.Invoke("Recording speech...");
            string transcript = await _mainPanelHost.CaptureSpeechAsync(
                allowDuringUserAction,
                cancellationToken).ConfigureAwait(false);
            context.SpeechText = SttTextBoxLineEndingNormalizer.Normalize(transcript);
        }

        private static bool HasKeywordRouting(AutoPromptSelectionDefinition definition)
        {
            return definition != null && definition.Candidates.Any(candidate =>
                candidate != null &&
                candidate.Prompt != null &&
                candidate.Prompt.Keywords != null &&
                candidate.Prompt.Keywords.Any(keyword => !string.IsNullOrWhiteSpace(keyword)));
        }

        private async Task<IDictionary<string, AutoPromptInputValue>> CaptureAutoPromptInputValuesAsync(
            AutoPromptSelectionDefinition definition,
            ActionExecutionContext context)
        {
            Dictionary<string, AutoPromptInputValue> values =
                new Dictionary<string, AutoPromptInputValue>(StringComparer.OrdinalIgnoreCase);
            foreach (string inputType in definition.UsedInputTypes)
            {
                if (string.Equals(inputType, AutoPromptInputTypeCatalog.Text, StringComparison.Ordinal))
                {
                    values[inputType] = AutoPromptInputValue.FromText(inputType, context == null ? string.Empty : context.SelectedText);
                }
                else if (string.Equals(inputType, AutoPromptInputTypeCatalog.Clipboard, StringComparison.Ordinal))
                {
                    try
                    {
                        ClipboardTextState clipboardState = ClipboardController.ReadTextState();
                        values[inputType] = AutoPromptInputValue.FromText(
                            inputType,
                            clipboardState == null ? string.Empty : clipboardState.Text);
                    }
                    catch (Exception ex)
                    {
                        _mainForm.AppendToLog("Auto prompt clipboard capture failed", ex.ToString());
                        values[inputType] = AutoPromptInputValue.Failed(inputType, ex);
                    }
                }
            }

            List<CaptureOverlayColor> colors = definition.UsedInputTypes
                .Select(inputType =>
                {
                    CaptureOverlayColor color;
                    return AutoPromptInputTypeCatalog.TryGetOverlayColor(inputType, out color)
                        ? (CaptureOverlayColor?)color
                        : null;
                })
                .Where(color => color.HasValue)
                .Select(color => color.Value)
                .ToList();
            if (colors.Count == 0)
            {
                return values;
            }

            if (context == null)
            {
                foreach (CaptureOverlayColor color in colors)
                {
                    string inputType = CaptureOverlayColorCatalog.GetParameterName(color);
                    values[inputType] = AutoPromptInputValue.Failed(
                        inputType,
                        new InvalidOperationException("Auto prompt execution context is unavailable."));
                }

                return values;
            }

            if (_mainPanelHost == null)
            {
                foreach (CaptureOverlayColor color in colors)
                {
                    string inputType = CaptureOverlayColorCatalog.GetParameterName(color);
                    values[inputType] = AutoPromptInputValue.Failed(
                        inputType,
                        new InvalidOperationException("Main Panel is not available."));
                }

                return values;
            }

            try
            {
                IDictionary<string, string> captured = await _mainPanelHost.CaptureOverlayTextsAsync(colors).ConfigureAwait(false)
                    ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (context.OverlayTexts == null)
                {
                    context.OverlayTexts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                }

                foreach (CaptureOverlayColor color in colors)
                {
                    string inputType = CaptureOverlayColorCatalog.GetParameterName(color);
                    string capturedText;
                    captured.TryGetValue(inputType, out capturedText);
                    context.OverlayTexts[inputType] = capturedText ?? string.Empty;
                    values[inputType] = AutoPromptInputValue.FromText(inputType, capturedText);
                }
            }
            catch (Exception ex)
            {
                _mainForm.AppendToLog("Auto prompt overlay capture failed", ex.ToString());
                foreach (CaptureOverlayColor color in colors)
                {
                    string inputType = CaptureOverlayColorCatalog.GetParameterName(color);
                    values[inputType] = AutoPromptInputValue.Failed(inputType, ex);
                }
            }

            return values;
        }

        private async Task CaptureOverlayTextsForPromptAsync(PromptItem prompt, ActionExecutionContext context)
        {
            List<CaptureOverlayColor> colors = PromptItem.GetCaptureOverlayColors(prompt)
                .Where(color => context == null ||
                    context.OverlayTexts == null ||
                    !context.OverlayTexts.ContainsKey(CaptureOverlayColorCatalog.GetParameterName(color)) ||
                    string.IsNullOrWhiteSpace(context.OverlayTexts[CaptureOverlayColorCatalog.GetParameterName(color)]))
                .ToList();
            if (colors.Count == 0 || context == null)
            {
                return;
            }

            if (_mainPanelHost == null)
            {
                context.OverlayTexts = context.OverlayTexts ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                return;
            }

            IDictionary<string, string> captured = await _mainPanelHost.CaptureOverlayTextsAsync(colors).ConfigureAwait(false)
                ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (context.OverlayTexts == null)
            {
                context.OverlayTexts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }

            foreach (KeyValuePair<string, string> entry in captured)
            {
                context.OverlayTexts[entry.Key] = entry.Value;
            }
        }

        private static string GetPromptDispatchText(ActionExecutionContext context)
        {
            if (context == null)
            {
                return string.Empty;
            }

            if (!string.IsNullOrWhiteSpace(context.SelectedText))
            {
                return context.SelectedText;
            }

            return context.FullText ?? string.Empty;
        }

        private static IDictionary<string, string> BuildPresetArguments(ActionExecutionContext context)
        {
            if (context == null)
            {
                return null;
            }

            IDictionary<string, string> values = PromptExecutionContextHelpers.BuildPresetArguments(context);

            if (!string.IsNullOrEmpty(context.SpeechText))
            {
                values["speech"] = context.SpeechText;
            }

            return values;
        }

    }
}
