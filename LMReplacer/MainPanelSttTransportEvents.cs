using System;

namespace LMReplacer
{
    internal sealed class MainPanelSttTransportEvents : IDisposable
    {
        private readonly SttCaptureService _captureService;
        private readonly SttWebSocketClient _webSocketClient;

        public MainPanelSttTransportEvents(SttCaptureService captureService, SttWebSocketClient webSocketClient)
        {
            _captureService = captureService ?? throw new ArgumentNullException(nameof(captureService));
            _webSocketClient = webSocketClient ?? throw new ArgumentNullException(nameof(webSocketClient));

            _captureService.AudioChunkCaptured += CaptureService_AudioChunkCaptured;
            _captureService.CaptureStopped += CaptureService_CaptureStopped;
            _webSocketClient.PartialTextReceived += WebSocketClient_PartialTextReceived;
            _webSocketClient.FinalTextReceived += WebSocketClient_FinalTextReceived;
            _webSocketClient.StatusReceived += WebSocketClient_StatusReceived;
            _webSocketClient.ErrorReceived += WebSocketClient_ErrorReceived;
            _webSocketClient.Terminated += WebSocketClient_Terminated;
        }

        public event EventHandler<SttAudioChunkEventArgs> AudioChunkCaptured;
        public event EventHandler<SttCaptureStoppedEventArgs> CaptureStopped;
        public event EventHandler<string> PartialTextReceived;
        public event EventHandler<string> FinalTextReceived;
        public event EventHandler<string> StatusReceived;
        public event EventHandler<string> ErrorReceived;
        public event EventHandler<SttTransportTerminatedEventArgs> Terminated;

        public void Dispose()
        {
            _captureService.AudioChunkCaptured -= CaptureService_AudioChunkCaptured;
            _captureService.CaptureStopped -= CaptureService_CaptureStopped;
            _webSocketClient.PartialTextReceived -= WebSocketClient_PartialTextReceived;
            _webSocketClient.FinalTextReceived -= WebSocketClient_FinalTextReceived;
            _webSocketClient.StatusReceived -= WebSocketClient_StatusReceived;
            _webSocketClient.ErrorReceived -= WebSocketClient_ErrorReceived;
            _webSocketClient.Terminated -= WebSocketClient_Terminated;
        }

        private void CaptureService_AudioChunkCaptured(object sender, SttAudioChunkEventArgs e) { AudioChunkCaptured?.Invoke(this, e); }
        private void CaptureService_CaptureStopped(object sender, SttCaptureStoppedEventArgs e) { CaptureStopped?.Invoke(this, e); }
        private void WebSocketClient_PartialTextReceived(object sender, string e) { PartialTextReceived?.Invoke(this, e); }
        private void WebSocketClient_FinalTextReceived(object sender, string e) { FinalTextReceived?.Invoke(this, e); }
        private void WebSocketClient_StatusReceived(object sender, string e) { StatusReceived?.Invoke(this, e); }
        private void WebSocketClient_ErrorReceived(object sender, string e) { ErrorReceived?.Invoke(this, e); }
        private void WebSocketClient_Terminated(object sender, SttTransportTerminatedEventArgs e) { Terminated?.Invoke(this, e); }
    }
}
