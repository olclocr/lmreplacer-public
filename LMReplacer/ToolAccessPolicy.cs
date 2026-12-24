using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace LMReplacer
{
    internal static class ToolAccessPolicy
    {
        public static List<string> CaptureAllowedToolNames(
            bool useSystemTools,
            PromptItem prompt,
            IEnumerable<ToolItem> availableTools)
        {
            if (PromptItem.IsToolUseDisabled(prompt))
            {
                return new List<string>();
            }

            return CaptureAllowedToolNames(
                useSystemTools,
                prompt == null ? null : prompt.Tools,
                availableTools);
        }

        public static List<string> CaptureAllowedToolNames(
            bool useSystemTools,
            IEnumerable<string> configuredToolNames,
            IEnumerable<ToolItem> availableTools)
        {
            if (!useSystemTools)
            {
                return new List<string>();
            }

            List<string> configuredNames = NormalizeNames(configuredToolNames);
            if (configuredNames.Count > 0)
            {
                var configuredSet = new HashSet<string>(
                    configuredNames,
                    StringComparer.OrdinalIgnoreCase);
                return NormalizeNames(
                    (availableTools ?? Enumerable.Empty<ToolItem>())
                        .Where(tool =>
                            tool != null &&
                            tool.IsActive &&
                            !string.IsNullOrWhiteSpace(tool.Name) &&
                            ToolDefinitionValidator
                                .ValidateDefinition(tool)
                                .IsValid &&
                            configuredSet.Contains(tool.Name))
                        .Select(tool => tool.Name));
            }

            return NormalizeNames(
                (availableTools ?? Enumerable.Empty<ToolItem>())
                    .Where(tool => tool != null && tool.IsActive)
                    .Select(tool => tool.Name));
        }

        public static List<ToolItem> ResolveAllowedTools(
            bool useSystemTools,
            bool hasPolicySnapshot,
            IEnumerable<string> allowedToolNames,
            IEnumerable<ToolItem> availableTools)
        {
            if (!useSystemTools || !hasPolicySnapshot)
            {
                return new List<ToolItem>();
            }

            var allowedNames = new HashSet<string>(
                NormalizeNames(allowedToolNames),
                StringComparer.OrdinalIgnoreCase);
            if (allowedNames.Count == 0)
            {
                return new List<ToolItem>();
            }

            return (availableTools ?? Enumerable.Empty<ToolItem>())
                .Where(tool =>
                    tool != null &&
                    tool.IsActive &&
                    !string.IsNullOrWhiteSpace(tool.Name) &&
                    ToolDefinitionValidator
                        .ValidateDefinition(tool)
                        .IsValid &&
                    allowedNames.Contains(tool.Name))
                .ToList();
        }

        private static List<string> NormalizeNames(IEnumerable<string> names)
        {
            var normalized = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in names ?? Enumerable.Empty<string>())
            {
                string trimmed = (name ?? string.Empty).Trim();
                if (trimmed.Length > 0 && seen.Add(trimmed))
                {
                    normalized.Add(trimmed);
                }
            }

            return normalized;
        }
    }

    internal sealed class ResultChatToolPolicySnapshot
    {
        private readonly HashSet<string> _allowedToolNames;

        private ResultChatToolPolicySnapshot(
            bool isCaptured,
            IEnumerable<string> allowedToolNames)
        {
            IsCaptured = isCaptured;
            _allowedToolNames = new HashSet<string>(
                allowedToolNames ?? Enumerable.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);
        }

        public bool IsCaptured { get; }

        public static ResultChatToolPolicySnapshot FromHistory(HistoryItem seed)
        {
            if (seed == null)
            {
                return new ResultChatToolPolicySnapshot(false, null);
            }

            if (seed.ExecutedPrompt_ToolPolicyCaptured)
            {
                return new ResultChatToolPolicySnapshot(
                    true,
                    seed.ExecutedPrompt_AllowedTools);
            }

            List<string> restoredNames;
            if (TryRestoreFromTranscript(seed.FullTranscript, out restoredNames))
            {
                return new ResultChatToolPolicySnapshot(true, restoredNames);
            }

            return new ResultChatToolPolicySnapshot(false, null);
        }

        public List<ToolItem> Resolve(
            bool useSystemTools,
            IEnumerable<ToolItem> availableTools)
        {
            return ToolAccessPolicy.ResolveAllowedTools(
                useSystemTools,
                IsCaptured,
                _allowedToolNames,
                availableTools);
        }

        private static bool TryRestoreFromTranscript(
            string transcript,
            out List<string> allowedToolNames)
        {
            allowedToolNames = new List<string>();
            if (string.IsNullOrWhiteSpace(transcript))
            {
                return false;
            }

            try
            {
                string requestJson;
                string responseJson;
                if (!ResultChatTranscriptParser.TryExtractJson(
                    transcript,
                    out requestJson,
                    out responseJson))
                {
                    return false;
                }

                var requestPayload = JObject.Parse(requestJson);
                var tools = requestPayload["tools"] as JArray;
                if (tools != null)
                {
                    allowedToolNames = tools
                        .Select(token => (string)token["function"]?["name"])
                        .Where(name => !string.IsNullOrWhiteSpace(name))
                        .ToList();
                }

                return true;
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog(
                    "Result Chat Tool Policy Restore Error",
                    ex.Message);
                return false;
            }
        }
    }

    internal static class ResultChatTranscriptParser
    {
        public static bool TryExtractJson(
            string transcript,
            out string requestJson,
            out string responseJson)
        {
            requestJson = null;
            responseJson = null;

            int requestMarker = transcript.IndexOf(
                ">>> [HISTORY REQUEST] >>>",
                StringComparison.Ordinal);
            if (requestMarker < 0)
            {
                requestMarker = transcript.IndexOf(
                    ">>> [REQUEST] >>>",
                    StringComparison.Ordinal);
            }

            if (requestMarker < 0)
            {
                return false;
            }

            int jsonStart = transcript.IndexOf('{', requestMarker);
            int responseMarker = transcript.IndexOf(
                "<<< [RESPONSE] <<<",
                jsonStart,
                StringComparison.Ordinal);
            if (jsonStart < 0 || responseMarker <= jsonStart)
            {
                return false;
            }

            requestJson = transcript
                .Substring(jsonStart, responseMarker - jsonStart)
                .Trim();

            int responseStart = transcript.IndexOf('{', responseMarker);
            if (responseStart >= 0)
            {
                responseJson = transcript.Substring(responseStart).Trim();
            }

            return !string.IsNullOrWhiteSpace(requestJson);
        }
    }
}
