using System;
using System.Text;

namespace LMReplacer
{
    public sealed class SttSessionBuffer
    {
        private readonly StringBuilder _committedTranscript = new StringBuilder();
        private string _livePartial = string.Empty;

        public string SessionId { get; private set; }
        public string UndoText { get; private set; }
        public bool CanUndo => UndoText != null;

        public void Reset(string sessionId)
        {
            SessionId = sessionId;
            _committedTranscript.Clear();
            _livePartial = string.Empty;
            UndoText = null;
        }

        public string AppendCommittedDelta(string delta)
        {
            string normalized = SttTextBoxLineEndingNormalizer.NormalizeAndTrim(delta);
            if (normalized.Length == 0)
            {
                return BuildDisplayText();
            }

            // When stop-time finalization confirms the current preview, clear it first
            // so the committed delta is not briefly shown twice in the textbox.
            if (!string.IsNullOrWhiteSpace(_livePartial) &&
                (string.Equals(_livePartial, normalized, StringComparison.OrdinalIgnoreCase) ||
                 normalized.EndsWith(_livePartial, StringComparison.OrdinalIgnoreCase)))
            {
                _livePartial = string.Empty;
            }

            if (_committedTranscript.Length > 0)
            {
                _committedTranscript.Append(Environment.NewLine);
            }

            _committedTranscript.Append(normalized);
            return BuildDisplayText();
        }

        public string SetLivePartial(string partial)
        {
            _livePartial = SttTextBoxLineEndingNormalizer.NormalizeAndTrim(partial);
            return BuildDisplayText();
        }

        public void ClearLivePartial()
        {
            _livePartial = string.Empty;
        }

        public string BuildDisplayText()
        {
            if (string.IsNullOrWhiteSpace(_livePartial))
            {
                return _committedTranscript.ToString();
            }

            if (_committedTranscript.Length == 0)
            {
                return _livePartial;
            }

            return _committedTranscript.ToString() + Environment.NewLine + _livePartial;
        }

        public void SnapshotUndo(string text)
        {
            UndoText = text ?? string.Empty;
        }

        public string RestoreUndo()
        {
            return UndoText ?? string.Empty;
        }

        public void ClearUndo()
        {
            UndoText = null;
        }
    }

    internal static class SttTextBoxLineEndingNormalizer
    {
        public static string Normalize(string text)
        {
            return NormalizeCore(text, trim: false);
        }

        public static string NormalizeAndTrim(string text)
        {
            return NormalizeCore(text, trim: true);
        }

        private static string NormalizeCore(string text, bool trim)
        {
            string normalized = (text ?? string.Empty)
                .Replace("\r\n", "\n")
                .Replace("\r", "\n");

            if (trim)
            {
                normalized = normalized.Trim();
            }

            return normalized.Replace("\n", Environment.NewLine);
        }
    }
}
