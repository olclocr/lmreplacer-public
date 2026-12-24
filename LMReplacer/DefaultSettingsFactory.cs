using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace LMReplacer
{
    internal static class DefaultSettingsFactory
    {
        public static ServerSettings CreateServerSettings(DefaultServerSettings localDefaults, DefaultServerSettings defaults, ServerSettings preserved)
        {
            ServerSettings settings = new ServerSettings(initializeDefaults: false);
            ApplyServerDefaults(settings, localDefaults);
            ApplyServerDefaults(settings, defaults);

            if (preserved != null)
            {
                settings.SystemPrompts = preserved.SystemPrompts;
                settings.ApiKey = preserved.ApiKey;
                settings.OcrApiKey = preserved.OcrApiKey;
                settings.UserId = Program.NormalizeUserId(preserved.UserId);
            }
            else
            {
                settings.UserId = Program.NormalizeUserId(settings.UserId);
            }

            return settings;
        }

        public static SttSettings CreateSttSettings(DefaultSttSettings localDefaults, DefaultSttSettings defaults, SttSettings preserved)
        {
            SttSettings settings = new SttSettings(initializeDefaults: false);
            ApplicationDefaultSettings.ApplySttSettings(settings);
            ApplySttDefaults(settings, localDefaults);
            ApplySttDefaults(settings, defaults);

            if (preserved != null)
            {
                settings.WindowWidth = preserved.WindowWidth;
                settings.WindowHeight = preserved.WindowHeight;
                settings.WindowX = preserved.WindowX;
                settings.WindowY = preserved.WindowY;
                settings.AlwaysOnTop = preserved.AlwaysOnTop;
            }

            settings.ChunkMilliseconds = SttSettings.NormalizeChunkMilliseconds(settings.ChunkMilliseconds);
            return settings;
        }

        public static MainPanelSettings CreateMainPanelSettings(DefaultSettingsBundle localBundle, DefaultSettingsBundle bundle, MainPanelSettings preserved)
        {
            MainPanelSettings settings = new MainPanelSettings(initializeDefaults: false);
            ApplicationDefaultSettings.ApplyMainPanelSettings(settings);
            ApplyLegacyMainPanelDefaults(settings, localBundle?.SttSettings);
            ApplyMainPanelDefaults(settings, localBundle?.MainPanelSettings);
            ApplyLegacyMainPanelDefaults(settings, bundle?.SttSettings);
            ApplyMainPanelDefaults(settings, bundle?.MainPanelSettings);

            if (preserved != null)
            {
                settings.CapturePanelPinned = preserved.CapturePanelPinned;
                settings.LayoutLocked = preserved.LayoutLocked;
                settings.CaptureOverlayRedEnabled = preserved.CaptureOverlayRedEnabled;
                settings.CaptureOverlayGreenEnabled = preserved.CaptureOverlayGreenEnabled;
                settings.CaptureOverlayBlueEnabled = preserved.CaptureOverlayBlueEnabled;
                settings.CaptureOverlayRedWidth = preserved.CaptureOverlayRedWidth;
                settings.CaptureOverlayRedHeight = preserved.CaptureOverlayRedHeight;
                settings.CaptureOverlayRedX = preserved.CaptureOverlayRedX;
                settings.CaptureOverlayRedY = preserved.CaptureOverlayRedY;
                settings.CaptureOverlayGreenWidth = preserved.CaptureOverlayGreenWidth;
                settings.CaptureOverlayGreenHeight = preserved.CaptureOverlayGreenHeight;
                settings.CaptureOverlayGreenX = preserved.CaptureOverlayGreenX;
                settings.CaptureOverlayGreenY = preserved.CaptureOverlayGreenY;
                settings.CaptureOverlayBlueWidth = preserved.CaptureOverlayBlueWidth;
                settings.CaptureOverlayBlueHeight = preserved.CaptureOverlayBlueHeight;
                settings.CaptureOverlayBlueX = preserved.CaptureOverlayBlueX;
                settings.CaptureOverlayBlueY = preserved.CaptureOverlayBlueY;
                settings.CaptureOverlayOpacityPercent = preserved.CaptureOverlayOpacityPercent;
                settings.CaptureOverlayThickness =
                    MainPanelSettings.NormalizeCaptureOverlayThickness(preserved.CaptureOverlayThickness);
                settings.CaptureControlsWidth = preserved.CaptureControlsWidth;
                settings.CaptureControlsHeight = preserved.CaptureControlsHeight;
                settings.CaptureControlsX = preserved.CaptureControlsX;
                settings.CaptureControlsY = preserved.CaptureControlsY;
                settings.PinnedTargetProcessName = preserved.PinnedTargetProcessName;
                settings.PinnedTargetWindowTitle = preserved.PinnedTargetWindowTitle;
                settings.PinnedTextTarget = preserved.PinnedTextTarget;
                settings.ManualPromptIds = preserved.ManualPromptIds;
                settings.ManualPromptId = preserved.ManualPromptId;
                settings.LastPromptId = preserved.LastPromptId;
                settings.ShowAutoSelect = preserved.ShowAutoSelect;
                settings.ManualPromptCount = preserved.ManualPromptCount;
                settings.ShowRgb = preserved.ShowRgb;
                settings.ShowRed = preserved.ShowRed;
                settings.ShowGreen = preserved.ShowGreen;
                settings.ShowBlue = preserved.ShowBlue;
                settings.ShowOcr = preserved.ShowOcr;
                settings.ShowStt = preserved.ShowStt;
                settings.MenuButtonOrder = MainPanelSettings.NormalizeMenuButtonOrder(preserved.MenuButtonOrder);
                settings.DetachedButtons = MainPanelSettings.NormalizeDetachedButtons(preserved.DetachedButtons);
                settings.ButtonAppearances = MainPanelSettings.NormalizeButtonAppearances(preserved.ButtonAppearances);
            }

            settings.CaptureOverlayThickness =
                MainPanelSettings.NormalizeCaptureOverlayThickness(settings.CaptureOverlayThickness);
            settings.ManualPromptCount = MainPanelSettings.NormalizeManualPromptCount(settings.ManualPromptCount);
            settings.ManualPromptIds = MainPanelSettings.NormalizeManualPromptIds(
                settings.ManualPromptIds,
                settings.ManualPromptId,
                settings.LastPromptId,
                settings.ManualPromptCount.Value);
            return settings;
        }

        public static PopupUiState CreatePopupUiState(DefaultPopupUiState localDefaults, DefaultPopupUiState defaults)
        {
            PopupUiState state = new PopupUiState();
            ApplyPopupUiStateDefaults(state, localDefaults);
            ApplyPopupUiStateDefaults(state, defaults);
            return state;
        }

        public static List<PromptItem> CreatePrompts(List<PromptItem> prompts)
        {
            return CloneList(prompts);
        }

        public static List<ToolItem> CreateTools(List<ToolItem> sourceTools)
        {
            List<ToolItem> tools = CloneList(sourceTools);
            ToolDefinitionValidator.ApplyValidation(tools);
            return tools;
        }

        private static void ApplyPopupUiStateDefaults(PopupUiState state, DefaultPopupUiState defaults)
        {
            if (state == null || defaults == null)
            {
                return;
            }

            ApplyIfPresent(defaults.ZOrderMode, value => state.ZOrderMode = value);
            ApplyIfPresent(defaults.PopupLocationX, value => state.PopupLocationX = value);
            ApplyIfPresent(defaults.PopupLocationY, value => state.PopupLocationY = value);
        }

        private static void ApplyServerDefaults(ServerSettings settings, DefaultServerSettings defaults)
        {
            if (settings == null || defaults == null)
            {
                return;
            }

            ApplyIfPresent(defaults.BaseUrl, value => settings.BaseUrl = value);
            ApplyIfPresent(defaults.ModelName, value => settings.ModelName = value);
            ApplyIfPresent(defaults.ServiceProvider, value => settings.ServiceProvider = value);
            ApplyIfPresent(defaults.ApiKey, value => settings.ApiKey = value);
            ApplyIfPresent(defaults.BaseSystemPrompt, value => settings.BaseSystemPrompt = value);
            ApplyIfPresent(defaults.ExtractionRegex, value => settings.ExtractionRegex = value);
            ApplyIfPresent(defaults.RemovalRegex, value => settings.RemovalRegex = value);
            ApplyIfPresent(defaults.OcrApiUrl, value => settings.OcrApiUrl = value);
            ApplyIfPresent(defaults.OcrModelName, value => settings.OcrModelName = value);
            ApplyIfPresent(defaults.OcrApiKey, value => settings.OcrApiKey = value);
            ApplyIfPresent(defaults.OcrSystemPrompt, value => settings.OcrSystemPrompt = value);
            ApplyIfPresent(defaults.LogPayloads, value => settings.LogPayloads = value);
            ApplyIfPresent(defaults.OcrActionType, value => settings.OcrActionType = value);
            ApplyIfPresent(defaults.PromptHubUrl, value => settings.PromptHubUrl = value);
            ApplyIfPresent(defaults.SttHotkey, value => settings.SttHotkey = value);
            ApplyIfPresent(defaults.SttModifiers, value => settings.SttModifiers = value);
            ApplyIfPresent(defaults.AutoRunHotkey, value => settings.AutoRunHotkey = value);
            ApplyIfPresent(defaults.AutoRunModifiers, value => settings.AutoRunModifiers = value);
            ApplyIfPresent(defaults.OcrRedHotkey, value => settings.OcrRedHotkey = value);
            ApplyIfPresent(defaults.OcrRedModifiers, value => settings.OcrRedModifiers = value);
            ApplyIfPresent(defaults.OcrGreenHotkey, value => settings.OcrGreenHotkey = value);
            ApplyIfPresent(defaults.OcrGreenModifiers, value => settings.OcrGreenModifiers = value);
            ApplyIfPresent(defaults.OcrBlueHotkey, value => settings.OcrBlueHotkey = value);
            ApplyIfPresent(defaults.OcrBlueModifiers, value => settings.OcrBlueModifiers = value);
            ApplyIfPresent(defaults.OcrRoiHotkey, value => settings.OcrRoiHotkey = value);
            ApplyIfPresent(defaults.OcrRoiModifiers, value => settings.OcrRoiModifiers = value);
            ApplyIfPresent(defaults.UserId, value => settings.UserId = value);
            ApplyIfPresent(defaults.UseSystemTools, value => settings.UseSystemTools = value);
            ApplyIfPresent(defaults.Temperature, value => settings.Temperature = value);
            ApplyIfPresent(defaults.UseModelDefaultTemperature, value => settings.UseModelDefaultTemperature = value);
        }

        private static void ApplySttDefaults(SttSettings settings, DefaultSttSettings defaults)
        {
            if (settings == null || defaults == null)
            {
                return;
            }

            ApplyIfPresent(defaults.WebSocketUrl, value => settings.WebSocketUrl = value);
            ApplyIfPresent(defaults.TranscriptionOptionsText, value => settings.TranscriptionOptionsText = value);
            ApplyIfPresent(defaults.AutorunPromptId, value => settings.AutorunPromptId = value);
            ApplyIfPresent(defaults.AutorunPrompt, value => settings.AutorunPrompt = value);
            ApplyIfPresent(defaults.Mode, value => settings.Mode = value);
            ApplyIfPresent(defaults.ChunkMilliseconds, value => settings.ChunkMilliseconds = value);
            ApplyIfPresent(defaults.WindowWidth, value => settings.WindowWidth = value);
            ApplyIfPresent(defaults.WindowHeight, value => settings.WindowHeight = value);
            ApplyIfPresent(defaults.WindowX, value => settings.WindowX = value);
            ApplyIfPresent(defaults.WindowY, value => settings.WindowY = value);
            ApplyIfPresent(defaults.AlwaysOnTop, value => settings.AlwaysOnTop = value);
        }

        private static void ApplyMainPanelDefaults(MainPanelSettings settings, DefaultMainPanelSettings defaults)
        {
            if (settings == null || defaults == null)
            {
                return;
            }

            ApplyIfPresent(defaults.LastPromptId, value => settings.LastPromptId = value);
            ApplyIfPresent(defaults.ManualPromptId, value => settings.ManualPromptId = value);
            if (defaults.ManualPromptIds != null)
            {
                settings.ManualPromptIds = new List<string>(defaults.ManualPromptIds);
            }

            ApplyIfPresent(defaults.ShowAutoSelect, value => settings.ShowAutoSelect = value);
            ApplyIfPresent(defaults.ManualPromptCount, value => settings.ManualPromptCount = value);
            ApplyIfPresent(defaults.ShowRgb, value => settings.ShowRgb = value);
            ApplyIfPresent(defaults.ShowOcr, value => settings.ShowOcr = value);
            ApplyIfPresent(defaults.ShowStt, value => settings.ShowStt = value);
            ApplyIfPresent(defaults.CapturePanelPinned, value => settings.CapturePanelPinned = value);
            ApplyIfPresent(defaults.CaptureOverlayRedWidth, value => settings.CaptureOverlayRedWidth = value);
            ApplyIfPresent(defaults.CaptureOverlayRedHeight, value => settings.CaptureOverlayRedHeight = value);
            ApplyIfPresent(defaults.CaptureOverlayRedX, value => settings.CaptureOverlayRedX = value);
            ApplyIfPresent(defaults.CaptureOverlayRedY, value => settings.CaptureOverlayRedY = value);
            ApplyIfPresent(defaults.CaptureOverlayGreenWidth, value => settings.CaptureOverlayGreenWidth = value);
            ApplyIfPresent(defaults.CaptureOverlayGreenHeight, value => settings.CaptureOverlayGreenHeight = value);
            ApplyIfPresent(defaults.CaptureOverlayGreenX, value => settings.CaptureOverlayGreenX = value);
            ApplyIfPresent(defaults.CaptureOverlayGreenY, value => settings.CaptureOverlayGreenY = value);
            ApplyIfPresent(defaults.CaptureOverlayBlueWidth, value => settings.CaptureOverlayBlueWidth = value);
            ApplyIfPresent(defaults.CaptureOverlayBlueHeight, value => settings.CaptureOverlayBlueHeight = value);
            ApplyIfPresent(defaults.CaptureOverlayBlueX, value => settings.CaptureOverlayBlueX = value);
            ApplyIfPresent(defaults.CaptureOverlayBlueY, value => settings.CaptureOverlayBlueY = value);
            ApplyIfPresent(defaults.CaptureOverlayOpacityPercent, value => settings.CaptureOverlayOpacityPercent = value);
            ApplyIfPresent(defaults.CaptureOverlayThickness, value =>
                settings.CaptureOverlayThickness = MainPanelSettings.NormalizeCaptureOverlayThickness(value));
            ApplyIfPresent(defaults.CaptureControlsWidth, value => settings.CaptureControlsWidth = value);
            ApplyIfPresent(defaults.CaptureControlsHeight, value => settings.CaptureControlsHeight = value);
            ApplyIfPresent(defaults.CaptureControlsX, value => settings.CaptureControlsX = value);
            ApplyIfPresent(defaults.CaptureControlsY, value => settings.CaptureControlsY = value);
            ApplyIfPresent(defaults.PinnedTargetProcessName, value => settings.PinnedTargetProcessName = value);
            ApplyIfPresent(defaults.PinnedTargetWindowTitle, value => settings.PinnedTargetWindowTitle = value);
        }

        private static void ApplyLegacyMainPanelDefaults(MainPanelSettings settings, DefaultSttSettings defaults)
        {
            if (settings == null || defaults == null)
            {
                return;
            }

            ApplyIfPresent(defaults.LastPromptId, value => settings.LastPromptId = value);
            ApplyIfPresent(defaults.ManualPromptId, value => settings.ManualPromptId = value);
            if (defaults.ManualPromptIds != null)
            {
                settings.ManualPromptIds = new List<string>(defaults.ManualPromptIds);
            }

            ApplyIfPresent(defaults.MainPanelShowAutoSelect, value => settings.ShowAutoSelect = value);
            ApplyIfPresent(defaults.MainPanelManualPromptCount, value => settings.ManualPromptCount = value);
            ApplyIfPresent(defaults.MainPanelShowRgb, value => settings.ShowRgb = value);
            ApplyIfPresent(defaults.MainPanelShowOcr, value => settings.ShowOcr = value);
            ApplyIfPresent(defaults.MainPanelShowStt, value => settings.ShowStt = value);
            ApplyIfPresent(defaults.CapturePanelPinned, value => settings.CapturePanelPinned = value);
            ApplyIfPresent(defaults.CaptureOverlayRedWidth, value => settings.CaptureOverlayRedWidth = value);
            ApplyIfPresent(defaults.CaptureOverlayRedHeight, value => settings.CaptureOverlayRedHeight = value);
            ApplyIfPresent(defaults.CaptureOverlayRedX, value => settings.CaptureOverlayRedX = value);
            ApplyIfPresent(defaults.CaptureOverlayRedY, value => settings.CaptureOverlayRedY = value);
            ApplyIfPresent(defaults.CaptureOverlayGreenWidth, value => settings.CaptureOverlayGreenWidth = value);
            ApplyIfPresent(defaults.CaptureOverlayGreenHeight, value => settings.CaptureOverlayGreenHeight = value);
            ApplyIfPresent(defaults.CaptureOverlayGreenX, value => settings.CaptureOverlayGreenX = value);
            ApplyIfPresent(defaults.CaptureOverlayGreenY, value => settings.CaptureOverlayGreenY = value);
            ApplyIfPresent(defaults.CaptureOverlayBlueWidth, value => settings.CaptureOverlayBlueWidth = value);
            ApplyIfPresent(defaults.CaptureOverlayBlueHeight, value => settings.CaptureOverlayBlueHeight = value);
            ApplyIfPresent(defaults.CaptureOverlayBlueX, value => settings.CaptureOverlayBlueX = value);
            ApplyIfPresent(defaults.CaptureOverlayBlueY, value => settings.CaptureOverlayBlueY = value);
            ApplyIfPresent(defaults.CaptureOverlayOpacityPercent, value => settings.CaptureOverlayOpacityPercent = value);
            ApplyIfPresent(defaults.CaptureOverlayThickness, value =>
                settings.CaptureOverlayThickness = MainPanelSettings.NormalizeCaptureOverlayThickness(value));
            ApplyIfPresent(defaults.CaptureControlsWidth, value => settings.CaptureControlsWidth = value);
            ApplyIfPresent(defaults.CaptureControlsHeight, value => settings.CaptureControlsHeight = value);
            ApplyIfPresent(defaults.CaptureControlsX, value => settings.CaptureControlsX = value);
            ApplyIfPresent(defaults.CaptureControlsY, value => settings.CaptureControlsY = value);
            ApplyIfPresent(defaults.PinnedTargetProcessName, value => settings.PinnedTargetProcessName = value);
            ApplyIfPresent(defaults.PinnedTargetWindowTitle, value => settings.PinnedTargetWindowTitle = value);
        }

        private static List<T> CloneList<T>(List<T> items)
        {
            if (items == null)
            {
                return new List<T>();
            }

            string json = JsonConvert.SerializeObject(items);
            return JsonConvert.DeserializeObject<List<T>>(json) ?? new List<T>();
        }

        private static void ApplyIfPresent(string value, Action<string> apply)
        {
            if (value != null)
            {
                apply(value);
            }
        }

        private static void ApplyIfPresent<T>(T? value, Action<T> apply) where T : struct
        {
            if (value.HasValue)
            {
                apply(value.Value);
            }
        }
    }
}
