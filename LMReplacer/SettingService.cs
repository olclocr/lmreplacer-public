using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using System.Text; 
using System.Linq;

namespace LMReplacer
{
    public class SettingsService
    {
        private static readonly SettingsService _instance = new SettingsService();
        public static SettingsService Instance => _instance;

        private ServerSettings _cachedServerSettings = null;
        private List<PromptItem> _cachedPrompts = null;
        private List<ToolItem> _cachedTools = null;
        private bool _promptLoadFailed;
        private string _promptRecoveryBackupPath;
        private bool _serverSettingsLoadFailed;
        private string _serverSettingsRecoveryBackupPath;
        private bool _toolsLoadFailed;
        private string _toolsRecoveryBackupPath;

        private const string AppFolderName = "ReplacerLM";
        private const string RagSubfolder = "RAG_Files";
        private const string LogFileName = "activity.log";

        public static string AppFolderPath { get; }
        public static string RagFolderPath { get; }
        public static string LogFilePath { get; }
        public static string PromptsFilePath => configFilePath;
        public static string ServerConfigFilePath => serverConfigFilePath;
        public static string ToolsFilePath => toolsFilePath;

        private static readonly string configFilePath;
        private static readonly string serverConfigFilePath;
        private static readonly string toolsFilePath; 


        static SettingsService()
        {
            AppFolderPath = AppDomain.CurrentDomain.BaseDirectory; 
            RagFolderPath = Path.Combine(AppFolderPath, RagSubfolder);
            LogFilePath = Path.Combine(AppFolderPath, LogFileName);
            configFilePath = Path.Combine(AppFolderPath, "prompts.json");
            serverConfigFilePath = Path.Combine(AppFolderPath, "server_config.json");
            toolsFilePath = Path.Combine(AppFolderPath, "tools.json");

            Directory.CreateDirectory(AppFolderPath);
            Directory.CreateDirectory(RagFolderPath);
        }

        private SettingsService() { }

        internal PromptItem LoadSavedPromptForPreview(Guid promptId)
        {
            try
            {
                if (File.Exists(SettingsService.PromptsFilePath))
                {
                    string json = File.ReadAllText(SettingsService.PromptsFilePath, Encoding.UTF8);
                    List<PromptItem> savedPrompts = JsonConvert.DeserializeObject<List<PromptItem>>(json) ?? new List<PromptItem>();
                    PromptItem savedPrompt = savedPrompts.FirstOrDefault(prompt => prompt.Id == promptId);
                    if (savedPrompt != null)
                    {
                        return savedPrompt;
                    }
                }
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Following Action Prompt Preview Load Error", ex.ToString());
            }

            return (LoadPrompts() ?? new List<PromptItem>()).FirstOrDefault(prompt => prompt.Id == promptId);
        }

        public List<PromptItem> LoadPrompts()
        {
            if (_cachedPrompts != null) return _cachedPrompts;

            if (!File.Exists(configFilePath))
            {
                ClearPromptLoadFailure();
                var defaultBundle = DefaultSettingsProvider.Instance.GetLastResultOrLocal().Bundle;
                _cachedPrompts = DefaultSettingsProvider.Instance.CreatePrompts(defaultBundle);
                SavePrompts(_cachedPrompts);
                return _cachedPrompts;
            }
            try
            {
                string json = File.ReadAllText(configFilePath, Encoding.UTF8);
                string migratedJson;
                if (PromptSettingsMigration.TryMigrateStructuredInputDescriptions(json, out migratedJson))
                {
                    string backupPath = configFilePath + ".before-yaml-autoprompt-migration.bak";
                    if (!File.Exists(backupPath))
                    {
                        File.Copy(configFilePath, backupPath, false);
                    }

                    WriteAllTextAtomically(configFilePath, migratedJson);
                    json = migratedJson;
                }

                _cachedPrompts = JsonConvert.DeserializeObject<List<PromptItem>>(json);
                if (_cachedPrompts == null)
                {
                    throw new JsonSerializationException("Prompt settings contained a null root value.");
                }
                ClearPromptLoadFailure();
                return _cachedPrompts;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Settings Load Error] {ex.Message}");
                _promptLoadFailed = true;
                _promptRecoveryBackupPath = PreserveFailedSettingsFile(configFilePath, "prompt", ex);
                _cachedPrompts = new List<PromptItem>();
                return _cachedPrompts;
            }
        }

