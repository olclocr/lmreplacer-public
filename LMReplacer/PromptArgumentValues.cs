using System;
using System.Collections.Generic;

namespace LMReplacer
{
    internal static class PromptArgumentValues
    {
        public static Dictionary<string, string> Copy(IDictionary<string, string> values)
        {
            var copy = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (values == null)
            {
                return copy;
            }

            foreach (var pair in values)
            {
                string argumentName = (pair.Key ?? string.Empty).Trim();
                if (string.Equals(argumentName, "full text", StringComparison.OrdinalIgnoreCase) ||
                    copy.ContainsKey(argumentName))
                {
                    continue;
                }

                copy[argumentName] = pair.Value ?? string.Empty;
            }

            return copy;
        }
    }
}
