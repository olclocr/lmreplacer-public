using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace LMReplacer
{
    internal static class AutoPromptInputTypeCatalog
    {
        public const string Text = "text";
        public const string Clipboard = "clipboard";
        public const string Red = "red";
        public const string Green = "green";
        public const string Blue = "blue";

        private static readonly string[] OrderedTypesInternal =
        {
            Text,
            Clipboard,
            Red,
            Green,
            Blue
        };

        public static IList<string> OrderedTypes { get; } =
            new ReadOnlyCollection<string>(OrderedTypesInternal);

        public static bool TryNormalize(string inputType, out string normalized)
        {
            normalized = (inputType ?? string.Empty).Trim();
            if (normalized.StartsWith("{", StringComparison.Ordinal) &&
                normalized.EndsWith("}", StringComparison.Ordinal) &&
                normalized.Length > 2)
            {
                normalized = normalized.Substring(1, normalized.Length - 2).Trim();
            }

            normalized = normalized.ToLowerInvariant();
            return OrderedTypesInternal.Contains(normalized, StringComparer.Ordinal);
        }

        public static bool TryGetOverlayColor(string inputType, out CaptureOverlayColor color)
        {
            color = CaptureOverlayColor.Red;
            string normalized;
            if (!TryNormalize(inputType, out normalized))
            {
                return false;
            }

            switch (normalized)
            {
                case Green:
                    color = CaptureOverlayColor.Green;
                    return true;
                case Blue:
                    color = CaptureOverlayColor.Blue;
                    return true;
                case Red:
                    color = CaptureOverlayColor.Red;
                    return true;
                default:
                    return false;
            }
        }
    }

    internal sealed class AutoPromptSelectionDiagnostic
    {
        public AutoPromptSelectionDiagnostic(PromptItem prompt, string message)
        {
            PromptId = prompt == null ? Guid.Empty : prompt.Id;
            PromptTitle = prompt == null ? string.Empty : prompt.Title ?? string.Empty;
            Message = message ?? string.Empty;
        }

        public Guid PromptId { get; private set; }
        public string PromptTitle { get; private set; }
        public string Message { get; private set; }
    }

    internal sealed class AutoPromptSelectionCandidate
    {
        public AutoPromptSelectionCandidate(
            PromptItem prompt,
            string storedPolicyText,
            string effectivePolicyText,
            IEnumerable<string> requiredInputTypes)
        {
            Prompt = prompt;
            StoredPolicyText = storedPolicyText ?? string.Empty;
            EffectivePolicyText = effectivePolicyText ?? string.Empty;
            RequiredInputTypes = new ReadOnlyCollection<string>(
                (requiredInputTypes ?? Enumerable.Empty<string>()).ToList());
        }

        public PromptItem Prompt { get; private set; }
        public string StoredPolicyText { get; private set; }
        public string EffectivePolicyText { get; private set; }
        public IList<string> RequiredInputTypes { get; private set; }
    }

    internal sealed class AutoPromptSelectionDefinition
    {
        public AutoPromptSelectionDefinition(
            IEnumerable<AutoPromptSelectionCandidate> candidates,
            IEnumerable<string> usedInputTypes,
            IEnumerable<AutoPromptSelectionDiagnostic> diagnostics)
        {
            Candidates = new ReadOnlyCollection<AutoPromptSelectionCandidate>(
                (candidates ?? Enumerable.Empty<AutoPromptSelectionCandidate>()).ToList());
            UsedInputTypes = new ReadOnlyCollection<string>(
                (usedInputTypes ?? Enumerable.Empty<string>()).ToList());
            Diagnostics = new ReadOnlyCollection<AutoPromptSelectionDiagnostic>(
                (diagnostics ?? Enumerable.Empty<AutoPromptSelectionDiagnostic>()).ToList());
        }

        public IList<AutoPromptSelectionCandidate> Candidates { get; private set; }
        public IList<string> UsedInputTypes { get; private set; }
        public IList<AutoPromptSelectionDiagnostic> Diagnostics { get; private set; }
    }

    internal enum AutoPromptInputAvailability
    {
        Available,
        Empty,
        CaptureFailed
    }

    internal sealed class AutoPromptInputValue
    {
        public AutoPromptInputValue(
            string inputType,
            string text,
            AutoPromptInputAvailability availability,
            string errorMessage = null)
        {
            InputType = inputType ?? string.Empty;
            Text = text ?? string.Empty;
            Availability = availability;
            ErrorMessage = errorMessage ?? string.Empty;
        }

        public string InputType { get; private set; }
        public string Text { get; private set; }
        public AutoPromptInputAvailability Availability { get; private set; }
        public string ErrorMessage { get; private set; }

        public bool IsUsable
        {
            get { return Availability == AutoPromptInputAvailability.Available; }
        }

        public static AutoPromptInputValue FromText(string inputType, string text)
        {
            return new AutoPromptInputValue(
                inputType,
                text,
                string.IsNullOrWhiteSpace(text)
                    ? AutoPromptInputAvailability.Empty
                    : AutoPromptInputAvailability.Available);
        }

        public static AutoPromptInputValue Failed(string inputType, Exception exception)
        {
            return new AutoPromptInputValue(
                inputType,
                string.Empty,
                AutoPromptInputAvailability.CaptureFailed,
                exception == null ? string.Empty : exception.Message);
        }
    }

    internal static class AutoPromptSelectionDefinitionBuilder
    {
        private static readonly Regex PlaceholderPattern = new Regex(
            @"(?<!\{)\{\s*([A-Za-z][A-Za-z0-9_]*)\s*\}(?!\})",
            RegexOptions.Compiled);

        public static AutoPromptSelectionDefinition Build(IEnumerable<PromptItem> prompts)
        {
            List<AutoPromptSelectionCandidate> candidates = new List<AutoPromptSelectionCandidate>();
            List<AutoPromptSelectionDiagnostic> diagnostics = new List<AutoPromptSelectionDiagnostic>();

            foreach (PromptItem prompt in (prompts ?? Enumerable.Empty<PromptItem>())
                .Where(item => item != null && item.IsAutoTarget))
            {
                AutoPromptSelectionCandidate candidate;
                string validationError;
                if (!TryBuildCandidate(prompt, out candidate, out validationError))
                {
                    diagnostics.Add(new AutoPromptSelectionDiagnostic(prompt, validationError));
                    continue;
                }

                candidates.Add(candidate);
            }

            return new AutoPromptSelectionDefinition(
                candidates,
                GetUsedInputTypes(candidates),
                diagnostics);
        }

        public static AutoPromptSelectionDefinition FilterForUsableInputs(
            AutoPromptSelectionDefinition definition,
            IDictionary<string, AutoPromptInputValue> inputValues)
        {
            if (definition == null)
            {
                return Build(Enumerable.Empty<PromptItem>());
            }

            IDictionary<string, AutoPromptInputValue> values = inputValues ??
                new Dictionary<string, AutoPromptInputValue>(StringComparer.OrdinalIgnoreCase);
            List<AutoPromptSelectionCandidate> candidates = definition.Candidates
                .Where(candidate => candidate != null && candidate.RequiredInputTypes.All(inputType =>
                {
                    AutoPromptInputValue value;
                    return values.TryGetValue(inputType, out value) && value != null && value.IsUsable;
                }))
                .ToList();

            return new AutoPromptSelectionDefinition(
                candidates,
                GetUsedInputTypes(candidates),
                definition.Diagnostics);
        }

        private static bool TryBuildCandidate(
            PromptItem prompt,
            out AutoPromptSelectionCandidate candidate,
            out string validationError)
        {
            candidate = null;
            validationError = string.Empty;
            string storedPolicyText = prompt.Description ?? string.Empty;
            HashSet<string> requiredInputTypes = new HashSet<string>(StringComparer.Ordinal);

            foreach (Match match in PlaceholderPattern.Matches(storedPolicyText))
            {
                string placeholder = match.Groups[1].Value;
                if (string.Equals(placeholder, "speech", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(placeholder, "rag", StringComparison.OrdinalIgnoreCase))
                {
                    validationError = "자동 선택 정책에는 {speech} 또는 {rag}를 사용할 수 없습니다.";
                    return false;
                }

                string normalized;
                if (AutoPromptInputTypeCatalog.TryNormalize(placeholder, out normalized))
                {
                    requiredInputTypes.Add(normalized);
                }
            }

            string effectivePolicyText = storedPolicyText;
            if (requiredInputTypes.Count == 0)
            {
                effectivePolicyText = BuildLegacyTextPolicy(storedPolicyText);
                requiredInputTypes.Add(AutoPromptInputTypeCatalog.Text);
            }

            candidate = new AutoPromptSelectionCandidate(
                prompt,
                storedPolicyText,
                effectivePolicyText,
                AutoPromptInputTypeCatalog.OrderedTypes.Where(requiredInputTypes.Contains));
            return true;
        }

        private static IEnumerable<string> GetUsedInputTypes(
            IEnumerable<AutoPromptSelectionCandidate> candidates)
        {
            HashSet<string> usedTypes = new HashSet<string>(
                (candidates ?? Enumerable.Empty<AutoPromptSelectionCandidate>())
                    .Where(candidate => candidate != null)
                    .SelectMany(candidate => candidate.RequiredInputTypes),
                StringComparer.Ordinal);
            return AutoPromptInputTypeCatalog.OrderedTypes.Where(usedTypes.Contains);
        }

        private static string BuildLegacyTextPolicy(string description)
        {
            string source = description ?? string.Empty;
            StringBuilder builder = new StringBuilder();
            builder.Append("Description of input:\n  - \"{text} '");

            for (int index = 0; index < source.Length; index++)
            {
                char value = source[index];
                switch (value)
                {
                    case '\\':
                        builder.Append("\\\\");
                        break;
                    case '\"':
                        builder.Append("\\\"");
                        break;
                    case '\r':
                        if (index + 1 < source.Length && source[index + 1] == '\n')
                        {
                            index++;
                        }

                        builder.Append("\\n");
                        break;
                    case '\n':
                        builder.Append("\\n");
                        break;
                    case '\t':
                        builder.Append("\\t");
                        break;
                    default:
                        builder.Append(value);
                        break;
                }
            }

            builder.Append("'\"");
            return builder.ToString();
        }
    }
}