        public void SavePrompts(List<PromptItem> prompts)
        {
            EnsureFailedLoadCanBeRecovered(
                configFilePath,
                "prompt",
                _promptLoadFailed,
                _promptRecoveryBackupPath);

            string json = JsonConvert.SerializeObject(prompts, Formatting.Indented);
            WriteAllTextAtomically(configFilePath, json);
            _cachedPrompts = prompts;
            ClearPromptLoadFailure();
        }

        public List<ToolItem> LoadTools()
        {
            if (_cachedTools != null) return _cachedTools;

            if (!File.Exists(toolsFilePath))
            {
                ClearToolsLoadFailure();
                var defaultBundle = DefaultSettingsProvider.Instance.GetLastResultOrLocal().Bundle;
                var defaultTools = DefaultSettingsProvider.Instance.CreateTools(defaultBundle);
                SaveTools(defaultTools);
                _cachedTools = defaultTools;
                return _cachedTools;
            }
            try
            {
                string json = File.ReadAllText(toolsFilePath, Encoding.UTF8);
                _cachedTools = JsonConvert.DeserializeObject<List<ToolItem>>(json) ?? new List<ToolItem>();
                ToolDefinitionValidator.ApplyValidation(_cachedTools);
                return _cachedTools;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Tools Load Error] {ex.Message}");
                _toolsLoadFailed = true;
                _toolsRecoveryBackupPath = PreserveFailedSettingsFile(toolsFilePath, "tool", ex);
                _cachedTools = DefaultSettingsProvider.Instance.CreateTools(DefaultSettingsProvider.Instance.GetLastResultOrLocal().Bundle);
                ToolDefinitionValidator.ApplyValidation(_cachedTools);
                return _cachedTools;
            }
        }

        public void SaveTools(List<ToolItem> tools)
        {
            EnsureFailedLoadCanBeRecovered(
                toolsFilePath,
                "tool",
                _toolsLoadFailed,
                _toolsRecoveryBackupPath);

            ToolDefinitionValidator.ApplyValidation(tools);
            string json = JsonConvert.SerializeObject(tools, Formatting.Indented);
            WriteAllTextAtomically(toolsFilePath, json);
            _cachedTools = tools;
            ClearToolsLoadFailure();
        }

        public void RestoreDefaultTools(out int addedCount, out int updatedCount)
        {
            var tools = LoadTools();
            addedCount = 0;
            updatedCount = 0;

            foreach (var defaultTool in DefaultSettingsProvider.Instance.CreateTools(DefaultSettingsProvider.Instance.GetLastResultOrLocal().Bundle))
            {
                var existingTool = tools.FirstOrDefault(tool =>
                    string.Equals(tool.Name, defaultTool.Name, StringComparison.OrdinalIgnoreCase));

                if (existingTool == null)
                {
                    tools.Add(defaultTool);
                    addedCount++;
                    continue;
                }

                if (RestoreDefaultToolValues(existingTool, defaultTool))
                {
                    updatedCount++;
                }
            }

            SaveTools(tools);
        }

        public ServerSettings LoadServerSettings()
        {
            if (_cachedServerSettings != null) return _cachedServerSettings;

            ServerSettings settings;
            if (!File.Exists(serverConfigFilePath))
            {
                var result = DefaultSettingsProvider.Instance.GetLastResultOrLocal();
                settings = DefaultSettingsProvider.Instance.CreateServerSettings(
                    result.Bundle,
                    null,
                    result.EffectiveHubUrl);
                SaveServerSettings(settings);
                _cachedServerSettings = settings;
                return settings;
            }
            try
            {
                string json = File.ReadAllText(serverConfigFilePath, Encoding.UTF8);
                settings = JsonConvert.DeserializeObject<ServerSettings>(json);
                if (settings == null)
                {
                    throw new JsonSerializationException("Server settings contained a null root value.");
                }

                settings.ApiKey = SettingsSecretCodec.UnprotectSecret(settings.ApiKey, keepPlaceholder: true, throwOnFailure: true);
                settings.OcrApiKey = SettingsSecretCodec.UnprotectSecret(settings.OcrApiKey, allowPlaintextFallback: true);
                settings.ServiceProvider = ServerSettings.NormalizeServiceProvider(settings.ServiceProvider);
                ClearServerSettingsLoadFailure();
                _cachedServerSettings = settings;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Settings Load Error] {ex.Message}");
                _serverSettingsLoadFailed = true;
                _serverSettingsRecoveryBackupPath = PreserveFailedSettingsFile(serverConfigFilePath, "server", ex);
                var result = DefaultSettingsProvider.Instance.GetLastResultOrLocal();
                settings = DefaultSettingsProvider.Instance.CreateServerSettings(
                    result.Bundle,
                    null,
                    result.EffectiveHubUrl);
                _cachedServerSettings = settings;
            }
            return settings;
        }

        public void SaveServerSettings(ServerSettings settings)
        {
            EnsureFailedLoadCanBeRecovered(
                serverConfigFilePath,
                "server",
                _serverSettingsLoadFailed,
                _serverSettingsRecoveryBackupPath);

            settings.ServiceProvider = ServerSettings.NormalizeServiceProvider(settings.ServiceProvider);
            ServerSettings settingsToSave = JsonConvert.DeserializeObject<ServerSettings>(JsonConvert.SerializeObject(settings));

            settingsToSave.ApiKey = SettingsSecretCodec.ProtectSecret(settingsToSave.ApiKey, keepPlaceholder: true);
            settingsToSave.OcrApiKey = SettingsSecretCodec.ProtectSecret(settingsToSave.OcrApiKey);

            string json = JsonConvert.SerializeObject(settingsToSave, Formatting.Indented);
            WriteAllTextAtomically(serverConfigFilePath, json);
            _cachedServerSettings = settings;
            ClearServerSettingsLoadFailure();
        }

        public void InvalidateCache()
        {
            _cachedServerSettings = null;
            _cachedPrompts = null;
            _cachedTools = null;
        }

        private static bool RestoreDefaultToolValues(ToolItem target, ToolItem source)
        {
            bool changed = false;

            if (target.Description != source.Description)
            {
                target.Description = source.Description;
                changed = true;
            }

            if (target.ParametersJson != source.ParametersJson)
            {
                target.ParametersJson = source.ParametersJson;
                changed = true;
            }

            if (target.ScriptBody != source.ScriptBody)
            {
                target.ScriptBody = source.ScriptBody;
                changed = true;
            }

            if (target.IsActive != source.IsActive)
            {
                target.IsActive = source.IsActive;
                changed = true;
            }

            return changed;
        }

        public async System.Threading.Tasks.Task<ServerSettings> LoadServerSettingsAsync()
        {
            if (_cachedServerSettings != null) return _cachedServerSettings;

            ServerSettings settings;
            if (!File.Exists(serverConfigFilePath))
            {
                var result = await DefaultSettingsProvider.Instance
                    .LoadAsync(new DefaultSettingsLoadOptions())
                    .ConfigureAwait(false);

                settings = DefaultSettingsProvider.Instance.CreateServerSettings(
                    result.Bundle,
                    null,
                    result.EffectiveHubUrl);

                SaveServerSettings(settings);
                _cachedServerSettings = settings;
                return settings;
            }

            try
            {
                string json = File.ReadAllText(serverConfigFilePath, Encoding.UTF8);
                settings = JsonConvert.DeserializeObject<ServerSettings>(json);
                if (settings == null)
                {
                    throw new JsonSerializationException("Server settings contained a null root value.");
                }

                settings.ApiKey = SettingsSecretCodec.UnprotectSecret(settings.ApiKey, keepPlaceholder: true, throwOnFailure: true);
                settings.OcrApiKey = SettingsSecretCodec.UnprotectSecret(settings.OcrApiKey, allowPlaintextFallback: true);
                settings.ServiceProvider = ServerSettings.NormalizeServiceProvider(settings.ServiceProvider);
                ClearServerSettingsLoadFailure();
                _cachedServerSettings = settings;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Settings Load Error] {ex.Message}");
                _serverSettingsLoadFailed = true;
                _serverSettingsRecoveryBackupPath = PreserveFailedSettingsFile(serverConfigFilePath, "server", ex);
                var result = await DefaultSettingsProvider.Instance
                    .LoadAsync(new DefaultSettingsLoadOptions())
                    .ConfigureAwait(false);

                settings = DefaultSettingsProvider.Instance.CreateServerSettings(
                    result.Bundle,
                    null,
                    result.EffectiveHubUrl);
                _cachedServerSettings = settings;
            }

            return settings;
        }

        public System.Threading.Tasks.Task EnsureToolsInitializedAsync(string preferredHubUrl)
        {
            return EnsureToolsInitializedAsync(preferredHubUrl, null, true);
        }

        public async System.Threading.Tasks.Task EnsureToolsInitializedAsync(
            string preferredHubUrl,
            TimeSpan? timeout,
            bool allowWebHub)
        {
            if (_cachedTools != null || File.Exists(toolsFilePath))
            {
                return;
            }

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

            SaveTools(DefaultSettingsProvider.Instance.CreateTools(result.Bundle));
        }

        private void ClearPromptLoadFailure()
        {
            _promptLoadFailed = false;
            _promptRecoveryBackupPath = null;
        }

        private void ClearServerSettingsLoadFailure()
        {
            _serverSettingsLoadFailed = false;
            _serverSettingsRecoveryBackupPath = null;
        }

        private void ClearToolsLoadFailure()
        {
            _toolsLoadFailed = false;
            _toolsRecoveryBackupPath = null;
        }

        private static string PreserveFailedSettingsFile(string filePath, string settingsName, Exception loadError)
        {
            if (!File.Exists(filePath))
            {
                return null;
            }

            return FailedSettingsFileRecovery.Quarantine(
                filePath,
                backupPath =>
                {
                    Console.WriteLine(
                        $"[Settings Recovery] Quarantined {settingsName} settings at '{backupPath}' after load error: {loadError.Message}");
                },
                backupError =>
                {
                    Console.WriteLine(
                        $"[Settings Recovery Error] Could not preserve {settingsName} settings: {backupError.Message}");
                });
        }

        private static void EnsureFailedLoadCanBeRecovered(
            string filePath,
            string settingsName,
            bool loadFailed,
            string recoveryBackupPath)
        {
            if (!loadFailed)
            {
                return;
            }

            FailedSettingsFileRecovery.EnsureCanReplace(
                filePath,
                recoveryBackupPath,
                $"Cannot save {settingsName} settings because the failed source could not be quarantined safely.");
        }

        internal static void WriteAllTextAtomically(string filePath, string content)
        {
            AtomicSettingsFileWriter.WriteAllText(
                filePath,
                content,
                "Settings directory could not be determined.",
                cleanupError =>
                {
                    Console.WriteLine($"[Settings Cleanup Error] Could not remove temporary settings file: {cleanupError.Message}");
                });
        }
    }
}
