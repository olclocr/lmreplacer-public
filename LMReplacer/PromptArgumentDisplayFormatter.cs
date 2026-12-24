using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace LMReplacer
{
    internal static class PromptArgumentDisplayFormatter
    {
        public static string NormalizeValue(string value)
        {
            return SttTextBoxLineEndingNormalizer.Normalize(value);
        }

        private static void AppendArgumentDisplaySection(StringBuilder sb, string argumentName, string value)
        {
            if (sb.Length > 0)
            {
                sb.AppendLine();
                sb.AppendLine();
                sb.AppendLine("---------------------------");
            }

            sb.Append("{");
            sb.Append(argumentName);
            sb.AppendLine("}");
            sb.AppendLine();
            sb.Append(NormalizeValue(value));
        }

        public static string Build(
            PromptItem prompt,
            string text,
            string ragContent,
            IDictionary<string, string> argumentValues = null)
        {
            StringBuilder sb = new StringBuilder();
            if (prompt != null)
            {
                if (PromptItem.UsesTextParameter(prompt))
                {
                    AppendArgumentDisplaySection(sb, "text", text);
                }

                if (PromptItem.UsesClipboardParameter(prompt))
                {
                    string clipboardValue;
                    if (TryGetArgumentValue(argumentValues, "clipboard", out clipboardValue))
                    {
                        AppendArgumentDisplaySection(sb, "clipboard", clipboardValue);
                    }
                }

                if (PromptItem.UsesReservedParameter(prompt, "pin") && TryGetArgumentValue(argumentValues, "pin", out string pinText))
                    AppendArgumentDisplaySection(sb, "pin", pinText);

                foreach (CaptureOverlayColor color in PromptItem.GetCaptureOverlayColors(prompt))
                {
                    string parameterName = CaptureOverlayColorCatalog.GetParameterName(color);
                    string value;
                    if (TryGetArgumentValue(argumentValues, parameterName, out value))
                    {
                        AppendArgumentDisplaySection(sb, parameterName, value);
                    }
                }

                if (PromptItem.UsesReservedParameter(prompt, "rag"))
                {
                    AppendArgumentDisplaySection(sb, "rag", ragContent);
                }

                foreach (string argumentName in PromptItem.GetEffectiveArguments(prompt))
                {
                    string value;
                    if (TryGetArgumentValue(argumentValues, argumentName, out value))
                    {
                        AppendArgumentDisplaySection(sb, argumentName, value);
                    }
                }
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(text))
                {
                    AppendArgumentDisplaySection(sb, "text", text);
                }
            }

            if (argumentValues != null)
            {
                foreach (KeyValuePair<string, string> pair in argumentValues)
                {
                    string argumentName = (pair.Key ?? string.Empty).Trim();
                    if (string.IsNullOrEmpty(argumentName) ||
                        string.Equals(argumentName, "full text", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (PromptItem.IsReservedParameterName(argumentName) &&
                        !PromptItem.IsCaptureOverlayParameterName(argumentName) &&
                        !string.Equals(argumentName, "rag", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (DisplayAlreadyContains(sb, argumentName))
                    {
                        continue;
                    }

                    AppendArgumentDisplaySection(sb, argumentName, pair.Value);
                }
            }

            return sb.ToString();
        }

        private static bool TryGetArgumentValue(IDictionary<string, string> values, string key, out string value)
        {
            value = string.Empty;
            if (values == null || string.IsNullOrWhiteSpace(key))
            {
                return false;
            }

            if (values.TryGetValue(key, out value))
            {
                return true;
            }

            KeyValuePair<string, string> matched = values.FirstOrDefault(pair =>
                string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(matched.Key))
            {
                value = matched.Value;
                return true;
            }

            return false;
        }

        private static bool DisplayAlreadyContains(StringBuilder sb, string argumentName)
        {
            string marker = "{" + argumentName + "}";
            return sb.ToString().IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
