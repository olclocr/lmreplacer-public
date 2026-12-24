using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace LMReplacer
{
    public sealed class SttSessionLogEntry
    {
        public DateTime Timestamp { get; set; }
        public TimeSpan RecordingDuration { get; set; }
        public string ModeLabel { get; set; } = string.Empty;
        public string TranscriptText { get; set; } = string.Empty;
        public string AutorunPromptName { get; set; } = string.Empty;
        public string PostProcessingResult { get; set; } = string.Empty;
        public string Notes { get; set; } = string.Empty;
    }

    public static class SttLogService
    {
        private const string SessionStartMarker = "=== STT SESSION BEGIN ===";
        private const string SessionEndMarker = "=== STT SESSION END ===";

        public static string LogFilePath => Path.Combine(SettingsService.AppFolderPath, "stt_activity.log");

        public static void Append(string title, string details = "")
        {
            try
            {
                string logEntry = $"--- {DateTime.Now:yyyy-MM-dd HH:mm:ss} --- [ {title} ] ---\n{details}\n------------------------------\n\n";
                File.AppendAllText(LogFilePath, logEntry, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                WriteDiagnostic("Append failed", ex);
            }
        }

        public static void AppendSession(SttSessionLogEntry entry)
        {
            if (entry == null)
            {
                return;
            }

            try
            {
                StringBuilder builder = new StringBuilder();
                builder.AppendLine(SessionStartMarker);
                builder.AppendLine(string.Format(CultureInfo.InvariantCulture, "Time: {0:yyyy-MM-dd HH:mm:ss}", entry.Timestamp == default(DateTime) ? DateTime.Now : entry.Timestamp));
                builder.AppendLine(string.Format(CultureInfo.InvariantCulture, "Recording length: {0}", FormatDuration(entry.RecordingDuration)));
                builder.AppendLine(string.Format(CultureInfo.InvariantCulture, "Mode: {0}", string.IsNullOrWhiteSpace(entry.ModeLabel) ? "Stand alone" : entry.ModeLabel));
                builder.AppendLine("STT raw transcript:");
                builder.AppendLine(entry.TranscriptText ?? string.Empty);
                builder.AppendLine("---");
                builder.AppendLine("Autorun postprocessing prompt:");
                builder.AppendLine(string.IsNullOrWhiteSpace(entry.AutorunPromptName) ? "none" : entry.AutorunPromptName);
                builder.AppendLine("---");
                builder.AppendLine("Postprocessing result:");
                builder.AppendLine(entry.PostProcessingResult ?? string.Empty);
                builder.AppendLine("---");
                builder.AppendLine("Notes:");
                builder.AppendLine(string.IsNullOrWhiteSpace(entry.Notes) ? "(none)" : entry.Notes);
                builder.AppendLine(SessionEndMarker);
                builder.AppendLine();

                File.AppendAllText(LogFilePath, builder.ToString(), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                WriteDiagnostic("Append session failed", ex);
            }
        }

        public static string GetLastSessionBlock()
        {
            string block;
            string failureMessage;
            if (TryGetLastSessionBlock(out block, out failureMessage))
            {
                return block;
            }

            WriteDiagnostic(failureMessage);
            return string.Empty;
        }

        public static bool TryGetLastSessionBlock(out string block, out string failureMessage)
        {
            block = string.Empty;
            failureMessage = null;

            try
            {
                if (!File.Exists(LogFilePath))
                {
                    return true;
                }

                string content = File.ReadAllText(LogFilePath, Encoding.UTF8);
                int startIndex = content.LastIndexOf(SessionStartMarker, StringComparison.Ordinal);
                if (startIndex < 0)
                {
                    return true;
                }

                int endIndex = content.IndexOf(SessionEndMarker, startIndex, StringComparison.Ordinal);
                if (endIndex < 0)
                {
                    return true;
                }

                endIndex += SessionEndMarker.Length;
                block = content.Substring(startIndex, endIndex - startIndex).Trim();
                return true;
            }
            catch (Exception ex)
            {
                failureMessage = "Could not read last STT session block: " + ex.Message;
                return false;
            }
        }

        public static string GetLastSessionClipboardText()
        {
            string block = GetLastSessionBlock();
            if (string.IsNullOrWhiteSpace(block))
            {
                return string.Empty;
            }

            string normalized = NormalizeLineEndings(block);
            string[] lines = normalized.Split(new[] { '\n' }, StringSplitOptions.None);
            int transcriptHeaderIndex = Array.FindIndex(lines, line => string.Equals(line.Trim(), "STT raw transcript:", StringComparison.Ordinal));
            if (transcriptHeaderIndex < 0)
            {
                return normalized.Trim();
            }

            int transcriptSeparatorIndex = Array.FindIndex(lines, transcriptHeaderIndex + 1, line => string.Equals(line.Trim(), "---", StringComparison.Ordinal));
            if (transcriptSeparatorIndex < 0)
            {
                transcriptSeparatorIndex = lines.Length;
            }

            string transcriptText = JoinLines(lines, transcriptHeaderIndex + 1, transcriptSeparatorIndex).Trim();

            StringBuilder remainderBuilder = new StringBuilder();
            AppendRange(remainderBuilder, lines, 1, transcriptHeaderIndex, true);

            int remainderStart = transcriptSeparatorIndex < lines.Length ? transcriptSeparatorIndex + 1 : lines.Length;
            int endMarkerIndex = Array.FindIndex(lines, remainderStart, line => string.Equals(line.Trim(), SessionEndMarker, StringComparison.Ordinal));
            if (endMarkerIndex < 0)
            {
                endMarkerIndex = lines.Length;
            }

            AppendRange(remainderBuilder, lines, remainderStart, endMarkerIndex, remainderBuilder.Length == 0);
            string remainderText = remainderBuilder.ToString().Trim();

            if (string.IsNullOrWhiteSpace(transcriptText))
            {
                return remainderText;
            }

            if (string.IsNullOrWhiteSpace(remainderText))
            {
                return transcriptText;
            }

            return transcriptText + Environment.NewLine + Environment.NewLine + remainderText;
        }

        private static void AppendRange(StringBuilder builder, string[] lines, int startInclusive, int endExclusive, bool skipEmptyLeadingLines)
        {
            if (builder == null || lines == null)
            {
                return;
            }

            bool hasWritten = builder.Length > 0;
            for (int index = Math.Max(0, startInclusive); index < Math.Min(lines.Length, endExclusive); index++)
            {
                string line = lines[index] ?? string.Empty;
                if (skipEmptyLeadingLines && !hasWritten && string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                if (builder.Length > 0)
                {
                    builder.AppendLine();
                }

                builder.Append(line);
                if (!string.IsNullOrWhiteSpace(line))
                {
                    hasWritten = true;
                }
            }
        }

        private static string JoinLines(string[] lines, int startInclusive, int endExclusive)
        {
            if (lines == null || lines.Length == 0 || startInclusive >= endExclusive)
            {
                return string.Empty;
            }

            StringBuilder builder = new StringBuilder();
            for (int index = Math.Max(0, startInclusive); index < Math.Min(lines.Length, endExclusive); index++)
            {
                if (builder.Length > 0)
                {
                    builder.AppendLine();
                }

                builder.Append(lines[index] ?? string.Empty);
            }

            return builder.ToString();
        }

        private static string NormalizeLineEndings(string text)
        {
            return (text ?? string.Empty)
                .Replace("\r\n", "\n")
                .Replace("\r", "\n")
                .Replace("\n", Environment.NewLine);
        }

        private static string FormatDuration(TimeSpan duration)
        {
            if (duration <= TimeSpan.Zero)
            {
                return "00:00:00.000";
            }

            return duration.ToString(@"hh\:mm\:ss\.fff", CultureInfo.InvariantCulture);
        }

        private static void WriteDiagnostic(string message)
        {
            if (!string.IsNullOrWhiteSpace(message))
            {
                Console.WriteLine("[SttLogService] " + message);
            }
        }

        private static void WriteDiagnostic(string action, Exception ex)
        {
            WriteDiagnostic(action + ": " + (ex == null ? "unknown error" : ex.Message));
        }
    }
}
