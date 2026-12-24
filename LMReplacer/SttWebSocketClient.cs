using System;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;

namespace LMReplacer
{
    public sealed partial class SttWebSocketClient : IDisposable
    {
        internal const int DefaultMaxQueuedAudioBytes = 64000;
        internal const int DefaultSendTimeoutMilliseconds = 5000;
        internal const int DefaultLoopCompletionTimeoutMilliseconds = 2000;
        internal const int DefaultDisposeTimeoutMilliseconds = 5000;

        private readonly object _sync = new object();
        private readonly Func<ISttWebSocket> _socketFactory;
        private readonly int _maxQueuedAudioBytes;
        private readonly int _sendTimeoutMilliseconds;
        private readonly int _loopCompletionTimeoutMilliseconds;
        private readonly int _disposeTimeoutMilliseconds;
        private SttConnectionState _connection;
        private int _disposeStarted;

        public SttWebSocketClient()
            : this(
                () => new ClientWebSocketAdapter(),
                DefaultMaxQueuedAudioBytes,
                DefaultSendTimeoutMilliseconds,
                DefaultLoopCompletionTimeoutMilliseconds,
                DefaultDisposeTimeoutMilliseconds)
        {
        }

        internal SttWebSocketClient(
            Func<ISttWebSocket> socketFactory,
            int maxQueuedAudioBytes,
            int sendTimeoutMilliseconds)
            : this(
                socketFactory,
                maxQueuedAudioBytes,
                sendTimeoutMilliseconds,
                DefaultLoopCompletionTimeoutMilliseconds,
                DefaultDisposeTimeoutMilliseconds)
        {
        }

        internal SttWebSocketClient(
            Func<ISttWebSocket> socketFactory,
            int maxQueuedAudioBytes,
            int sendTimeoutMilliseconds,
            int loopCompletionTimeoutMilliseconds,
            int disposeTimeoutMilliseconds)
        {
            _socketFactory = socketFactory ?? throw new ArgumentNullException(nameof(socketFactory));
            if (maxQueuedAudioBytes <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxQueuedAudioBytes));
            }

