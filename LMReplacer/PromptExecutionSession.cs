using System;
using System.Collections.Generic;
using System.Threading;

namespace LMReplacer
{
    internal enum PromptExecutionSessionState
    {
        Active = 0,
        Committing = 1,
        Completed = 2,
        Canceled = 3
    }

    internal enum PromptExecutionCancellationReason
    {
        None = 0,
        Superseded = 1,
        PopupClosed = 2,
        ApplicationShutdown = 3,
        MainPanelClosed = 4
    }

    internal sealed class PromptExecutionSession
    {
        private readonly CancellationTokenSource _cancellationSource = new CancellationTokenSource();
        private int _state = (int)PromptExecutionSessionState.Active;
        private int _cancellationReason = (int)PromptExecutionCancellationReason.None;

        public PromptExecutionSession()
        {
            Id = Guid.NewGuid();
        }

        public Guid Id { get; }

        public CancellationToken CancellationToken => _cancellationSource.Token;

        public PromptExecutionSessionState State =>
            (PromptExecutionSessionState)Volatile.Read(ref _state);

        public PromptExecutionCancellationReason CancellationReason =>
            (PromptExecutionCancellationReason)Volatile.Read(ref _cancellationReason);

        public bool IsActive => State == PromptExecutionSessionState.Active;

        public bool IsCanceled => State == PromptExecutionSessionState.Canceled;

        public bool BeginCommit()
        {
            while (true)
            {
                PromptExecutionSessionState state = State;
                if (state == PromptExecutionSessionState.Committing)
                {
                    return true;
                }

                if (state != PromptExecutionSessionState.Active)
                {
                    return false;
                }

                if (Interlocked.CompareExchange(
                        ref _state,
                        (int)PromptExecutionSessionState.Committing,
                        (int)PromptExecutionSessionState.Active) == (int)PromptExecutionSessionState.Active)
                {
                    return true;
                }
            }
        }

        public bool Cancel(PromptExecutionCancellationReason reason)
        {
            return CancelCore(reason, false);
        }

        public bool ForceCancel(PromptExecutionCancellationReason reason)
        {
            return CancelCore(reason, true);
        }

        public void Complete()
        {
            while (true)
            {
                PromptExecutionSessionState state = State;
                if (state == PromptExecutionSessionState.Completed ||
                    state == PromptExecutionSessionState.Canceled)
                {
                    return;
                }

                if (Interlocked.CompareExchange(
                        ref _state,
                        (int)PromptExecutionSessionState.Completed,
                        (int)state) == (int)state)
                {
                    return;
                }
            }
        }

        public void ThrowIfCancellationRequested()
        {
            _cancellationSource.Token.ThrowIfCancellationRequested();
            if (State == PromptExecutionSessionState.Canceled)
            {
                throw new OperationCanceledException(
                    $"Prompt execution session {Id} was canceled.",
                    _cancellationSource.Token);
            }
        }

        private bool CancelCore(PromptExecutionCancellationReason reason, bool force)
        {
            while (true)
            {
                PromptExecutionSessionState state = State;
                if (state == PromptExecutionSessionState.Canceled ||
                    state == PromptExecutionSessionState.Completed ||
                    (!force && state == PromptExecutionSessionState.Committing))
                {
                    return false;
                }

                if (Interlocked.CompareExchange(
                        ref _state,
                        (int)PromptExecutionSessionState.Canceled,
                        (int)state) != (int)state)
                {
                    continue;
                }

                Interlocked.Exchange(ref _cancellationReason, (int)reason);
                try
                {
                    _cancellationSource.Cancel();
                }
                catch (AggregateException ex)
                {
                    LoggingService.AppendToLog(
                        "Prompt Execution Cancellation Callback Error",
                        $"Session: {Id}\nReason: {reason}\n{ex}");
                }

                LoggingService.AppendToLog(
                    "Prompt Execution Canceled",
                    $"Session: {Id}\nReason: {reason}\nPreviousState: {state}");
                return true;
            }
        }
    }

    internal sealed class PromptExecutionSessionManager
    {
        private readonly object _sync = new object();
        private readonly HashSet<PromptExecutionSession> _sessions =
            new HashSet<PromptExecutionSession>();
        private PromptExecutionSession _current;
        private bool _isShuttingDown;
        private PromptExecutionCancellationReason _shutdownReason =
            PromptExecutionCancellationReason.ApplicationShutdown;

        public PromptExecutionSession Begin()
        {
            var next = new PromptExecutionSession();
            PromptExecutionSession previous;
            bool cancelImmediately;
            lock (_sync)
            {
                cancelImmediately = _isShuttingDown;
                previous = cancelImmediately ? null : _current;
                if (!cancelImmediately)
                {
                    _current = next;
                    _sessions.Add(next);
                }
            }

            if (cancelImmediately)
            {
                next.ForceCancel(_shutdownReason);
                return next;
            }

            previous?.Cancel(PromptExecutionCancellationReason.Superseded);
            return next;
        }

        public bool IsCurrent(PromptExecutionSession session)
        {
            if (session == null)
            {
                return false;
            }

            lock (_sync)
            {
                return ReferenceEquals(_current, session);
            }
        }

        public void Complete(PromptExecutionSession session)
        {
            if (session == null)
            {
                return;
            }

            session.Complete();
            lock (_sync)
            {
                _sessions.Remove(session);
                if (ReferenceEquals(_current, session))
                {
                    _current = null;
                }
            }
        }

        public void ForceCancelAll(PromptExecutionCancellationReason reason)
        {
            PromptExecutionSession[] sessions;
            lock (_sync)
            {
                _isShuttingDown = true;
                _shutdownReason = reason;
                sessions = new PromptExecutionSession[_sessions.Count];
                _sessions.CopyTo(sessions);
                _sessions.Clear();
                _current = null;
            }

            foreach (PromptExecutionSession session in sessions)
            {
                session.ForceCancel(reason);
            }
        }
    }
}
