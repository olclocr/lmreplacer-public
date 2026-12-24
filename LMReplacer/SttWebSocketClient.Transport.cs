using System;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace LMReplacer
{
    public sealed partial class SttWebSocketClient
    {
        private async Task PumpAudioAsync(SttConnectionState state)
        {
            try
            {
                while (!state.LifetimeCancellation.IsCancellationRequested)
                {
                    await state.AudioSignal.WaitAsync(state.LifetimeCancellation.Token).ConfigureAwait(false);
                    if (Volatile.Read(ref state.StopRequested) != 0)
                    {
                        return;
                    }

                    SttAudioFrame frame = null;
                    lock (state.AudioQueueLock)
                    {
                        if (state.AudioQueue.Count > 0)
                        {
                            frame = state.AudioQueue.Dequeue();
                            state.QueuedAudioBytes -= frame.BytesRecorded;
                        }
                    }

                    if (frame == null)
                    {
                        continue;
                    }

                    bool sent = await SendFrameAsync(
                        state,
                        new ArraySegment<byte>(frame.Buffer, 0, frame.BytesRecorded),
                        WebSocketMessageType.Binary,
                        true,
                        state.LifetimeCancellation.Token).ConfigureAwait(false);
                    if (!sent)
                    {
                        Interlocked.Increment(ref state.AudioFramesDroppedForStop);
                        Interlocked.Add(ref state.AudioBytesDroppedForStop, frame.BytesRecorded);
                    }
                }
            }
            catch (OperationCanceledException) when (state.LifetimeCancellation.IsCancellationRequested)
            {
            }
            catch (TimeoutException ex)
            {
                ReportTerminal(
                    state,
                    new SttTransportTerminatedEventArgs(
                        state.SessionId,
                        SttTransportTerminalReason.SendTimedOut,
                        ex.Message,
                        false,
                        ex));
            }
            catch (Exception ex)
            {
                ReportTerminal(
                    state,
                    new SttTransportTerminatedEventArgs(
                        state.SessionId,
                        SttTransportTerminalReason.SendFailed,
                        ex.Message,
                        false,
                        ex));
            }
            finally
            {
                state.AudioPumpStoppedForStop.TrySetResult(true);
            }
        }

        private async Task ReceiveLoopAsync(SttConnectionState state)
        {
            byte[] buffer = new byte[4096];

            try
            {
                while (!state.LifetimeCancellation.IsCancellationRequested)
                {
                    using (var messageStream = new MemoryStream())
                    {
                        WebSocketReceiveResult result;
                        do
                        {
                            result = await state.Socket.ReceiveAsync(
                                new ArraySegment<byte>(buffer),
                                state.LifetimeCancellation.Token).ConfigureAwait(false);

                            if (result.MessageType == WebSocketMessageType.Close)
                            {
                                ReportTerminal(
                                    state,
                                    new SttTransportTerminatedEventArgs(
                                        state.SessionId,
                                        SttTransportTerminalReason.RemoteClose,
                                        BuildRemoteCloseMessage(result.CloseStatus, result.CloseStatusDescription),
                                        Volatile.Read(ref state.CloseRequested) != 0,
                                        null,
                                        result.CloseStatus,
                                        result.CloseStatusDescription));
                                return;
                            }

                            if (result.Count > 0)
                            {
                                messageStream.Write(buffer, 0, result.Count);
                            }
                        }
                        while (!result.EndOfMessage);

                        if (result.MessageType != WebSocketMessageType.Text)
                        {
                            continue;
                        }

                        string json = Encoding.UTF8.GetString(messageStream.ToArray());
                        HandleServerMessage(state, json);
                    }
                }
            }
            catch (OperationCanceledException) when (state.LifetimeCancellation.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                ReportTerminal(
                    state,
                    new SttTransportTerminatedEventArgs(
                        state.SessionId,
                        SttTransportTerminalReason.ReceiveFailed,
                        ex.Message,
                        Volatile.Read(ref state.CloseRequested) != 0,
                        ex));
            }
        }

        private void HandleServerMessage(SttConnectionState state, string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return;
            }

            SttServerMessage message;
            try
            {
                message = JsonConvert.DeserializeObject<SttServerMessage>(json);
            }
            catch (Exception ex)
            {
                ErrorReceived?.Invoke(this, "Invalid STT server message: " + ex.Message);
                return;
            }

            if (message == null)
            {
                return;
            }

            string text = string.IsNullOrWhiteSpace(message.Text) ? message.Message : message.Text;

            switch ((message.Type ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "partial":
                    PartialTextReceived?.Invoke(this, text ?? string.Empty);
                    break;
                case "final":
                    FinalTextReceived?.Invoke(this, text ?? string.Empty);
                    break;
                case "status":
                case "session_started":
                    StatusReceived?.Invoke(this, text ?? message.Type);
                    break;
                case "stopped":
                    state.StoppedSignal.TrySetResult(true);
                    StatusReceived?.Invoke(this, text ?? message.Type);
                    break;
                case "error":
                    ErrorReceived?.Invoke(this, text ?? message.Code ?? "Unknown STT error");
                    break;
            }
        }

        private async Task SendJsonFrameAsync(
            SttConnectionState state,
            object payload,
            bool isAudio,
            CancellationToken cancellationToken)
        {
            string json = JsonConvert.SerializeObject(payload);
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            await SendFrameAsync(
                state,
                new ArraySegment<byte>(bytes),
                WebSocketMessageType.Text,
                isAudio,
                cancellationToken).ConfigureAwait(false);
        }

        private async Task<bool> SendFrameAsync(
            SttConnectionState state,
            ArraySegment<byte> payload,
            WebSocketMessageType messageType,
            bool isAudio,
            CancellationToken cancellationToken)
        {
            EnsureSocketOpen(state);

            using (var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                state.LifetimeCancellation.Token))
            {
                bool lockTaken = await state.SendLock.WaitAsync(
                    _sendTimeoutMilliseconds,
                    linkedCancellation.Token).ConfigureAwait(false);
                if (!lockTaken)
                {
                    throw new TimeoutException("Timed out waiting to send STT data.");
                }

                try
                {
                    EnsureSocketOpen(state);
                    if (isAudio && Volatile.Read(ref state.StopRequested) != 0)
                    {
                        return false;
                    }

                    Task sendTask = state.Socket.SendAsync(
                        payload,
                        messageType,
                        true,
                        linkedCancellation.Token);
                    Task completedTask = await Task.WhenAny(
                        sendTask,
                        Task.Delay(_sendTimeoutMilliseconds)).ConfigureAwait(false);
                    if (completedTask != sendTask)
                    {
                        linkedCancellation.Cancel();
                        TryAbort(state.Socket);
                        ObserveFault(sendTask);
                        throw new TimeoutException("Timed out sending STT data.");
                    }

                    await sendTask.ConfigureAwait(false);
                    return true;
                }
                finally
                {
                    state.SendLock.Release();
                }
            }
        }

        private async Task CloseOutputAsync(SttConnectionState state)
        {
            bool lockTaken = await state.SendLock.WaitAsync(
                _sendTimeoutMilliseconds).ConfigureAwait(false);
            if (!lockTaken)
            {
                throw new TimeoutException("Timed out waiting to close the STT transport.");
            }

            try
            {
                Task closeTask = state.Socket.CloseOutputAsync(
                    WebSocketCloseStatus.NormalClosure,
                    "client closing",
                    CancellationToken.None);
                Task completedTask = await Task.WhenAny(
                    closeTask,
                    Task.Delay(_sendTimeoutMilliseconds)).ConfigureAwait(false);
                if (completedTask != closeTask)
                {
                    TryAbort(state.Socket);
                    ObserveFault(closeTask);
                    throw new TimeoutException("Timed out closing the STT transport.");
                }

                await closeTask.ConfigureAwait(false);
            }
            finally
            {
                state.SendLock.Release();
            }
        }

        private void ReportTerminal(
            SttConnectionState state,
            SttTransportTerminatedEventArgs eventArgs)
        {
            if (state == null ||
                eventArgs == null ||
                Interlocked.CompareExchange(ref state.TerminalReported, 1, 0) != 0)
            {
                return;
            }

            Volatile.Write(ref state.AcceptingAudio, 0);
            state.StoppedSignal.TrySetResult(false);
            CancelLifetime(state);
            Terminated?.Invoke(this, eventArgs);
        }

        private async Task CleanupFailedConnectionAsync(SttConnectionState state)
        {
            Volatile.Write(ref state.CloseRequested, 1);
            Volatile.Write(ref state.AcceptingAudio, 0);
            CancelLifetime(state);
            TryAbort(state.Socket);
            await AwaitLoopCompletionAsync(
                state.AudioPumpTask,
                state.ReceiveLoopTask).ConfigureAwait(false);
            state.Socket.Dispose();
            state.SendLock.Dispose();
            state.LifetimeCancellation.Dispose();
            state.AudioSignal.Dispose();
            state.StoppedSignal.TrySetResult(false);
            lock (_sync)
            {
                if (ReferenceEquals(_connection, state))
                {
                    _connection = null;
                }
            }
        }

        private SttConnectionState GetCurrentConnection()
        {
            lock (_sync)
            {
                return _connection;
            }
        }

        private void EnsureCanQueueAudio(SttConnectionState state)
        {
            EnsureSocketOpen(state);
            if (Volatile.Read(ref state.Established) == 0 ||
                Volatile.Read(ref state.AcceptingAudio) == 0 ||
                Volatile.Read(ref state.StopRequested) != 0)
            {
                throw new InvalidOperationException("The STT transport is not accepting audio.");
            }
        }

        private static void EnsureSocketOpen(SttConnectionState state)
        {
            if (state == null ||
                Volatile.Read(ref state.CloseRequested) != 0 ||
                state.Socket.State != WebSocketState.Open)
            {
                throw new InvalidOperationException("The STT transport is not connected.");
            }
        }

        private static string BuildRemoteCloseMessage(
            WebSocketCloseStatus? closeStatus,
            string closeStatusDescription)
        {
            string status = closeStatus.HasValue
                ? closeStatus.Value.ToString()
                : "without a close status";
            return string.IsNullOrWhiteSpace(closeStatusDescription)
                ? "STT server closed the transport " + status + "."
                : string.Format(
                    "STT server closed the transport {0}: {1}",
                    status,
                    closeStatusDescription);
        }

        private static void CancelLifetime(SttConnectionState state)
        {
            try
            {
                state.LifetimeCancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private static void TryAbort(ISttWebSocket socket)
        {
            try
            {
                socket.Abort();
            }
            catch
            {
            }
        }

        private static void ObserveFault(Task task)
        {
            task.ContinueWith(
                completed => { var ignored = completed.Exception; },
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        private sealed class SttConnectionState
        {
            public SttConnectionState(ISttWebSocket socket, string sessionId)
            {
                Socket = socket ?? throw new ArgumentNullException(nameof(socket));
                SessionId = sessionId ?? string.Empty;
            }

            public ISttWebSocket Socket { get; }
            public string SessionId { get; }
            public SemaphoreSlim SendLock { get; } = new SemaphoreSlim(1, 1);
            public CancellationTokenSource LifetimeCancellation { get; } = new CancellationTokenSource();
            public TaskCompletionSource<bool> StoppedSignal { get; } =
                new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            public TaskCompletionSource<bool> CloseCompleted { get; } =
                new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            public TaskCompletionSource<bool> AudioPumpStoppedForStop { get; } =
                new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            public object AudioQueueLock { get; } = new object();
            public Queue<SttAudioFrame> AudioQueue { get; } = new Queue<SttAudioFrame>();
            public SemaphoreSlim AudioSignal { get; } = new SemaphoreSlim(0);
            public Task AudioPumpTask { get; set; }
            public Task ReceiveLoopTask { get; set; }
            public int QueuedAudioBytes { get; set; }
            public int Established;
            public int AcceptingAudio = 1;
            public int StopRequested;
            public int CloseRequested;
            public int CloseStarted;
            public int TerminalReported;
            public int AudioFramesDroppedForStop;
            public int AudioBytesDroppedForStop;
        }

        private sealed class SttAudioFrame
        {
            public SttAudioFrame(byte[] buffer, int bytesRecorded)
            {
                Buffer = buffer;
                BytesRecorded = bytesRecorded;
            }

            public byte[] Buffer { get; }
            public int BytesRecorded { get; }
        }
    }
}