            if (sendTimeoutMilliseconds <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(sendTimeoutMilliseconds));
            }

            if (loopCompletionTimeoutMilliseconds <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(loopCompletionTimeoutMilliseconds));
            }

            if (disposeTimeoutMilliseconds <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(disposeTimeoutMilliseconds));
            }

            _maxQueuedAudioBytes = maxQueuedAudioBytes;
            _sendTimeoutMilliseconds = sendTimeoutMilliseconds;
            _loopCompletionTimeoutMilliseconds = loopCompletionTimeoutMilliseconds;
            _disposeTimeoutMilliseconds = disposeTimeoutMilliseconds;
        }

        public event EventHandler<string> PartialTextReceived;
        public event EventHandler<string> FinalTextReceived;
        public event EventHandler<string> StatusReceived;
        public event EventHandler<string> ErrorReceived;
        public event EventHandler<SttTransportTerminatedEventArgs> Terminated;

        public async Task ConnectAsync(
            Uri uri,
            SttStartMessage startMessage,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            ThrowIfDisposed();
            if (uri == null)
            {
                throw new ArgumentNullException(nameof(uri));
            }

            if (startMessage == null)
            {
                throw new ArgumentNullException(nameof(startMessage));
            }

            await CloseAsync().ConfigureAwait(false);

            var state = new SttConnectionState(
                _socketFactory(),
                startMessage.SessionId);
            lock (_sync)
            {
                ThrowIfDisposed();
                _connection = state;
            }

            try
            {
                await state.Socket.ConnectAsync(uri, cancellationToken).ConfigureAwait(false);
                await SendJsonFrameAsync(state, startMessage, false, cancellationToken).ConfigureAwait(false);
                Volatile.Write(ref state.Established, 1);
                state.AudioPumpTask = PumpAudioAsync(state);
                state.ReceiveLoopTask = ReceiveLoopAsync(state);
            }
            catch
            {
                await CleanupFailedConnectionAsync(state).ConfigureAwait(false);
                throw;
            }
        }

        public void QueueAudio(byte[] buffer, int bytesRecorded)
        {
            ThrowIfDisposed();
            if (buffer == null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }

            if (bytesRecorded <= 0 || bytesRecorded > buffer.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(bytesRecorded));
            }

            SttConnectionState state = GetCurrentConnection();
            EnsureCanQueueAudio(state);

            InvalidOperationException overflowException = null;
            lock (state.AudioQueueLock)
            {
                EnsureCanQueueAudio(state);
                if (state.QueuedAudioBytes + bytesRecorded > _maxQueuedAudioBytes)
                {
                    Volatile.Write(ref state.AcceptingAudio, 0);
                    overflowException = new InvalidOperationException(
                        string.Format(
                            "STT audio backlog exceeded {0} bytes.",
                            _maxQueuedAudioBytes));
                }
                else
                {
                    state.AudioQueue.Enqueue(new SttAudioFrame(buffer, bytesRecorded));
                    state.QueuedAudioBytes += bytesRecorded;
                    state.AudioSignal.Release();
                }
            }

            if (overflowException == null)
            {
                return;
            }

            ReportTerminal(
                state,
                new SttTransportTerminatedEventArgs(
                    state.SessionId,
                    SttTransportTerminalReason.AudioBacklogOverflow,
                    overflowException.Message,
                    false,
                    overflowException));
            throw overflowException;
        }

        public async Task<SttStopRequestResult> RequestStopAsync(
            string sessionId,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (string.IsNullOrWhiteSpace(sessionId))
            {
                return new SttStopRequestResult();
            }

            SttConnectionState state = GetCurrentConnection();
            EnsureSocketOpen(state);
            Volatile.Write(ref state.StopRequested, 1);
            Volatile.Write(ref state.AcceptingAudio, 0);

            int droppedFrames = 0;
            int droppedBytes = 0;
            lock (state.AudioQueueLock)
            {
                while (state.AudioQueue.Count > 0)
                {
                    SttAudioFrame frame = state.AudioQueue.Dequeue();
                    droppedFrames++;
                    droppedBytes += frame.BytesRecorded;
                }

                state.QueuedAudioBytes = 0;
                state.AudioSignal.Release();
            }

            await state.AudioPumpStoppedForStop.Task.ConfigureAwait(false);
            await SendJsonFrameAsync(
                state,
                new SttStopMessage { SessionId = sessionId },
                false,
                cancellationToken).ConfigureAwait(false);

            return new SttStopRequestResult
            {
                DroppedAudioFrames = droppedFrames + Volatile.Read(ref state.AudioFramesDroppedForStop),
                DroppedAudioBytes = droppedBytes + Volatile.Read(ref state.AudioBytesDroppedForStop)
            };
        }

        public async Task<bool> WaitForStoppedAsync(
            int timeoutMilliseconds,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            SttConnectionState state = GetCurrentConnection();
            if (state == null)
            {
                return false;
            }

            Task delayTask = Task.Delay(timeoutMilliseconds, cancellationToken);
            Task completedTask = await Task.WhenAny(state.StoppedSignal.Task, delayTask).ConfigureAwait(false);
            if (completedTask != state.StoppedSignal.Task)
            {
                return false;
            }

            try
            {
                return await state.StoppedSignal.Task.ConfigureAwait(false);
            }
            catch
            {
                return false;
            }
        }

        public async Task CloseAsync()
        {
            SttConnectionState state = GetCurrentConnection();
            if (state == null)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref state.CloseStarted, 1, 0) != 0)
            {
                await state.CloseCompleted.Task.ConfigureAwait(false);
                return;
            }

            Exception closeException = null;
            try
            {
                Volatile.Write(ref state.CloseRequested, 1);
                Volatile.Write(ref state.AcceptingAudio, 0);
                state.StoppedSignal.TrySetResult(false);
                CancelLifetime(state);

                try
                {
                    if (state.Socket.State == WebSocketState.Open ||
                        state.Socket.State == WebSocketState.CloseReceived)
                    {
                        await CloseOutputAsync(state).ConfigureAwait(false);
                    }
                }
                catch (Exception ex)
                {
                    closeException = ex;
                }

                TryAbort(state.Socket);
                bool loopsCompleted = await AwaitLoopCompletionAsync(
                    state.AudioPumpTask,
                    state.ReceiveLoopTask).ConfigureAwait(false);
                if (!loopsCompleted && closeException == null)
                {
                    closeException = new TimeoutException(
                        "Timed out waiting for STT transport loops to stop after abort.");
                }

                state.Socket.Dispose();
                state.SendLock.Dispose();
                state.LifetimeCancellation.Dispose();
                state.AudioSignal.Dispose();

                lock (_sync)
                {
                    if (ReferenceEquals(_connection, state))
                    {
                        _connection = null;
                    }
                }

                if (Volatile.Read(ref state.Established) != 0)
                {
                    ReportTerminal(
                        state,
                        new SttTransportTerminatedEventArgs(
                            state.SessionId,
                            SttTransportTerminalReason.LocalClose,
                            closeException == null
                                ? "STT transport closed locally."
                                : "STT transport closed locally after a close failure.",
                            true,
                            closeException));
                }
            }
            finally
            {
                state.CloseCompleted.TrySetResult(true);
            }
        }

        private async Task<bool> AwaitLoopCompletionAsync(Task firstTask, Task secondTask)
        {
            Task completionTask;
            if (firstTask == null)
            {
                completionTask = secondTask;
            }
            else if (secondTask == null)
            {
                completionTask = firstTask;
            }
            else
            {
                completionTask = Task.WhenAll(firstTask, secondTask);
            }

            if (completionTask == null)
            {
                return true;
            }

            Task completedTask = await Task.WhenAny(
                completionTask,
                Task.Delay(_loopCompletionTimeoutMilliseconds)).ConfigureAwait(false);
            if (completedTask != completionTask)
            {
                ObserveFault(completionTask);
                return false;
            }

            try
            {
                await completionTask.ConfigureAwait(false);
            }
            catch
            {
            }

            return true;
        }

        private void ThrowIfDisposed()
        {
            if (Volatile.Read(ref _disposeStarted) != 0)
            {
                throw new ObjectDisposedException(nameof(SttWebSocketClient));
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposeStarted, 1) != 0)
            {
                return;
            }

            Task closeTask;
            try
            {
                closeTask = CloseAsync();
            }
            catch
            {
                return;
            }

            Task completedTask = Task.WhenAny(
                closeTask,
                Task.Delay(_disposeTimeoutMilliseconds)).GetAwaiter().GetResult();
            if (completedTask == closeTask)
            {
                try
                {
                    closeTask.GetAwaiter().GetResult();
                }
                catch
                {
                }

                return;
            }

            ObserveFault(closeTask);
        }
    }
}
