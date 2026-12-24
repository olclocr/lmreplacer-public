using System;
using System.Globalization;

namespace LMReplacer
{
    public class SttSettings
    {
        private const int DefaultSttPort = 8011;
        private const string DefaultSttPath = "/ws/stt";

        public SttSettings() : this(initializeDefaults: true)
        {
        }

        internal SttSettings(bool initializeDefaults)
        {
        }

        public string WebSocketUrl { get; set; }
        public string TranscriptionOptionsText { get; set; }
        public bool AutorunPrompt { get; set; }
        public string AutorunPromptId { get; set; }
        public SttInteractionMode Mode { get; set; }
        public int ChunkMilliseconds { get; set; }
        public int WindowWidth { get; set; }
        public int WindowHeight { get; set; }
        public int WindowX { get; set; }
        public int WindowY { get; set; }
        public bool AlwaysOnTop { get; set; }

        internal static string BuildAutoWebSocketUrl(ServerSettings serverSettings)
        {
            Uri sourceUri = TryParseAbsoluteUri(serverSettings == null ? null : serverSettings.PromptHubUrl)
                ?? TryParseAbsoluteUri(serverSettings == null ? null : serverSettings.BaseUrl);

            if (sourceUri == null)
            {
                return string.Format(CultureInfo.InvariantCulture, "ws://127.0.0.1:{0}{1}", DefaultSttPort, DefaultSttPath);
            }

            string scheme = string.Equals(sourceUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ? "wss" : "ws";
            return string.Format(CultureInfo.InvariantCulture, "{0}://{1}:{2}{3}", scheme, sourceUri.Host, DefaultSttPort, DefaultSttPath);
        }

        private static Uri TryParseAbsoluteUri(string input)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                return null;
            }

            Uri uri;
            return Uri.TryCreate(input.Trim(), UriKind.Absolute, out uri) ? uri : null;
        }

        public static int NormalizeChunkMilliseconds(int chunkMilliseconds)
        {
            return Math.Max(50, chunkMilliseconds);
        }
    }

    public enum SttInteractionMode
    {
        StandAlone,
        Assist,
        StandAloneTopMost
    }
}