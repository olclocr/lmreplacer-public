using System;
using System.Windows.Forms;

namespace LMReplacer
{
    public class ServerSettings
    {
        public const string ProviderVllm = "vllm";
        public const string ProviderGroq = "groq";
        public const string ProviderLmStudio = "lm studio";

        private string _serviceProvider = ProviderVllm;

        public ServerSettings() : this(initializeDefaults: true)
        {
        }

        internal ServerSettings(bool initializeDefaults)
        {
        }

        public string BaseUrl { get; set; }
        public string ModelName { get; set; }
        public string ServiceProvider
        {
            get { return NormalizeServiceProvider(_serviceProvider); }
            set { _serviceProvider = NormalizeServiceProvider(value); }
        }
        public string ApiKey { get; set; }
        public string BaseSystemPrompt { get; set; }
        public System.Collections.Generic.List<SystemPromptPreset> SystemPrompts { get; set; } = new System.Collections.Generic.List<SystemPromptPreset>();
        public string ExtractionRegex { get; set; }
        public string RemovalRegex { get; set; }
        public string OcrApiUrl { get; set; }
        public string OcrModelName { get; set; }
        public string OcrApiKey { get; set; }
        public string OcrSystemPrompt { get; set; }

        public bool LogPayloads { get; set; }
        public PromptActionType OcrActionType { get; set; }

        public Keys SttHotkey { get; set; }
        public uint SttModifiers { get; set; }
        public Keys AutoRunHotkey { get; set; }
        public uint AutoRunModifiers { get; set; }
        public Keys OcrRedHotkey { get; set; }
        public uint OcrRedModifiers { get; set; }
        public Keys OcrGreenHotkey { get; set; }
        public uint OcrGreenModifiers { get; set; }
        public Keys OcrBlueHotkey { get; set; }
        public uint OcrBlueModifiers { get; set; }
        public Keys OcrRoiHotkey { get; set; }
        public uint OcrRoiModifiers { get; set; }

        public string UserId { get; set; }
        public string PromptHubUrl { get; set; }

        public bool UseSystemTools { get; set; }

        public double Temperature { get; set; }
        public bool UseModelDefaultTemperature { get; set; }

        public static string NormalizeServiceProvider(string value)
        {
            string normalized = (value ?? string.Empty).Trim().ToLowerInvariant();
            normalized = normalized.Replace("_", " ").Replace("-", " ");
            normalized = string.Join(" ", normalized.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));

            if (string.Equals(normalized, "groq", StringComparison.OrdinalIgnoreCase))
            {
                return ProviderGroq;
            }

            if (string.Equals(normalized, "lmstudio", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, "lm studio", StringComparison.OrdinalIgnoreCase))
            {
                return ProviderLmStudio;
            }

            return ProviderVllm;
        }
    }
}
