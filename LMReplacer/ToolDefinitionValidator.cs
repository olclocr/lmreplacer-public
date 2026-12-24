using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Acornima;
using Newtonsoft.Json.Linq;

namespace LMReplacer
{
    internal sealed class ToolDefinitionValidationResult
    {
        private ToolDefinitionValidationResult(
            bool isValid,
            JObject parametersSchema,
            string errorMessage)
        {
            IsValid = isValid;
            ParametersSchema = parametersSchema;
            ErrorMessage = errorMessage ?? string.Empty;
        }

        public bool IsValid { get; }
        public JObject ParametersSchema { get; }
        public string ErrorMessage { get; }

        public static ToolDefinitionValidationResult Valid(
            JObject parametersSchema)
        {
            return new ToolDefinitionValidationResult(
                true,
                parametersSchema,
                string.Empty);
        }

        public static ToolDefinitionValidationResult Invalid(
            string errorMessage)
        {
            return new ToolDefinitionValidationResult(
                false,
                null,
                errorMessage);
        }
    }

    internal sealed class ToolArgumentValidationResult
    {
        private ToolArgumentValidationResult(
            bool isValid,
            JObject arguments,
            string errorMessage)
        {
            IsValid = isValid;
            Arguments = arguments;
            ErrorMessage = errorMessage ?? string.Empty;
        }

        public bool IsValid { get; }
        public JObject Arguments { get; }
        public string ErrorMessage { get; }

        public static ToolArgumentValidationResult Valid(JObject arguments)
        {
            return new ToolArgumentValidationResult(
                true,
                arguments,
                string.Empty);
        }

        public static ToolArgumentValidationResult Invalid(
            string errorMessage)
        {
            return new ToolArgumentValidationResult(
                false,
                null,
                errorMessage);
        }
    }

    internal static class ToolDefinitionValidator
    {
        private static readonly Regex ToolNamePattern =
            new Regex(
                "^[A-Za-z0-9_-]{1,64}$",
                RegexOptions.CultureInvariant);

        public static ToolDefinitionValidationResult ValidateDefinition(
            ToolItem tool)
        {
            if (tool == null)
            {
                return ToolDefinitionValidationResult.Invalid(
                    "Tool definition is missing.");
            }

            string name = (tool.Name ?? string.Empty).Trim();
            if (!ToolNamePattern.IsMatch(name))
            {
                return ToolDefinitionValidationResult.Invalid(
                    "Tool name must contain 1-64 letters, numbers, " +
                    "underscores, or hyphens.");
            }

            JObject parametersSchema;
            try
            {
                parametersSchema = JObject.Parse(
                    tool.ParametersJson ?? string.Empty);
            }
            catch (Exception ex)
            {
                return ToolDefinitionValidationResult.Invalid(
                    "Parameters JSON is invalid: " + ex.Message);
            }

            List<string> schemaErrors =
                ToolParameterSchemaValidator.Validate(parametersSchema);
            if (schemaErrors.Count > 0)
            {
                return ToolDefinitionValidationResult.Invalid(
                    string.Join(" ", schemaErrors));
            }

            if (!IsBuiltInTool(tool.Name))
            {
                if (string.IsNullOrWhiteSpace(tool.ScriptBody))
                {
                    return ToolDefinitionValidationResult.Invalid(
                        "Script Body is required for a custom tool.");
                }

                try
                {
                    new Parser().ParseScript(tool.ScriptBody);
                }
                catch (Exception ex)
                {
                    return ToolDefinitionValidationResult.Invalid(
                        "Script Body has invalid JavaScript syntax: " +
                        ex.Message);
                }
            }

            return ToolDefinitionValidationResult.Valid(parametersSchema);
        }

        public static ToolDefinitionValidationResult ApplyValidation(
            ToolItem tool)
        {
            ToolDefinitionValidationResult result =
                ValidateDefinition(tool);
            if (tool == null)
            {
                return result;
            }

            tool.ValidationError = result.IsValid
                ? null
                : result.ErrorMessage;
            if (!result.IsValid)
            {
                tool.IsActive = false;
            }

            return result;
        }

        public static void ApplyValidation(
            IEnumerable<ToolItem> tools)
        {
            foreach (ToolItem tool in tools ?? Enumerable.Empty<ToolItem>())
            {
                ApplyValidation(tool);
            }
        }

        public static ToolArgumentValidationResult ValidateArguments(
            ToolItem tool,
            string argumentsJson)
        {
            ToolDefinitionValidationResult definition =
                ValidateDefinition(tool);
            if (!definition.IsValid)
            {
                return ToolArgumentValidationResult.Invalid(
                    "Tool definition is invalid: " +
                    definition.ErrorMessage);
            }

            JObject arguments;
            try
            {
                arguments = JObject.Parse(
                    string.IsNullOrWhiteSpace(argumentsJson)
                        ? "{}"
                        : argumentsJson);
            }
            catch (Exception ex)
            {
                return ToolArgumentValidationResult.Invalid(
                    "Arguments JSON is invalid: " + ex.Message);
            }

            List<string> errors =
                ToolArgumentValidator.Validate(
                    arguments,
                    definition.ParametersSchema);
            return errors.Count == 0
                ? ToolArgumentValidationResult.Valid(arguments)
                : ToolArgumentValidationResult.Invalid(
                    string.Join(" ", errors));
        }

        public static bool HasRequiredProperties(ToolItem tool)
        {
            ToolDefinitionValidationResult result =
                ValidateDefinition(tool);
            if (!result.IsValid)
            {
                return false;
            }

            var required = result.ParametersSchema["required"] as JArray;
            return required != null && required.Count > 0;
        }

        public static List<object> BuildFunctionPayloads(
            IEnumerable<ToolItem> tools,
            Action<ToolItem, string> invalidToolHandler = null)
        {
            var payloads = new List<object>();
            foreach (ToolItem tool in tools ?? Enumerable.Empty<ToolItem>())
            {
                ToolDefinitionValidationResult validation =
                    ApplyValidation(tool);
                if (!validation.IsValid)
                {
                    invalidToolHandler?.Invoke(
                        tool,
                        validation.ErrorMessage);
                    continue;
                }

                payloads.Add(new JObject
                {
                    ["type"] = "function",
                    ["function"] = new JObject
                    {
                        ["name"] = tool.Name,
                        ["description"] = tool.Description ?? string.Empty,
                        ["parameters"] =
                            validation.ParametersSchema.DeepClone()
                    }
                });
            }

            return payloads;
        }

        private static bool IsBuiltInTool(string toolName)
        {
            return string.Equals(
                       toolName,
                       ToolScriptExecutor.CalculatorToolName,
                       StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(
                       toolName,
                       ToolScriptExecutor.WorkspaceFileToolName,
                       StringComparison.OrdinalIgnoreCase);
        }
    }
}
