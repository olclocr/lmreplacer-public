using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace LMReplacer
{
    internal static class RegexTagPreviewFormatter
    {
        public static string Build(string regex, bool preferExtractionShape = false)
        {
            if (string.IsNullOrWhiteSpace(regex))
            {
                return "실제: (미설정)";
            }

            var tags = ExtractLiteralTagsForPreview(regex);
            if (tags.Count == 0)
            {
                return "실제: (태그 인식 안 됨)";
            }

            string separator = preferExtractionShape && tags.Count >= 2 ? " ... " : ", ";
            return "실제: " + string.Join(separator, tags);
        }

        private static List<string> ExtractLiteralTagsForPreview(string regex)
        {
            var tags = new List<string>();
            string unescaped = UnescapeRegexTagPunctuation(regex);
            foreach (Match match in Regex.Matches(unescaped, @"<[^<>\r\n]+>"))
            {
                if (IsRegexNamedGroupToken(unescaped, match.Index))
                {
                    continue;
                }

                foreach (string tag in ExpandOptionalSlashTag(match.Value))
                {
                    if (!tags.Contains(tag))
                    {
                        tags.Add(tag);
                    }
                }
            }

            return tags;
        }

        private static bool IsRegexNamedGroupToken(string regex, int tagStartIndex)
        {
            return tagStartIndex >= 2 &&
                   regex[tagStartIndex - 2] == '(' &&
                   regex[tagStartIndex - 1] == '?';
        }

        private static string UnescapeRegexTagPunctuation(string regex)
        {
            return (regex ?? string.Empty)
                .Replace("\\<", "<")
                .Replace("\\>", ">")
                .Replace("\\|", "|")
                .Replace("\\/", "/");
        }

        private static IEnumerable<string> ExpandOptionalSlashTag(string tag)
        {
            Match plainOptionalSlash = Regex.Match(tag, @"^</\?([^<>?/|]+)>$");
            if (plainOptionalSlash.Success)
            {
                string tagName = plainOptionalSlash.Groups[1].Value;
                yield return "<" + tagName + ">";
                yield return "</" + tagName + ">";
                yield break;
            }

            Match pipeOptionalSlash = Regex.Match(tag, @"^<\|/\?([^<>|?]+)\|>$");
            if (pipeOptionalSlash.Success)
            {
                string tagName = pipeOptionalSlash.Groups[1].Value;
                yield return "<|" + tagName + "|>";
                yield return "<|/" + tagName + "|>";
                yield break;
            }

            yield return tag;
        }
    }
}
