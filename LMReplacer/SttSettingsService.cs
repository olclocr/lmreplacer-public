using System;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace LMReplacer
{
    public sealed class SttSettingsService
    {
        private const string SettingsFileName = "stt_settings.json";
        private const string LegacySettingsFileName = "main_panel_setting.json";

        private bool _loadFailed;
        private string _failedSettingsPath;
        private string _recoveryBackupPath;

        public static string SettingsFilePath => Path.Combine(SettingsService.AppFolderPath, SettingsFileName);

        private static string LegacySettingsFilePath => Path.Combine(SettingsService.AppFolderPath, LegacySettingsFileName);

        public SttSettings Load()
        {
            string readPath = GetReadSettingsFilePath();
            if (!File.Exists(readPath))
            {
                ClearLoadFailure();
                SttSettings settings = CreateDefaultSettingsFromLastBundle(null);
                Save(settings);
                return settings;
            }

            try
            {
                string json = File.ReadAllText(readPath, Encoding.UTF8);
                SttSettings settings = JsonConvert.DeserializeObject<SttSettings>(json);
                if (settings == null)
                {
                    throw new JsonSerializationException("STT settings contained a null root value.");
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
                SttLogService.Append("Load STT Settings Failed", ex.ToString());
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

        public System.Threading.Tasks.Task<SttSettings> LoadAsync(string preferredHubUrl = null)
        {
            return LoadAsync(preferredHubUrl, null, true);
        }

        public async System.Threading.Tasks.Task<SttSettings> LoadAsync(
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

                SttSettings settings = DefaultSettingsProvider.Instance.CreateSttSettings(result.Bundle);
                Save(settings);
                return settings;
            }
            catch (Exception ex)
            {
                SttLogService.Append("Load STT Settings Async Failed", ex.ToString());
                SttSettings settings = CreateDefaultSettingsFromLastBundle(null);
                Save(settings);
                return settings;
            }
        }

        public void Save(SttSettings settings)
        {
            if (settings == null)
            {
                SttLogService.Append("Save STT Settings Skipped", "Settings value was null.");
                return;
            }

            try
            {
                EnsureFailedLoadCanBeRecovered();
                NormalizeSettings(settings);
                string json = JsonConvert.SerializeObject(settings, Formatting.Indented);
                WriteAllTextAtomically(SettingsFilePath, json);
                ClearLoadFailure();
            }
            catch (Exception ex)
            {
                SttLogService.Append("Save STT Settings Failed", ex.ToString());
            }
        }

        private static SttSettings CreateDefaultSettingsFromLastBundle(SttSettings preserved)
        {
            var result = DefaultSettingsProvider.Instance.GetLastResultOrLocal();
            return DefaultSettingsProvider.Instance.CreateSttSettings(result.Bundle, preserved);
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

        private static void NormalizeSettings(SttSettings settings)
        {
            if (settings == null)
            {
                return;
            }

            settings.WebSocketUrl = (settings.WebSocketUrl ?? string.Empty).Trim();
            settings.TranscriptionOptionsText = SttTranscriptionOptions.NormalizeLineEndings(
                SttTranscriptionOptions.GetEffectiveText(settings.TranscriptionOptionsText));
            if (string.IsNullOrWhiteSpace(settings.AutorunPromptId))
            {
                settings.AutorunPromptId = MainPanelCoordinator.PromptNoneId;
            }

            settings.ChunkMilliseconds = SttSettings.NormalizeChunkMilliseconds(settings.ChunkMilliseconds);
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
                        "STT Settings Recovery",
                        "Quarantined failed STT settings at '" +
                        backupPath +
                        "' after load error: " +
                        loadError.Message);
                },
                backupError =>
                {
                    SttLogService.Append("STT Settings Recovery Failed", backupError.ToString());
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
                "Cannot save STT settings because the failed source could not be quarantined safely.");
        }

        private static void WriteAllTextAtomically(string filePath, string content)
        {
            AtomicSettingsFileWriter.WriteAllText(
                filePath,
                content,
                "STT settings directory could not be determined.",
                cleanupError =>
                {
                    SttLogService.Append(
                        "STT Settings Cleanup Failed",
                        cleanupError.ToString());
                });
        }
    }
}
