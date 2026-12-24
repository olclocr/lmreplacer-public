using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;

namespace LMReplacer
{
    internal static class FollowingActionSelectionProtocol
    {
        public static string BuildFollowingActionSelectionPreviewPrompt(PromptItem item, string selectedTextPlaceholder = null, string resultTextPlaceholder = null)
        {
            return BuildFollowingActionSelectionPrompt(
                item,
                selectedTextPlaceholder ?? "{text 실행 시 선택 텍스트 또는 빈 값}",
                resultTextPlaceholder ?? "{main 프롬프트 실행 결과}",
                GetAvailableFollowingActionPresets(item));
        }

        public static List<FollowingActionPreset> GetAvailableFollowingActionPresets(PromptItem item)
        {
            return item?.FollowingActionPresets?
                .Where(preset => preset != null && !string.IsNullOrWhiteSpace(preset.Name))
                .ToList() ?? new List<FollowingActionPreset>();
        }

        public static string BuildFollowingActionSelectionPrompt(PromptItem item, string selectedText, string resultText, List<FollowingActionPreset> presets)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("[TASK]");
            sb.AppendLine("Choose exactly one following action preset after reviewing the input text and the main LLM output.");
            sb.AppendLine("You must call the select_following_action tool. Do not answer in natural language.");
            sb.AppendLine();
            sb.AppendLine("[PROMPT]");
            sb.AppendLine(item?.Title ?? "(untitled)");
            sb.AppendLine();
            sb.AppendLine("[INPUT_TEXT]");
            sb.AppendLine(TruncateForSelectionPrompt(selectedText));
            sb.AppendLine();
            sb.AppendLine("[MAIN_LLM_OUTPUT]");
            sb.AppendLine(TruncateForSelectionPrompt(resultText));
            sb.AppendLine();
            sb.AppendLine("[AVAILABLE_PRESETS]");
            for (int i = 0; i < presets.Count; i++)
            {
                FollowingActionPreset preset = presets[i];
                sb.AppendLine($"preset_id: {i + 1}");
                sb.AppendLine($"name: {preset.Name}");
                sb.AppendLine($"selection_criteria: {preset.Description}");
                sb.AppendLine();
            }
            return sb.ToString();
        }

        private static string TruncateForSelectionPrompt(string value)
        {
            const int limit = 8000;
            if (string.IsNullOrEmpty(value) || value.Length <= limit)
            {
                return value ?? string.Empty;
            }

            return value.Substring(0, limit) + "\n...[truncated]";
        }

        public static object BuildFollowingActionSelectionTool(int presetCount)
        {
            var enumValues = Enumerable.Range(1, presetCount).Cast<object>().ToArray();
            var parameters = new
            {
                type = "object",
                properties = new
                {
                    preset_id = new
                    {
                        type = "integer",
                        @enum = enumValues,
                        description = "The number of the selected following action preset."
                    }
                },
                required = new[] { "preset_id" },
                additionalProperties = false
            };

            return new
            {
                type = "function",
                function = new
                {
                    name = "select_following_action",
                    description = "Select one following action preset by number.",
                    parameters
                }
            };
        }

        public static bool TryReadFollowingActionPresetNumber(string arguments, out int presetNumber)
        {
            presetNumber = 0;
            if (string.IsNullOrWhiteSpace(arguments))
            {
                return false;
            }

            try
            {
                string trimmed = arguments.Trim();
                JObject obj = JObject.Parse(trimmed);
                JToken token = obj["preset_id"] ?? obj["preset_number"] ?? obj["presetIndex"] ?? obj["preset"];
                return token != null && int.TryParse(token.ToString(), out presetNumber);
            }
            catch
            {
                return false;
            }
        }
    }
}
