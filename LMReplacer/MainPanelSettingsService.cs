using System;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace LMReplacer
{
    public sealed class MainPanelSettingsService
    {
        private const string SettingsFileName = "main_panel_setting.json";
        private const string LegacySettingsFileName = "stt_settings.json";

        private bool _loadFailed;
        private string _failedSettingsPath;
        private string _recoveryBackupPath;

        public static string SettingsFilePath => Path.Combine(SettingsService.AppFolderPath, SettingsFileName);

        private static string LegacySettingsFilePath => Path.Combine(SettingsService.AppFolderPath, LegacySettingsFileName);

        public MainPanelSettings Load()
        {
            string readPath = GetReadSettingsFilePath();
            if (!File.Exists(readPath))
            {
                ClearLoadFailure();
                MainPanelSettings settings = CreateDefaultSettingsFromLastBundle(null);
                Save(settings);
                return settings;
            }

            try
            {
                string json = File.ReadAllText(readPath, Encoding.UTF8);
                JObject root = JObject.Parse(json);
                MainPanelSettings settings = root.ToObject<MainPanelSettings>();
                ApplyLegacyRuntimeFields(settings, root);
                if (settings == null)
                {
                    throw new JsonSerializationException("Main panel settings contained a null root value.");
                }

                ClearLoadFailure();
                NormalizeSettings(settings);
                if (IsLegacySettingsPath(readPath))
                {
                    Save(settings);
                }

                return settings;
            }
            catch (Exception ex)
            {
                SttLogService.Append("Load Main Panel Settings Failed", ex.ToString());
                if (IsLegacySettingsPath(readPath))
                {
                    ClearLoadFailure();
                    return CreateDefaultSettingsFromLastBundle(null);
                }

                _loadFailed = true;
                _failedSettingsPath = readPath;
                _recoveryBackupPath = PreserveFailedSettingsFile(readPath, ex);
                return CreateDefaultSettingsFromLastBundle(null);
            }
        }

        public System.Threading.Tasks.Task<MainPanelSettings> LoadAsync(string preferredHubUrl = null)
        {
            return LoadAsync(preferredHubUrl, null, true);
        }

        public async System.Threading.Tasks.Task<MainPanelSettings> LoadAsync(
            string preferredHubUrl,
            TimeSpan? timeout,
            bool allowWebHub)
        {
            if (File.Exists(SettingsFilePath) || File.Exists(LegacySettingsFilePath))
            {
                return Load();
            }

            try
            {
                var options = new DefaultSettingsLoadOptions
                {
                    PreferredHubUrl = preferredHubUrl,
                    AllowWebHub = allowWebHub
                };
                if (timeout.HasValue)
                {
                    options.Timeout = timeout.Value;
                }

                var result = await DefaultSettingsProvider.Instance
                    .LoadAsync(options)
                    .ConfigureAwait(false);

                MainPanelSettings settings = DefaultSettingsProvider.Instance.CreateMainPanelSettings(result.Bundle);
                Save(settings);
                return settings;
            }
            catch (Exception ex)
            {
                SttLogService.Append("Load Main Panel Settings Async Failed", ex.ToString());
                MainPanelSettings settings = CreateDefaultSettingsFromLastBundle(null);
                Save(settings);
                return settings;
            }
        }

        public void Save(MainPanelSettings settings)
        {
            if (settings == null)
            {
                SttLogService.Append("Save Main Panel Settings Skipped", "Settings value was null.");
                return;
            }

            try
            {
                SaveOrThrow(settings);
            }
            catch (Exception ex)
            {
                SttLogService.Append("Save Main Panel Settings Failed", ex.ToString());
            }
        }

        public void SaveOrThrow(MainPanelSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));
            EnsureFailedLoadCanBeRecovered();
            NormalizeSettings(settings);
            string json = JsonConvert.SerializeObject(settings, Formatting.Indented);
            WriteAllTextAtomically(SettingsFilePath, json);
            ClearLoadFailure();
        }

        private static MainPanelSettings CreateDefaultSettingsFromLastBundle(MainPanelSettings preserved)
        {
            var result = DefaultSettingsProvider.Instance.GetLastResultOrLocal();
            return DefaultSettingsProvider.Instance.CreateMainPanelSettings(result.Bundle, preserved);
        }

        private static string GetReadSettingsFilePath()
        {
            if (File.Exists(SettingsFilePath))
            {
                return SettingsFilePath;
            }

            if (File.Exists(LegacySettingsFilePath))
            {
                return LegacySettingsFilePath;
            }

            return SettingsFilePath;
        }

        private static bool IsLegacySettingsPath(string filePath)
        {
            return string.Equals(
                Path.GetFullPath(filePath ?? string.Empty),
                Path.GetFullPath(LegacySettingsFilePath),
                StringComparison.OrdinalIgnoreCase);
        }

        private static void ApplyLegacyRuntimeFields(MainPanelSettings settings, JObject root)
        {
            if (settings == null || root == null)
            {
                return;
            }

            ApplyBoolAlias(root, "MainPanelShowAutoSelect", value => settings.ShowAutoSelect = value);
            ApplyIntAlias(root, "MainPanelManualPromptCount", value => settings.ManualPromptCount = value);
            ApplyBoolAlias(root, "MainPanelShowRgb", value => settings.ShowRgb = value);
            ApplyBoolAlias(root, "MainPanelShowOcr", value => settings.ShowOcr = value);
            ApplyBoolAlias(root, "MainPanelShowStt", value => settings.ShowStt = value);
        }

        private static void ApplyBoolAlias(JObject root, string propertyName, Action<bool> apply)
        {
            JToken token;
            if (root.TryGetValue(propertyName, StringComparison.OrdinalIgnoreCase, out token) && token.Type != JTokenType.Null)
            {
                apply(token.Value<bool>());
            }
        }

        private static void ApplyIntAlias(JObject root, string propertyName, Action<int> apply)
        {
            JToken token;
            if (root.TryGetValue(propertyName, StringComparison.OrdinalIgnoreCase, out token) && token.Type != JTokenType.Null)
            {
                apply(token.Value<int>());
            }
        }
        private static void NormalizeSettings(MainPanelSettings settings)
        {
            if (settings == null)
            {
                return;
            }

            settings.CaptureOverlayThickness =
                MainPanelSettings.NormalizeCaptureOverlayThickness(settings.CaptureOverlayThickness);
            settings.ShowAutoSelect = MainPanelSettings.ResolveVisibility(settings.ShowAutoSelect);
            settings.ManualPromptCount =
                MainPanelSettings.NormalizeManualPromptCount(settings.ManualPromptCount);
            settings.ShowRed = settings.IsColorButtonVisible(CaptureOverlayColor.Red);
            settings.ShowGreen = settings.IsColorButtonVisible(CaptureOverlayColor.Green);
            settings.ShowBlue = settings.IsColorButtonVisible(CaptureOverlayColor.Blue);
            settings.ShowRgb = settings.ShowRed.Value || settings.ShowGreen.Value || settings.ShowBlue.Value;
            settings.ShowOcr = MainPanelSettings.ResolveVisibility(settings.ShowOcr);
            settings.ShowStt = MainPanelSettings.ResolveVisibility(settings.ShowStt);
            settings.MenuButtonOrder = MainPanelSettings.NormalizeMenuButtonOrder(settings.MenuButtonOrder);
            settings.DetachedButtons = MainPanelSettings.NormalizeDetachedButtons(settings.DetachedButtons);
            settings.ButtonAppearances = MainPanelSettings.NormalizeButtonAppearances(settings.ButtonAppearances);
            settings.ManualPromptIds = MainPanelSettings.NormalizeManualPromptIds(
                settings.ManualPromptIds,
                settings.ManualPromptId,
                settings.LastPromptId,
                settings.ManualPromptCount.Value);

            if (string.IsNullOrWhiteSpace(settings.ManualPromptId))
            {
                settings.ManualPromptId = GetFirstManualPromptId(settings);
            }

            if (string.IsNullOrWhiteSpace(settings.LastPromptId))
            {
                settings.LastPromptId = settings.ManualPromptId;
            }
        }

        private static string GetFirstManualPromptId(MainPanelSettings settings)
        {
            if (settings == null || settings.ManualPromptIds == null)
            {
                return string.Empty;
            }

            foreach (string promptId in settings.ManualPromptIds)
            {
                if (!string.IsNullOrWhiteSpace(promptId))
                {
                    return promptId.Trim();
                }
            }

            return string.Empty;
        }

        private void ClearLoadFailure()
        {
            _loadFailed = false;
            _failedSettingsPath = null;
            _recoveryBackupPath = null;
        }

        private static string PreserveFailedSettingsFile(string filePath, Exception loadError)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            {
                return null;
            }

            return FailedSettingsFileRecovery.Quarantine(
                filePath,
                backupPath =>
                {
                    SttLogService.Append(
                        "Main Panel Settings Recovery",
                        "Quarantined failed main panel settings at '" +
                        backupPath +
                        "' after load error: " +
                        loadError.Message);
                },
                backupError =>
                {
                    SttLogService.Append("Main Panel Settings Recovery Failed", backupError.ToString());
                });
        }

        private void EnsureFailedLoadCanBeRecovered()
        {
            if (!_loadFailed)
            {
                return;
            }

            string failedPath = string.IsNullOrWhiteSpace(_failedSettingsPath)
                ? SettingsFilePath
                : _failedSettingsPath;

            FailedSettingsFileRecovery.EnsureCanReplace(
                failedPath,
                _recoveryBackupPath,
                "Cannot save main panel settings because the failed source could not be quarantined safely.");
        }

        private static void WriteAllTextAtomically(string filePath, string content)
        {
            AtomicSettingsFileWriter.WriteAllText(
                filePath,
                content,
                "Main panel settings directory could not be determined.",
                cleanupError =>
                {
                    SttLogService.Append(
                        "Main Panel Settings Cleanup Failed",
                        cleanupError.ToString());
                });
        }
    }
}
