using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace LMReplacer
{
    internal sealed class DefaultSettingsProvider
    {
        private const int SupportedSchemaVersion = 1;
        private const string LocalBundleFileName = "default_settings.local.json";
        private const string CacheFileName = "default_settings.cache.json";
        private static readonly TimeSpan CacheTtl = TimeSpan.FromDays(30);

        private static readonly DefaultSettingsProvider _instance =
            new DefaultSettingsProvider(new DefaultSettingsHubClient());

        private readonly DefaultSettingsHubClient _hubClient;
        private readonly object _sync = new object();
        private DefaultSettingsLoadResult _lastResult;

        private DefaultSettingsProvider(DefaultSettingsHubClient hubClient)
        {
            _hubClient = hubClient;
        }

        public static DefaultSettingsProvider Instance
        {
            get { return _instance; }
        }

        private static string LocalBundlePath
        {
            get { return Path.Combine(SettingsService.AppFolderPath, LocalBundleFileName); }
        }

        private static string CachePath
        {
            get { return Path.Combine(SettingsService.AppFolderPath, CacheFileName); }
        }

        public async Task<DefaultSettingsLoadResult> LoadAsync(DefaultSettingsLoadOptions options)
        {
            options = options ?? new DefaultSettingsLoadOptions();

            DefaultSettingsLoadResult reusable = GetReusableLastResult(options);
            if (reusable != null)
            {
                return reusable;
            }

            DefaultSettingsBundleReadResult localRead = LoadLocalBundle();
            DefaultSettingsBundle localBundle = localRead.Bundle;
            string hubUrl = FirstNonEmpty(
                options.PreferredHubUrl,
                localBundle?.ServerSettings?.PromptHubUrl,
                localBundle?.BootstrapWebHubUrl);

            string webHubError = null;
            if (options.AllowWebHub && !string.IsNullOrWhiteSpace(hubUrl))
            {
                try
                {
                    DefaultSettingsBundle webHubBundle = await _hubClient
                        .FetchDefaultsAsync(hubUrl, options.Timeout)
                        .ConfigureAwait(false);

                    if (IsValidBundle(webHubBundle))
                    {
                        webHubBundle.SourceUrl = hubUrl;
                        webHubBundle.FetchedAt = DateTime.UtcNow;
                        SaveCache(webHubBundle);
                        return Remember(new DefaultSettingsLoadResult
                        {
                            Bundle = webHubBundle,
                            Source = "webhub",
                            EffectiveHubUrl = hubUrl
                        });
                    }

                    webHubError = "WebHub returned an invalid default settings bundle.";
                }
                catch (Exception ex)
                {
                    webHubError = ex.Message;
                }
            }

            if (options.UseCache && !options.BypassCache)
            {
                DefaultSettingsBundleReadResult cacheRead = LoadCacheBundle();
                if (cacheRead.Bundle != null)
                {
                    return Remember(new DefaultSettingsLoadResult
                    {
                        Bundle = cacheRead.Bundle,
                        Source = "cache",
                        EffectiveHubUrl = FirstNonEmpty(cacheRead.Bundle.SourceUrl, cacheRead.Bundle.ServerSettings?.PromptHubUrl, hubUrl),
                        ErrorMessage = FirstNonEmpty(webHubError, cacheRead.ErrorMessage, localRead.ErrorMessage)
                    });
                }

                if (!string.IsNullOrWhiteSpace(cacheRead.ErrorMessage))
                {
                    webHubError = FirstNonEmpty(webHubError, cacheRead.ErrorMessage);
                }
            }

            if (localBundle == null)
            {
                throw CreateLocalBundleUnavailableException(webHubError, localRead.ErrorMessage);
            }

            localBundle.SourceUrl = LocalBundlePath;
            return Remember(new DefaultSettingsLoadResult
            {
                Bundle = localBundle,
                Source = "local",
                EffectiveHubUrl = FirstNonEmpty(localBundle.ServerSettings?.PromptHubUrl, localBundle.BootstrapWebHubUrl, hubUrl),
                ErrorMessage = FirstNonEmpty(webHubError, localRead.ErrorMessage)
            });
        }

        public DefaultSettingsLoadResult GetLastResultOrLocal()
        {
            lock (_sync)
            {
                if (_lastResult != null)
                {
                    return _lastResult;
                }
            }

            DefaultSettingsBundleReadResult localRead = LoadLocalBundle();
            if (localRead.Bundle == null)
            {
                throw CreateLocalBundleUnavailableException(null, localRead.ErrorMessage);
            }

            DefaultSettingsBundle localBundle = localRead.Bundle;
            return Remember(new DefaultSettingsLoadResult
            {
                Bundle = localBundle,
                Source = "local",
                EffectiveHubUrl = FirstNonEmpty(localBundle.ServerSettings?.PromptHubUrl, localBundle.BootstrapWebHubUrl),
                ErrorMessage = localRead.ErrorMessage
            });
        }

        public ServerSettings CreateServerSettings(DefaultSettingsBundle bundle, ServerSettings preserved = null, string effectiveHubUrl = null)
        {
            if (bundle?.ServerSettings == null)
            {
                throw new InvalidOperationException("Default settings bundle must include server_settings.");
            }

            ServerSettings settings = DefaultSettingsFactory.CreateServerSettings(
                LoadLocalBundle().Bundle?.ServerSettings, bundle.ServerSettings, preserved);
            string hubUrl = FirstNonEmpty(bundle.ServerSettings.PromptHubUrl, effectiveHubUrl, bundle.BootstrapWebHubUrl, settings.PromptHubUrl);
            if (!string.IsNullOrWhiteSpace(hubUrl))
            {
                settings.PromptHubUrl = hubUrl;
            }
            return settings;
        }

        public SttSettings CreateSttSettings(DefaultSettingsBundle bundle, SttSettings preserved = null)
        {
            return DefaultSettingsFactory.CreateSttSettings(
                LoadLocalBundle().Bundle?.SttSettings, bundle?.SttSettings, preserved);
        }

        public MainPanelSettings CreateMainPanelSettings(DefaultSettingsBundle bundle, MainPanelSettings preserved = null)
        {
            return DefaultSettingsFactory.CreateMainPanelSettings(LoadLocalBundle().Bundle, bundle, preserved);
        }

        public PopupUiState CreatePopupUiState(DefaultSettingsBundle bundle)
        {
            return DefaultSettingsFactory.CreatePopupUiState(LoadLocalBundle().Bundle?.Axis1UiState, bundle?.Axis1UiState);
        }

        public List<PromptItem> CreatePrompts(DefaultSettingsBundle bundle)
        {
            List<PromptItem> prompts = bundle?.Prompts;
            if (prompts == null || prompts.Count == 0)
            {
                prompts = LoadLocalBundle().Bundle?.Prompts;
            }
            return DefaultSettingsFactory.CreatePrompts(prompts);
        }

        public List<ToolItem> CreateTools(DefaultSettingsBundle bundle)
        {
            List<ToolItem> sourceTools = bundle?.Tools;
            if (sourceTools == null || sourceTools.Count == 0)
            {
                sourceTools = LoadLocalBundle().Bundle?.Tools;
            }
            return DefaultSettingsFactory.CreateTools(sourceTools);
        }

        private DefaultSettingsLoadResult GetReusableLastResult(DefaultSettingsLoadOptions options)
        {
            if (options.BypassCache)
            {
                return null;
            }

            lock (_sync)
            {
                if (_lastResult == null)
                {
                    return null;
                }

                if (string.IsNullOrWhiteSpace(options.PreferredHubUrl) ||
                    string.Equals(
                        NormalizeUrl(options.PreferredHubUrl),
                        NormalizeUrl(_lastResult.EffectiveHubUrl),
                        StringComparison.OrdinalIgnoreCase))
                {
                    return _lastResult;
                }
            }

            return null;
        }

        private DefaultSettingsLoadResult Remember(DefaultSettingsLoadResult result)
        {
            lock (_sync)
            {
                _lastResult = result;
            }

            return result;
        }

        private static DefaultSettingsBundleReadResult LoadLocalBundle()
        {
            try
            {
                if (!File.Exists(LocalBundlePath))
                {
                    return DefaultSettingsBundleReadResult.Missing();
                }

                string json = File.ReadAllText(LocalBundlePath, Encoding.UTF8);
                DefaultSettingsBundle bundle = JsonConvert.DeserializeObject<DefaultSettingsBundle>(json);
                if (IsValidBundle(bundle))
                {
                    return DefaultSettingsBundleReadResult.Success(bundle);
                }

                return DefaultSettingsBundleReadResult.Failure(
                    "Local default settings bundle is invalid: " + LocalBundlePath);
            }
            catch (Exception ex)
            {
                return DefaultSettingsBundleReadResult.Failure(
                    "Local default settings bundle could not be loaded: " + ex.Message);
            }
        }

        private static DefaultSettingsBundleReadResult LoadCacheBundle()
        {
            try
            {
                if (!File.Exists(CachePath))
                {
                    return DefaultSettingsBundleReadResult.Missing();
                }

                string json = File.ReadAllText(CachePath, Encoding.UTF8);
                DefaultSettingsBundle bundle = JsonConvert.DeserializeObject<DefaultSettingsBundle>(json);
                if (!IsValidBundle(bundle))
                {
                    return DefaultSettingsBundleReadResult.Failure(
                        "Cached default settings bundle is invalid: " + CachePath);
                }

                DateTime fetchedAt = bundle.FetchedAt ?? File.GetLastWriteTimeUtc(CachePath);
                if (DateTime.UtcNow - fetchedAt > CacheTtl)
                {
                    return DefaultSettingsBundleReadResult.Failure(
                        "Cached default settings bundle is expired: " + CachePath);
                }

                return DefaultSettingsBundleReadResult.Success(bundle);
            }
            catch (Exception ex)
            {
                return DefaultSettingsBundleReadResult.Failure(
                    "Cached default settings bundle could not be loaded: " + ex.Message);
            }
        }

        private static void SaveCache(DefaultSettingsBundle bundle)
        {
            try
            {
                string directory = Path.GetDirectoryName(CachePath);
                if (!Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                string json = JsonConvert.SerializeObject(bundle, Formatting.Indented);
                File.WriteAllText(CachePath, json, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                Console.WriteLine("[Default Settings Cache Save Error] " + ex.Message);
            }
        }

        private static bool IsValidBundle(DefaultSettingsBundle bundle)
        {
            if (bundle == null || bundle.SchemaVersion != SupportedSchemaVersion || bundle.ServerSettings == null)
            {
                return false;
            }

            return !string.IsNullOrWhiteSpace(bundle.ServerSettings.BaseUrl) &&
                   !string.IsNullOrWhiteSpace(bundle.ServerSettings.ModelName) &&
                   !string.IsNullOrWhiteSpace(bundle.ServerSettings.OcrApiUrl) &&
                   !string.IsNullOrWhiteSpace(bundle.ServerSettings.OcrModelName);
        }

        private static InvalidOperationException CreateLocalBundleUnavailableException(string webHubError, string localError)
        {
            string localMessage = FirstNonEmpty(
                localError,
                "Local default settings bundle is missing: " + LocalBundlePath);

            if (!string.IsNullOrWhiteSpace(webHubError))
            {
                return new InvalidOperationException(
                    "WebHub defaults could not be loaded (" + webHubError + "), and " + localMessage);
            }

            return new InvalidOperationException(localMessage);
        }

        private static string FirstNonEmpty(params string[] values)
        {
            foreach (string value in values)
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value.Trim();
                }
            }

            return null;
        }

        private static string NormalizeUrl(string value)
        {
            return (value ?? string.Empty).Trim().TrimEnd('/');
        }

        private sealed class DefaultSettingsBundleReadResult
        {
            public DefaultSettingsBundle Bundle { get; private set; }
            public string ErrorMessage { get; private set; }

            public static DefaultSettingsBundleReadResult Success(DefaultSettingsBundle bundle)
            {
                return new DefaultSettingsBundleReadResult { Bundle = bundle };
            }

            public static DefaultSettingsBundleReadResult Missing()
            {
                return new DefaultSettingsBundleReadResult();
            }

            public static DefaultSettingsBundleReadResult Failure(string message)
            {
                return new DefaultSettingsBundleReadResult { ErrorMessage = message };
            }
        }
    }
}
