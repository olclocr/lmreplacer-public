using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace LMReplacer
{
    public class PromptItem
    {
        public const string DefaultPrompt =
            "[치환자 안내: 참고 후 저장 전에 삭제하세요.]\r\n" +
            "{text} 드래그 선택 상태인 텍스트\r\n" +
            "{clipboard} 클립보드 텍스트 또는 이미지 OCR 결과\r\n" +
            "{pin} pin으로 지정한 텍스트박스의 현재 전체 내용\r\n" +
            "{red} capture box: red 영역의 텍스트\r\n" +
            "{green} capture box: green 영역의 텍스트\r\n" +
            "{blue} capture box: blue 영역의 텍스트\r\n" +
            "{rag} RAG로 등록한 텍스트\r\n" +
            "기타 중괄호를 이용하여 추가 치환자를 설정할 수 있습니다.\r\n" +
            "\r\n" +
            "[Task]\r\n" +
            "Run the task on the **Source Text**.\r\n" +
            "\r\n" +
            "[Rule]\r\n" +
            "The final output must be written using the **Output Format**.\r\n" +
            "\r\n" +
            "[Source Text]\r\n" +
            "{text}\r\n" +
            "\r\n" +
            "[Output Format]\r\n" +
            "<|FINAL|>\r\n" +
            "<|/FINAL|>";

        
        public Guid Id { get; set; }
        public string Title { get; set; }
        public string Prompt { get; set; }
        public Keys Hotkey { get; set; }
        public uint HotkeyModifiers { get; set; } // [New] Store Ctrl, Shift, Alt modifiers
        public bool IsAutoTarget { get; set; }
        public string Description { get; set; }
        public string ExampleInput { get; set; }
         
        public string RagContent { get; set; }

        
        // [New] Sharing Features
        public bool IsShared { get; set; } = false;
        public string CreatorId { get; set; } = "";
        public string ParentPromptId { get; set; } = null;
        public string Department { get; set; } = "일반";
        public Guid? SystemPromptId { get; set; }
        public string SystemPrompt { get; set; } = ""; // [New] Store system prompt used at sharing time
        public DateTime CreatedDate { get; set; } = DateTime.Now;

        
        public System.Collections.Generic.List<string> Arguments { get; set; } = new System.Collections.Generic.List<string>();

        
        public System.Collections.Generic.List<string> Keywords { get; set; } = new System.Collections.Generic.List<string>();

        
        public PromptActionType ActionType { get; set; } = PromptActionType.Replace;

        
        public string ReasoningEffort { get; set; } = null;
        public bool? EnableThinking { get; set; } = null;

        public double Temperature { get; set; } = 0.1;
        public bool ToolNone { get; set; } = true;
        public System.Collections.Generic.List<string> Tools { get; set; } = new System.Collections.Generic.List<string>();
        public decimal PostActionDelaySeconds { get; set; } = 0m;
        public Keys PostActionHotkey { get; set; } = Keys.None;
        public uint PostActionHotkeyModifiers { get; set; } = 0;
        public System.Collections.Generic.List<FollowingActionPreset> FollowingActionPresets { get; set; } = new System.Collections.Generic.List<FollowingActionPreset>();
        public bool UseAiFollowingAction { get; set; } = false;
        public Guid? SelectedFollowingActionPresetId { get; set; } = null;

        public PromptItem()
        {
            Id = Guid.NewGuid();
            Title = "";
            Prompt = DefaultPrompt;
            Hotkey = Keys.None;
            HotkeyModifiers = 0;
            IsAutoTarget = false; 
            Description = "";
            ExampleInput = "";
            RagContent = null; 
            Arguments = new System.Collections.Generic.List<string>();
            Keywords = new System.Collections.Generic.List<string>();
            ActionType = PromptActionType.Replace;
            ReasoningEffort = null;
            EnableThinking = null;
            Temperature = 0.1;
            SystemPrompt = "";
            ToolNone = true;
            Tools = new System.Collections.Generic.List<string>();
            PostActionDelaySeconds = 0m;
            PostActionHotkey = Keys.None;
            PostActionHotkeyModifiers = 0;
            FollowingActionPresets = new System.Collections.Generic.List<FollowingActionPreset>();
            UseAiFollowingAction = false;
            SelectedFollowingActionPresetId = null;
        }

        public override string ToString()
        {
            if (!string.IsNullOrEmpty(RagContent))
            {
                return $"(RAG) {Title}";
            }
            return Title;
        }

        /// <summary>
        /// [Robust Detection] Detects parameters in the prompt using balanced brace logic.
        /// Ignores nested braces (e.g. {{...}}) and multiline blocks.
        /// </summary>
        public static System.Collections.Generic.List<string> DetectParameters(string input)
        {
            var detected = new System.Collections.Generic.List<string>();
            if (string.IsNullOrEmpty(input)) return detected;

            int length = input.Length;
            for (int i = 0; i < length; i++)
            {
                if (input[i] == '{')
                {
                    int start = i;
                    int balance = 1;
                    int j = i + 1;
                    bool innerBraceFound = false;
                    bool newlineFound = false;

                    while (j < length && balance > 0)
                    {
                        if (input[j] == '{')
                        {
                            balance++;
                            innerBraceFound = true;
                        }
                        else if (input[j] == '}')
                        {
                            balance--;
                        }
                        else if (input[j] == '\n' || input[j] == '\r')
                        {
                            newlineFound = true;
                        }
                        j++;
                    }

                    if (balance == 0)
                    {
                        // Found a balanced block content
                        string innerContent = input.Substring(start + 1, j - start - 2);

                        // Rule: Only non-nested, single-line blocks are considered parameters
                        if (!innerBraceFound && !newlineFound && innerContent.Length > 0)
                        {
                            string trimmed = innerContent.Trim();
                            if (!IsReservedParameterName(trimmed))
                            {
                                if (!detected.Contains(trimmed))
                                {
                                    detected.Add(trimmed);
                                }
                            }
                        }
                        i = j - 1; // Skip the parsed block
                    }
                }
            }
            return detected;
        }

        public static System.Collections.Generic.List<string> GetEffectiveArguments(PromptItem item)
        {
            var effective = new System.Collections.Generic.List<string>();
            if (item == null)
            {
                return effective;
            }

            if (item.Arguments != null)
            {
                foreach (string argument in item.Arguments)
                {
                    string trimmed = (argument ?? string.Empty).Trim();
                    if (!IsReservedParameterName(trimmed) && !effective.Contains(trimmed))
                    {
                        effective.Add(trimmed);
                    }
                }
            }

            foreach (string detected in DetectParameters(item.Prompt))
            {
                if (!IsReservedParameterName(detected) && !effective.Contains(detected))
                {
                    effective.Add(detected);
                }
            }

            return effective;
        }

        public static bool IsReservedParameterName(string parameterName)
        {
            string trimmed = (parameterName ?? string.Empty).Trim();
            return string.IsNullOrEmpty(trimmed)
                || string.Equals(trimmed, "text", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "clipboard", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "pin", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, "speech", StringComparison.OrdinalIgnoreCase)
                || IsCaptureOverlayParameterName(trimmed)
                || string.Equals(trimmed, "rag", StringComparison.OrdinalIgnoreCase);
        }

        public static bool UsesReservedParameter(PromptItem item, string parameterName)
        {
            if (item == null || string.IsNullOrWhiteSpace(parameterName))
            {
                return false;
            }

            if (ContainsParameter(item.Prompt, parameterName))
            {
                return true;
            }

            if (item.Arguments == null)
            {
                return false;
            }

            return item.Arguments.Any(argument =>
                string.Equals((argument ?? string.Empty).Trim(), parameterName, StringComparison.OrdinalIgnoreCase));
        }

        public static bool UsesTextParameter(PromptItem item)
        {
            return UsesReservedParameter(item, "text");
        }

        public static bool UsesClipboardParameter(PromptItem item)
        {
            return UsesReservedParameter(item, "clipboard");
        }

        public static bool UsesSpeechParameter(PromptItem item)
        {
            return UsesReservedParameter(item, "speech");
        }

        public static bool IsToolUseDisabled(PromptItem item)
        {
            return item == null || item.ToolNone;
        }

        internal static List<CaptureOverlayColor> GetCaptureOverlayColors(PromptItem item)
        {
            List<CaptureOverlayColor> colors = new List<CaptureOverlayColor>();
            if (item == null)
            {
                return colors;
            }

            foreach (CaptureOverlayColor color in CaptureOverlayColorCatalog.All)
            {
                if (UsesReservedParameter(item, CaptureOverlayColorCatalog.GetParameterName(color)))
                {
                    colors.Add(color);
                }
            }

            return colors;
        }

        internal static bool IsCaptureOverlayParameterName(string parameterName)
        {
            string trimmed = (parameterName ?? string.Empty).Trim();
            foreach (CaptureOverlayColor color in CaptureOverlayColorCatalog.All)
            {
                if (string.Equals(trimmed, CaptureOverlayColorCatalog.GetParameterName(color), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        public static string ReplaceReservedParameters(
            string prompt,
            string text,
            string fullText,
            string ragContent,
            IDictionary<string, string> reservedValues = null)
        {
            return RenderPrompt(prompt, text, fullText, ragContent, reservedValues, null);
        }

        public static string RenderPrompt(
            string prompt,
            string text,
            string fullText,
            string ragContent,
            IDictionary<string, string> reservedValues,
            IDictionary<string, string> arguments)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["text"] = text,
                ["rag"] = ragContent
            };
            foreach (string name in new[] { "clipboard", "speech", "pin" })
            {
                TryGetReservedValue(reservedValues, name, out string value);
                values[name] = value;
            }
            foreach (CaptureOverlayColor color in CaptureOverlayColorCatalog.All)
            {
                string name = CaptureOverlayColorCatalog.GetParameterName(color);
                if (TryGetReservedValue(reservedValues, name, out string value))
                    values[name] = value;
            }
            if (arguments != null)
            {
                foreach (var argument in arguments)
                    if (!IsReservedParameterName(argument.Key)) values[argument.Key] = argument.Value;
            }

            // Evaluate the template once so braces in captured text remain literal content.
            string pattern = "\\{\\s*(?<parameter>" + string.Join("|", values.Keys.Select(Regex.Escape)) + ")\\s*\\}";
            return Regex.Replace(prompt ?? string.Empty, pattern,
                match => values[match.Groups["parameter"].Value] ?? string.Empty,
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        private static bool TryGetReservedValue(IDictionary<string, string> reservedValues, string parameterName, out string value)
        {
            value = string.Empty;
            if (reservedValues == null || string.IsNullOrWhiteSpace(parameterName))
            {
                return false;
            }

            if (reservedValues.TryGetValue(parameterName, out value))
            {
                value = value ?? string.Empty;
                return true;
            }

            KeyValuePair<string, string> matched = reservedValues.FirstOrDefault(pair =>
                string.Equals(pair.Key, parameterName, StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrEmpty(matched.Key))
            {
                return false;
            }

            value = matched.Value ?? string.Empty;
            return true;
        }

        private static bool ContainsParameter(string prompt, string parameterName)
        {
            string pattern = "\\{\\s*" + Regex.Escape(parameterName) + "\\s*\\}";
            return Regex.IsMatch(prompt ?? string.Empty, pattern, RegexOptions.IgnoreCase);
        }

        public static string ReplaceParameter(string prompt, string parameterName, string value)
        {
            string pattern = "\\{\\s*" + Regex.Escape(parameterName) + "\\s*\\}";
            return Regex.Replace(prompt ?? string.Empty, pattern, _ => value ?? string.Empty, RegexOptions.IgnoreCase);
        }
    }

    public enum PromptActionType
    {
        Replace = 0,
        AppendSpace = 1,
        AppendNewline = 2,
        Clipboard = 3,
        None = 4
    }

    public static class PromptActionTypeBehavior
    {
        public static bool AppliesToTarget(PromptActionType actionType)
        {
            return actionType == PromptActionType.Replace ||
                actionType == PromptActionType.AppendSpace ||
                actionType == PromptActionType.AppendNewline;
        }

        public static bool WritesToClipboard(PromptActionType actionType)
        {
            return actionType == PromptActionType.Clipboard;
        }

        public static bool SuppressesTextApplication(PromptActionType actionType)
        {
            return actionType == PromptActionType.None;
        }

        public static string ToCompatibleString(PromptActionType actionType)
        {
            return actionType == PromptActionType.None
                ? "NoAction"
                : actionType.ToString();
        }

        public static bool TryParseCompatibleString(string value, out PromptActionType actionType)
        {
            string normalized = (value ?? string.Empty).Trim();
            if (string.Equals(normalized, "None", StringComparison.OrdinalIgnoreCase))
            {
                actionType = PromptActionType.Clipboard;
                return true;
            }

            if (string.Equals(normalized, "NoAction", StringComparison.OrdinalIgnoreCase))
            {
                actionType = PromptActionType.None;
                return true;
            }

            PromptActionType parsed;
            if (Enum.TryParse(normalized, true, out parsed) && Enum.IsDefined(typeof(PromptActionType), parsed))
            {
                actionType = parsed;
                return true;
            }

            actionType = PromptActionType.Replace;
            return false;
        }
    }

    public class FollowingActionPreset
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public PromptActionType ActionType { get; set; } = PromptActionType.Replace;
        public bool PopupSkip { get; set; }
        public decimal PostActionDelaySeconds { get; set; } = 0m;
        public Keys PostActionHotkey { get; set; } = Keys.None;
        public uint PostActionHotkeyModifiers { get; set; } = 0;

        public override string ToString()
        {
            return string.IsNullOrWhiteSpace(Name) ? "(이름 없음)" : Name;
        }
    }

    public class FollowingActionSelectionResult
    {
        public bool Succeeded { get; set; }
        public int PresetNumber { get; set; }
        public FollowingActionPreset Preset { get; set; }
        public string Error { get; set; }
        public string RawArguments { get; set; }
    }

    public class FollowingActionExecutionPlan
    {
        public string SelectionMode { get; set; } = "기본 설정";
        public string PresetName { get; set; } = "";
        public string PresetDescription { get; set; } = "";
        public PromptActionType ActionType { get; set; } = PromptActionType.Replace;
        public bool PopupSkip { get; set; }
        public decimal PostActionDelaySeconds { get; set; } = 0m;
        public Keys PostActionHotkey { get; set; } = Keys.None;
        public uint PostActionHotkeyModifiers { get; set; } = 0;
        public bool PostActionExecuted { get; set; }
        public string SelectionError { get; set; } = "";

        public static FollowingActionExecutionPlan FromPromptDefaults(PromptItem item)
        {
            if (item == null)
            {
                return new FollowingActionExecutionPlan { ActionType = PromptActionType.None };
            }

            return new FollowingActionExecutionPlan
            {
                SelectionMode = "기본 설정",
                ActionType = item.ActionType,
                PostActionDelaySeconds = item.PostActionDelaySeconds,
                PostActionHotkey = item.PostActionHotkey,
                PostActionHotkeyModifiers = item.PostActionHotkeyModifiers
            };
        }

        public static FollowingActionExecutionPlan None(string selectionMode = "none", string selectionError = null)
        {
            return new FollowingActionExecutionPlan
            {
                SelectionMode = selectionMode ?? "none",
                ActionType = PromptActionType.None,
                SelectionError = selectionError ?? ""
            };
        }

        public static FollowingActionExecutionPlan FromPreset(FollowingActionPreset preset, bool aiSelected, string selectionError = null)
        {
            if (preset == null)
            {
                return new FollowingActionExecutionPlan
                {
                    SelectionMode = aiSelected ? "AI 선택" : "수동 선택",
                    ActionType = PromptActionType.None,
                    SelectionError = selectionError ?? ""
                };
            }

            return new FollowingActionExecutionPlan
            {
                SelectionMode = aiSelected ? "AI 선택" : "수동 선택",
                PresetName = preset.Name ?? "",
                PresetDescription = preset.Description ?? "",
                PopupSkip = preset.PopupSkip,
                ActionType = preset.ActionType,
                PostActionDelaySeconds = preset.PostActionDelaySeconds,
                PostActionHotkey = preset.PostActionHotkey,
                PostActionHotkeyModifiers = preset.PostActionHotkeyModifiers,
                SelectionError = selectionError ?? ""
            };
        }

        public void ApplyToHistory(HistoryItem historyItem)
        {
            if (historyItem == null)
            {
                return;
            }

            historyItem.FollowingActionPopupSkip = PopupSkip;
            historyItem.FollowingActionSelectionMode = SelectionMode ?? "";
            historyItem.FollowingActionPresetName = PresetName ?? "";
            historyItem.FollowingActionDescription = PresetDescription ?? "";
            historyItem.FollowingActionActionType = PromptActionTypeBehavior.ToCompatibleString(ActionType);
            historyItem.FollowingActionShortcut = FormatShortcut(PostActionHotkey, PostActionHotkeyModifiers);
            historyItem.FollowingActionDelaySeconds = PostActionDelaySeconds;
            historyItem.FollowingActionPostActionExecuted = PostActionExecuted;
            historyItem.FollowingActionSelectionError = SelectionError ?? "";
        }

        public string BuildSummary()
        {
            string preset = string.IsNullOrWhiteSpace(PresetName) ? "프리셋 없음" : PresetName;
            string shortcut = FormatShortcut(PostActionHotkey, PostActionHotkeyModifiers);
            string shortcutStatus = PostActionExecuted ? "후속 단축키 실행됨" : "후속 단축키 실행 안 됨";
            string errorSuffix = string.IsNullOrWhiteSpace(SelectionError) ? "" : $" | 선택 오류: {SelectionError}";
            return $"{SelectionMode} | {preset} | {{text}}처리: {FormatActionType(ActionType)} | {shortcutStatus} | 단축키: {shortcut} | 지연시간: {PostActionDelaySeconds:0.0}s{errorSuffix}";
        }

        public static string FormatActionType(PromptActionType actionType)
        {
            switch (actionType)
            {
                case PromptActionType.Replace: return "기존 {text} 교체";
                case PromptActionType.AppendSpace: return "칸 띄우고 추가";
                case PromptActionType.AppendNewline: return "줄 바꾸고 추가";
                case PromptActionType.Clipboard: return "clipboard";
                case PromptActionType.None: return "none";
                default: return actionType.ToString();
            }
        }

        public static string FormatShortcut(Keys key, uint modifiers)
        {
            if (key == Keys.None)
            {
                return "단축키 없음";
            }

            var sb = new System.Text.StringBuilder();
            if ((modifiers & (uint)GlobalHotkey.MOD_CONTROL) != 0) sb.Append("Ctrl + ");
            if ((modifiers & (uint)GlobalHotkey.MOD_SHIFT) != 0) sb.Append("Shift + ");
            if ((modifiers & (uint)GlobalHotkey.MOD_ALT) != 0) sb.Append("Alt + ");
            sb.Append(key);
            return sb.ToString();
        }
    }
}
