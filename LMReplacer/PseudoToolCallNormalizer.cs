using System;
using System.Collections.Generic;

namespace LMReplacer
{
    internal static class PseudoToolCallNormalizer
    {
        internal static void Apply(
            Message message,
            string content,
            Func<List<ToolItem>> resolveTools,
            StringComparison comparison)
        {
            int startIndex = content.LastIndexOf("{", comparison);
            int endIndex = content.LastIndexOf("}", comparison);
            if (startIndex < 0 || endIndex <= startIndex)
            {
                return;
            }

            string jsonPart = content.Substring(startIndex, endIndex - startIndex + 1);
            foreach (var tool in resolveTools())
            {
                if (!ToolDefinitionValidator.HasRequiredProperties(tool))
                {
                    continue;
                }

                ToolArgumentValidationResult validation =
                    ToolDefinitionValidator.ValidateArguments(
                        tool,
                        jsonPart);
                if (validation.IsValid)
                {
                    message.ToolCalls = new List<ToolCall>
                    {
                        new ToolCall
                        {
                            Id = "pseudo_" + Guid.NewGuid().ToString("n").Substring(0, 8),
                            Type = "function",
                            Function = new FunctionCall
                            {
                                Name = tool.Name,
                                Arguments = jsonPart
                            }
                        }
                    };
                    message.Content = "";
                    break;
                }
            }
        }
    }
}
