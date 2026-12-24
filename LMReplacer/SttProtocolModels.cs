using System;
using System.Net.WebSockets;
using Newtonsoft.Json;

namespace LMReplacer
{
    public sealed class SttStartMessage
    {
        [JsonProperty("type")]
        public string Type { get; set; } = "start";

        [JsonProperty("sessionId")]
        public string SessionId { get; set; }

        [JsonProperty("sampleRate")]
        public int SampleRate { get; set; }

        [JsonProperty("channels")]
        public int Channels { get; set; }

        [JsonProperty("encoding")]
        public string Encoding { get; set; }

        [JsonProperty("language")]
        public string Language { get; set; }

        [JsonProperty("transcriptionOptionsText")]
        public string TranscriptionOptionsText { get; set; }
    }

    public sealed class SttStopMessage
    {
        [JsonProperty("type")]
        public string Type { get; set; } = "stop";

        [JsonProperty("sessionId")]
        public string SessionId { get; set; }
    }

    public sealed class SttServerMessage
    {
        [JsonProperty("type")]
        public string Type { get; set; }

        [JsonProperty("sessionId")]
        public string SessionId { get; set; }

        [JsonProperty("text")]
        public string Text { get; set; }

        [JsonProperty("code")]
        public string Code { get; set; }

        [JsonProperty("message")]
        public string Message { get; set; }
    }

    public enum SttTransportTerminalReason
    {
        LocalClose = 0,
        RemoteClose = 1,
        ReceiveFailed = 2,
        SendFailed = 3,
        SendTimedOut = 4,
        AudioBacklogOverflow = 5
    }

    public sealed class SttTransportTerminatedEventArgs : EventArgs
    {
        public SttTransportTerminatedEventArgs(
            string sessionId,
            SttTransportTerminalReason reason,
            string message,
            bool isIntentional,
            Exception exception = null,
            WebSocketCloseStatus? closeStatus = null,
            string closeStatusDescription = null)
        {
            SessionId = sessionId;
            Reason = reason;
            Message = message ?? string.Empty;
            IsIntentional = isIntentional;
            Exception = exception;
            CloseStatus = closeStatus;
            CloseStatusDescription = closeStatusDescription ?? string.Empty;
        }

        public string SessionId { get; }
        public SttTransportTerminalReason Reason { get; }
        public string Message { get; }
        public bool IsIntentional { get; }
        public Exception Exception { get; }
        public WebSocketCloseStatus? CloseStatus { get; }
        public string CloseStatusDescription { get; }
    }

    public sealed class SttStopRequestResult
    {
        public int DroppedAudioFrames { get; set; }
        public int DroppedAudioBytes { get; set; }

        public bool HasDroppedAudio => DroppedAudioFrames > 0 || DroppedAudioBytes > 0;
    }
}
