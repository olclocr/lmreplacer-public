using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Forms;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace LMReplacer
{
    internal sealed class DefaultSettingsBundle
    {
        [JsonProperty("schema_version")]
        public int SchemaVersion { get; set; }

        [JsonProperty("defaults_version")]
        public string DefaultsVersion { get; set; }

        [JsonProperty("generated_at")]
        public DateTime? GeneratedAt { get; set; }

        [JsonProperty("source_url")]
        public string SourceUrl { get; set; }

        [JsonProperty("fetched_at")]
        public DateTime? FetchedAt { get; set; }

        [JsonProperty("bootstrap_webhub_url")]
        public string BootstrapWebHubUrl { get; set; }

        [JsonProperty("server_settings")]
        public DefaultServerSettings ServerSettings { get; set; }

        [JsonProperty("server_runtime")]
        public DefaultServerRuntimeProfile ServerRuntime { get; set; }

        [JsonProperty("stt_settings")]
        public DefaultSttSettings SttSettings { get; set; }

        [JsonProperty("main_panel_settings")]
        public DefaultMainPanelSettings MainPanelSettings { get; set; }

        [JsonProperty("axis1_ui_state")]
        public DefaultPopupUiState Axis1UiState { get; set; }

        [JsonProperty("prompts")]
        public List<PromptItem> Prompts { get; set; }

        [JsonProperty("tools")]
        public List<ToolItem> Tools { get; set; }

        public long? GetKnownMaxTokens()
        {
            return FirstPositiveLong(
                ReadPositiveLongToken(ServerSettings == null ? null : ServerSettings.MaxTokens),
                ReadPositiveLongToken(ServerSettings == null ? null : ServerSettings.MaxModelLen),
                ReadPositiveLongToken(ServerRuntime == null ? null : ServerRuntime.MaxModelLen),
                ReadPositiveLongToken(ServerRuntime == null ? null : ServerRuntime.ModelLen));
        }

        private static long? FirstPositiveLong(params long?[] values)
        {
            foreach (long? value in values)
            {
                if (value.HasValue && value.Value > 0)
                {
                    return value;
                }
            }

            return null;
        }

        private static long? ReadPositiveLongToken(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null)
            {
                return null;
            }

            if (token.Type != JTokenType.Integer &&
                token.Type != JTokenType.Float &&
                token.Type != JTokenType.String)
            {
                return null;
            }

            var valueToken = token as JValue;
            if (valueToken == null || valueToken.Value == null)
            {
                return null;
            }

            try
            {
                decimal value = Convert.ToDecimal(valueToken.Value, CultureInfo.InvariantCulture);
                if (value <= 0 || value > long.MaxValue || decimal.Truncate(value) != value)
                {
                    return null;
                }

                return (long)value;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    internal sealed class DefaultServerSettings
    {
        [JsonProperty("base_url")]
        public string BaseUrl { get; set; }

        [JsonProperty("model_name")]
        public string ModelName { get; set; }

        [JsonProperty("service_provider")]
        public string ServiceProvider { get; set; }

        [JsonProperty("api_key")]
        public string ApiKey { get; set; }

        [JsonProperty("base_system_prompt")]
        public string BaseSystemPrompt { get; set; }

        [JsonProperty("extraction_regex")]
        public string ExtractionRegex { get; set; }

        [JsonProperty("removal_regex")]
        public string RemovalRegex { get; set; }

        [JsonProperty("ocr_api_url")]
        public string OcrApiUrl { get; set; }

        [JsonProperty("ocr_model_name")]
        public string OcrModelName { get; set; }

        [JsonProperty("ocr_api_key")]
        public string OcrApiKey { get; set; }

        [JsonProperty("ocr_system_prompt")]
        public string OcrSystemPrompt { get; set; }

        [JsonProperty("max_model_len")]
        public JToken MaxModelLen { get; set; }

        [JsonProperty("max_tokens")]
        public JToken MaxTokens { get; set; }

        [JsonProperty("log_payloads")]
        public bool? LogPayloads { get; set; }

        [JsonProperty("ocr_action_type")]
        public PromptActionType? OcrActionType { get; set; }

        [JsonProperty("prompt_hub_url")]
        public string PromptHubUrl { get; set; }

        [JsonProperty("stt_hotkey")]
        public Keys? SttHotkey { get; set; }

        [JsonProperty("stt_modifiers")]
        public uint? SttModifiers { get; set; }

        [JsonProperty("auto_run_hotkey")]
        public Keys? AutoRunHotkey { get; set; }

        [JsonProperty("auto_run_modifiers")]
        public uint? AutoRunModifiers { get; set; }

        [JsonProperty("ocr_red_hotkey")]
        public Keys? OcrRedHotkey { get; set; }

        [JsonProperty("ocr_red_modifiers")]
        public uint? OcrRedModifiers { get; set; }

        [JsonProperty("ocr_green_hotkey")]
        public Keys? OcrGreenHotkey { get; set; }

        [JsonProperty("ocr_green_modifiers")]
        public uint? OcrGreenModifiers { get; set; }

        [JsonProperty("ocr_blue_hotkey")]
        public Keys? OcrBlueHotkey { get; set; }

        [JsonProperty("ocr_blue_modifiers")]
        public uint? OcrBlueModifiers { get; set; }

        [JsonProperty("ocr_roi_hotkey")]
        public Keys? OcrRoiHotkey { get; set; }

        [JsonProperty("ocr_roi_modifiers")]
        public uint? OcrRoiModifiers { get; set; }

        [JsonProperty("user_id")]
        public string UserId { get; set; }

        [JsonProperty("use_system_tools")]
        public bool? UseSystemTools { get; set; }

        [JsonProperty("temperature")]
        public double? Temperature { get; set; }

        [JsonProperty("use_model_default_temperature")]
        public bool? UseModelDefaultTemperature { get; set; }
    }

    internal sealed class DefaultServerRuntimeProfile
    {
        [JsonProperty("max_model_len")]
        public JToken MaxModelLen { get; set; }

        [JsonProperty("model_len")]
        public JToken ModelLen { get; set; }
    }

    internal sealed class DefaultSttSettings
    {
        [JsonProperty("web_socket_url")]
        public string WebSocketUrl { get; set; }

        [JsonProperty("transcription_options_text")]
        public string TranscriptionOptionsText { get; set; }

        [JsonProperty("last_prompt_id")]
        public string LastPromptId { get; set; }

        [JsonProperty("autorun_prompt")]
        public bool? AutorunPrompt { get; set; }

        [JsonProperty("autorun_prompt_id")]
        public string AutorunPromptId { get; set; }

        [JsonProperty("manual_prompt_id")]
        public string ManualPromptId { get; set; }

        [JsonProperty("manual_prompt_ids")]
        public List<string> ManualPromptIds { get; set; }

        [JsonProperty("main_panel_show_auto_select")]
        public bool? MainPanelShowAutoSelect { get; set; }

        [JsonProperty("main_panel_manual_prompt_count")]
        public int? MainPanelManualPromptCount { get; set; }

        [JsonProperty("main_panel_show_rgb")]
        public bool? MainPanelShowRgb { get; set; }

        [JsonProperty("main_panel_show_ocr")]
        public bool? MainPanelShowOcr { get; set; }

        [JsonProperty("main_panel_show_stt")]
        public bool? MainPanelShowStt { get; set; }

        [JsonProperty("mode")]
        public SttInteractionMode? Mode { get; set; }

        [JsonProperty("chunk_milliseconds")]
        public int? ChunkMilliseconds { get; set; }

        [JsonProperty("window_width")]
        public int? WindowWidth { get; set; }

        [JsonProperty("window_height")]
        public int? WindowHeight { get; set; }

        [JsonProperty("window_x")]
        public int? WindowX { get; set; }

        [JsonProperty("window_y")]
        public int? WindowY { get; set; }

        [JsonProperty("always_on_top")]
        public bool? AlwaysOnTop { get; set; }

        [JsonProperty("capture_panel_pinned")]
        public bool? CapturePanelPinned { get; set; }

        [JsonProperty("capture_overlay_red_width")]
        public int? CaptureOverlayRedWidth { get; set; }

        [JsonProperty("capture_overlay_red_height")]
        public int? CaptureOverlayRedHeight { get; set; }

        [JsonProperty("capture_overlay_red_x")]
        public int? CaptureOverlayRedX { get; set; }

        [JsonProperty("capture_overlay_red_y")]
        public int? CaptureOverlayRedY { get; set; }

        [JsonProperty("capture_overlay_green_width")]
        public int? CaptureOverlayGreenWidth { get; set; }

        [JsonProperty("capture_overlay_green_height")]
        public int? CaptureOverlayGreenHeight { get; set; }

        [JsonProperty("capture_overlay_green_x")]
        public int? CaptureOverlayGreenX { get; set; }

        [JsonProperty("capture_overlay_green_y")]
        public int? CaptureOverlayGreenY { get; set; }

        [JsonProperty("capture_overlay_blue_width")]
        public int? CaptureOverlayBlueWidth { get; set; }

        [JsonProperty("capture_overlay_blue_height")]
        public int? CaptureOverlayBlueHeight { get; set; }

        [JsonProperty("capture_overlay_blue_x")]
        public int? CaptureOverlayBlueX { get; set; }

        [JsonProperty("capture_overlay_blue_y")]
        public int? CaptureOverlayBlueY { get; set; }

        [JsonProperty("capture_overlay_opacity_percent")]
        public int? CaptureOverlayOpacityPercent { get; set; }

        [JsonProperty("capture_overlay_thickness")]
        public int? CaptureOverlayThickness { get; set; }

        [JsonProperty("capture_controls_width")]
        public int? CaptureControlsWidth { get; set; }

        [JsonProperty("capture_controls_height")]
        public int? CaptureControlsHeight { get; set; }

        [JsonProperty("capture_controls_x")]
        public int? CaptureControlsX { get; set; }

        [JsonProperty("capture_controls_y")]
        public int? CaptureControlsY { get; set; }

        [JsonProperty("pinned_target_process_name")]
        public string PinnedTargetProcessName { get; set; }

        [JsonProperty("pinned_target_window_title")]
        public string PinnedTargetWindowTitle { get; set; }
    }

    internal sealed class DefaultMainPanelSettings
    {
        [JsonProperty("last_prompt_id")]
        public string LastPromptId { get; set; }

        [JsonProperty("manual_prompt_id")]
        public string ManualPromptId { get; set; }

        [JsonProperty("manual_prompt_ids")]
        public List<string> ManualPromptIds { get; set; }

        [JsonProperty("show_auto_select")]
        public bool? ShowAutoSelect { get; set; }

        [JsonProperty("manual_prompt_count")]
        public int? ManualPromptCount { get; set; }

        [JsonProperty("show_rgb")]
        public bool? ShowRgb { get; set; }

        [JsonProperty("show_ocr")]
        public bool? ShowOcr { get; set; }

        [JsonProperty("show_stt")]
        public bool? ShowStt { get; set; }

        [JsonProperty("capture_panel_pinned")]
        public bool? CapturePanelPinned { get; set; }

        [JsonProperty("capture_overlay_red_width")]
        public int? CaptureOverlayRedWidth { get; set; }

        [JsonProperty("capture_overlay_red_height")]
        public int? CaptureOverlayRedHeight { get; set; }

        [JsonProperty("capture_overlay_red_x")]
        public int? CaptureOverlayRedX { get; set; }

        [JsonProperty("capture_overlay_red_y")]
        public int? CaptureOverlayRedY { get; set; }

        [JsonProperty("capture_overlay_green_width")]
        public int? CaptureOverlayGreenWidth { get; set; }

        [JsonProperty("capture_overlay_green_height")]
        public int? CaptureOverlayGreenHeight { get; set; }

        [JsonProperty("capture_overlay_green_x")]
        public int? CaptureOverlayGreenX { get; set; }

        [JsonProperty("capture_overlay_green_y")]
        public int? CaptureOverlayGreenY { get; set; }

        [JsonProperty("capture_overlay_blue_width")]
        public int? CaptureOverlayBlueWidth { get; set; }

        [JsonProperty("capture_overlay_blue_height")]
        public int? CaptureOverlayBlueHeight { get; set; }

        [JsonProperty("capture_overlay_blue_x")]
        public int? CaptureOverlayBlueX { get; set; }

        [JsonProperty("capture_overlay_blue_y")]
        public int? CaptureOverlayBlueY { get; set; }

        [JsonProperty("capture_overlay_opacity_percent")]
        public int? CaptureOverlayOpacityPercent { get; set; }

        [JsonProperty("capture_overlay_thickness")]
        public int? CaptureOverlayThickness { get; set; }

        [JsonProperty("capture_controls_width")]
        public int? CaptureControlsWidth { get; set; }

        [JsonProperty("capture_controls_height")]
        public int? CaptureControlsHeight { get; set; }

        [JsonProperty("capture_controls_x")]
        public int? CaptureControlsX { get; set; }

        [JsonProperty("capture_controls_y")]
        public int? CaptureControlsY { get; set; }

        [JsonProperty("pinned_target_process_name")]
        public string PinnedTargetProcessName { get; set; }

        [JsonProperty("pinned_target_window_title")]
        public string PinnedTargetWindowTitle { get; set; }
    }
    internal sealed class DefaultPopupUiState
    {
        [JsonProperty("z_order_mode")]
        public PopupZOrderMode? ZOrderMode { get; set; }

        [JsonProperty("popup_location_x")]
        public int? PopupLocationX { get; set; }

        [JsonProperty("popup_location_y")]
        public int? PopupLocationY { get; set; }
    }

    internal sealed class DefaultSettingsLoadOptions
    {
        public DefaultSettingsLoadOptions()
        {
            AllowWebHub = true;
            UseCache = true;
            Timeout = TimeSpan.FromSeconds(2);
        }

        public string PreferredHubUrl { get; set; }
        public bool AllowWebHub { get; set; }
        public bool UseCache { get; set; }
        public bool BypassCache { get; set; }
        public TimeSpan Timeout { get; set; }
    }

    internal sealed class DefaultSettingsLoadResult
    {
        public DefaultSettingsBundle Bundle { get; set; }
        public string Source { get; set; }
        public string EffectiveHubUrl { get; set; }
        public string ErrorMessage { get; set; }

        public bool UsedWebHub
        {
            get { return string.Equals(Source, "webhub", StringComparison.OrdinalIgnoreCase); }
        }
    }
}
