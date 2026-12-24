using System;
using System.Collections.Generic;

namespace LMReplacer
{
    internal static class PromptExecutionContextHelpers
    {
        public static string GetValidationMessage(PromptItem promptItem, ActionExecutionContext context, string missingTextMessage)
        {
            if (promptItem == null) return "No prompt was selected.";
            if (context == null) return "There is no text to process.";
            if (PromptItem.UsesTextParameter(promptItem) && string.IsNullOrWhiteSpace(context.TextParameter)) return missingTextMessage;

            foreach (CaptureOverlayColor color in PromptItem.GetCaptureOverlayColors(promptItem))
            {
                string parameterName = CaptureOverlayColorCatalog.GetParameterName(color);
                string value;
                if (context.OverlayTexts == null || !context.OverlayTexts.TryGetValue(parameterName, out value) || string.IsNullOrWhiteSpace(value))
                {
                    return "Capture " + parameterName + " overlay text first.";
                }
            }

            return string.Empty;
        }

        public static IDictionary<string, string> BuildPresetArguments(ActionExecutionContext context)
        {
            if (context == null) return null;
            Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (context.OverlayTexts != null)
            {
                foreach (KeyValuePair<string, string> entry in context.OverlayTexts) values[entry.Key] = entry.Value;
            }

            return values;
        }
    }
}
