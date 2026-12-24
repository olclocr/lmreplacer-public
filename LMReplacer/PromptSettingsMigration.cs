using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace LMReplacer
{
    internal static class PromptSettingsMigration
    {
        public static bool TryMigrateStructuredInputDescriptions(
            string json,
            out string migratedJson)
        {
            migratedJson = json;
            JArray prompts = JArray.Parse(json);
            bool changed = false;

            foreach (JObject prompt in prompts.OfType<JObject>())
            {
                JArray descriptions = (prompt["InputDescriptions"] ?? prompt["inputDescriptions"]) as JArray;
                if (descriptions == null)
                {
                    continue;
                }

                List<string> policyLines = new List<string>();
                foreach (JObject description in descriptions.OfType<JObject>())
                {
                    string inputType = (description["InputType"] ?? description["input_type"] ?? string.Empty)
                        .ToString()
                        .Trim();
                    string inputDescription = (description["Description"] ?? description["description"] ?? string.Empty)
                        .ToString();
                    if (inputType.Length == 0 || inputDescription.Length == 0)
                    {
                        continue;
                    }

                    policyLines.Add(
                        "    - \"{" + inputType + "} " +
                        EscapeYamlDoubleQuotedValue(inputDescription) + "\"");
                }

                if (policyLines.Count > 0)
                {
                    prompt["Description"] = "Description of input:\n  allof:\n" +
                        string.Join("\n", policyLines);
                }

                prompt.Remove("InputDescriptions");
                prompt.Remove("inputDescriptions");
                changed = true;
            }

            if (changed)
            {
                migratedJson = prompts.ToString(Formatting.Indented);
            }

            return changed;
        }

        private static string EscapeYamlDoubleQuotedValue(string value)
        {
            return (value ?? string.Empty)
                .Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\r\n", "\\n")
                .Replace("\r", "\\n")
                .Replace("\n", "\\n")
                .Replace("\t", "\\t");
        }
    }
}
