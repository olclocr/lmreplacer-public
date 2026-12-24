using System;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace LMReplacer
{
    internal static class PromptHistoryDisplayFormatter
    {
        public static string FormatConfiguration(HistoryItem item)
        {
            string tempStr = item.Temperature.HasValue ? item.Temperature.Value.ToString("F1") : "Default";
            string thinkingStr = FormatEnableThinking(item.EnableThinking);
            return $"{thinkingStr} | temperature: {tempStr}";
        }

        public static string FormatMetrics(HistoryItem item)
        {
            double timeSec = item.TotalExecutionTimeMs / 1000.0;
            return $"{item.UsedModel ?? "N/A"} | {timeSec:F2}s | {item.TotalTokens} tokens (P:{item.PromptTokens}, C:{item.CompletionTokens})";
        }

        public static string BuildDetails(HistoryItem item)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("=== System Prompt ===");
            sb.AppendLine(string.IsNullOrWhiteSpace(item.SystemPrompt) ? "(blank)" : item.SystemPrompt);
            sb.AppendLine();
            sb.AppendLine("=== Thinking Content ===");
            sb.AppendLine(string.IsNullOrWhiteSpace(item.ExecutedPrompt_ReasoningContent) ? "(none)" : item.ExecutedPrompt_ReasoningContent);
            sb.AppendLine();
            sb.AppendLine();
            sb.AppendLine("=== Tool Execution History ===");
            AppendToolExecutionHistory(sb, item.ToolExecutionHistory);

            return sb.ToString();
        }

        private static void AppendToolExecutionHistory(StringBuilder sb, IList<ToolExecutionRecord> toolHistory)
        {
            if (toolHistory == null || toolHistory.Count == 0)
            {
                sb.AppendLine("(none)");
                return;
            }

            for (int i = 0; i < toolHistory.Count; i++)
            {
                ToolExecutionRecord record = toolHistory[i];
                if (i > 0)
                {
                    sb.AppendLine();
                }

                string toolName = string.IsNullOrWhiteSpace(record?.ToolName)
                    ? "(unknown)"
                    : record.ToolName.Trim();
                sb.AppendLine($"[{i + 1}] Tool: {toolName}");
                if (record != null && record.Timestamp != default(DateTime))
                {
                    sb.AppendLine($"Time: {record.Timestamp:yyyy-MM-dd HH:mm:ss}");
                }

                sb.AppendLine("Arguments:");
                sb.AppendLine(FormatToolLogValue(record?.Arguments));
                sb.AppendLine("Result:");
                sb.AppendLine(FormatToolLogValue(record?.Result));
            }
        }

        private static string FormatToolLogValue(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return "(blank)";
            }

            string normalized = PromptArgumentDisplayFormatter.NormalizeValue(value.Trim());
            try
            {
                return PromptArgumentDisplayFormatter.NormalizeValue(JToken.Parse(normalized).ToString(Formatting.Indented));
            }
            catch (JsonReaderException)
            {
                return normalized;
            }
        }

        public static string BuildFollowingAction(HistoryItem item)
        {
            if (item == null ||
                string.IsNullOrWhiteSpace(item.FollowingActionSelectionMode) ||
                string.IsNullOrWhiteSpace(item.FollowingActionPresetName))
            {
                return string.Empty;
            }

            string mode = string.Equals(item.FollowingActionSelectionMode, "AI 선택", StringComparison.OrdinalIgnoreCase)
                ? "자동"
                : "수동";
            string actionType = FormatFollowingActionType(item.FollowingActionActionType);
            string shortcut = string.IsNullOrWhiteSpace(item.FollowingActionShortcut)
                ? "단축키 없음"
                : item.FollowingActionShortcut;
            string shortcutStatus = item.FollowingActionPostActionExecuted
                ? "후속 단축키 실행됨"
                : "후속 단축키 실행 안 됨";

            return string.Join(Environment.NewLine, new[]
            {
                $"후속 액션 실행됨: `{item.FollowingActionPresetName}` ({mode})",
                $"{{text}}처리: {actionType}",
                $"{shortcutStatus} | 단축키: {shortcut} | 지연시간: {item.FollowingActionDelaySeconds:0.0}s"
            });
        }

        private static string FormatFollowingActionType(string actionType)
        {
            PromptActionType parsedActionType;
            if (PromptActionTypeBehavior.TryParseCompatibleString(actionType, out parsedActionType))
            {
                return FollowingActionExecutionPlan.FormatActionType(parsedActionType);
            }

            return string.IsNullOrWhiteSpace(actionType)
                ? FollowingActionExecutionPlan.FormatActionType(PromptActionType.None)
                : actionType;
        }

        private static string FormatEnableThinking(bool? enableThinking)
        {
            return enableThinking.HasValue
                ? $"enable_thinking = {enableThinking.Value}"
                : "enable_thinking = (default)";
        }
    }
}
