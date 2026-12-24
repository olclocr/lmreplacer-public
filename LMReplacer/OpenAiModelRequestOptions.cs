using System;
using System.Collections.Generic;

namespace LMReplacer
{
    internal static class OpenAiModelRequestOptions
    {
        public static bool ResolveEnableThinking(bool? enableThinking)
        {
            // By default, if null, it counts as false for payload generation if needed,
            // but usually we just skip it or set it to false.
            return enableThinking ?? false;
        }

        public static void Apply(
            IDictionary<string, object> requestPayload,
            string modelName,
            string serviceProvider,
            bool? enableThinking)
        {
            if (requestPayload == null)
            {
                return;
            }

            requestPayload.Remove("chat_template_kwargs");
            requestPayload.Remove("reasoning_effort");

            string provider = ServerSettings.NormalizeServiceProvider(serviceProvider);
            if (string.Equals(provider, ServerSettings.ProviderGroq, StringComparison.OrdinalIgnoreCase))
            {
                ApplyGroqRequestOptions(requestPayload, modelName, enableThinking);
                return;
            }

            if (string.Equals(provider, ServerSettings.ProviderLmStudio, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            ApplyVllmRequestOptions(requestPayload, modelName, enableThinking);
        }

        private static void ApplyGroqRequestOptions(
            IDictionary<string, object> requestPayload,
            string modelName,
            bool? enableThinking)
        {
            if (IsGptOssModel(modelName))
            {
                requestPayload["reasoning_effort"] = GetGptOssReasoningEffort(enableThinking);
                return;
            }

            if (IsQwen36ReasoningModel(modelName))
            {
                requestPayload["reasoning_effort"] = GetQwenReasoningEffort(enableThinking);
            }
        }

        private static void ApplyVllmRequestOptions(
            IDictionary<string, object> requestPayload,
            string modelName,
            bool? enableThinking)
        {
            if (IsGptOssModel(modelName))
            {
                requestPayload["reasoning_effort"] = GetGptOssReasoningEffort(enableThinking);
                return;
            }

            if (IsQwen36ReasoningModel(modelName))
            {
                requestPayload["reasoning_effort"] = GetQwenReasoningEffort(enableThinking);
                return;
            }

            if (IsGemma4Model(modelName))
            {
                requestPayload["chat_template_kwargs"] = new { enable_thinking = ResolveEnableThinking(enableThinking) };
            }
        }

        private static string GetGptOssReasoningEffort(bool? enableThinking)
        {
            return ResolveEnableThinking(enableThinking) ? "high" : "low";
        }

        private static string GetQwenReasoningEffort(bool? enableThinking)
        {
            return ResolveEnableThinking(enableThinking) ? "default" : "none";
        }

        private static bool IsGptOssModel(string modelName)
        {
            string normalized = NormalizeModelName(modelName);
            return normalized.StartsWith("openai/gpt-oss-", StringComparison.OrdinalIgnoreCase) ||
                normalized.StartsWith("gpt-oss-", StringComparison.OrdinalIgnoreCase) ||
                normalized.IndexOf("/gpt-oss-", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsQwen36ReasoningModel(string modelName)
        {
            return NormalizeModelName(modelName)
                .IndexOf("qwen3.6-27b", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsGemma4Model(string modelName)
        {
            string normalized = NormalizeModelName(modelName);
            return normalized.IndexOf("gemma-4", StringComparison.OrdinalIgnoreCase) >= 0 ||
                normalized.IndexOf("gemma4", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string NormalizeModelName(string modelName)
        {
            return (modelName ?? string.Empty).Trim();
        }
    }
}
