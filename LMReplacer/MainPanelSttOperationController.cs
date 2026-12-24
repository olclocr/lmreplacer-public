using System;
using System.Threading.Tasks;

namespace LMReplacer
{
    internal enum MainPanelSttOperationMode
    {
        Assist,
        SpeechParameter
    }

    internal sealed class MainPanelSttOperationController
    {
        private readonly object _syncRoot;

        private PromptExecutionSession _operation;
        private MainPanelState _state = MainPanelState.Idle;
        private MainPanelSttOperationMode _mode = MainPanelSttOperationMode.Assist;
        private TaskCompletionSource<string> _speechCaptureCompletion;
        private bool _isFailureHandling;

        public MainPanelSttOperationController(object syncRoot)
        {
            _syncRoot = syncRoot ?? throw new ArgumentNullException(nameof(syncRoot));
        }

        public MainPanelState State
        {
            get { lock (_syncRoot) return _state; }
        }

        public PromptExecutionSession TryReserve(
            bool isClosing,
            bool isDisposed,
            bool isUserActionRunning,
            bool allowDuringUserAction,
            MainPanelSttOperationMode mode,
            TaskCompletionSource<string> speechCaptureCompletion)
        {
            lock (_syncRoot)
            {
                if (isClosing || isDisposed || _state != MainPanelState.Idle ||
                    (isUserActionRunning && !allowDuringUserAction) || _operation != null)
                {
                    return null;
                }

                _operation = new PromptExecutionSession();
                _state = MainPanelState.Connecting;
                _mode = mode;
                _speechCaptureCompletion = speechCaptureCompletion;
                _isFailureHandling = false;
                return _operation;
            }
        }

        public PromptExecutionSession GetCurrent()
        {
            lock (_syncRoot) return _operation;
        }

        public bool IsCurrent(PromptExecutionSession operation)
        {
            if (operation == null) return false;
            lock (_syncRoot) return ReferenceEquals(_operation, operation);
        }

        public bool TrySetState(PromptExecutionSession operation, MainPanelState nextState)
        {
            if (operation == null) return false;
            lock (_syncRoot)
            {
                if (!ReferenceEquals(_operation, operation)) return false;
                _state = nextState;
                return true;
            }
        }

        public bool IsSpeechParameterCapture(PromptExecutionSession operation)
        {
            if (operation == null) return false;
            lock (_syncRoot) return ReferenceEquals(_operation, operation) && _mode == MainPanelSttOperationMode.SpeechParameter;
        }

        public TaskCompletionSource<string> GetSpeechCompletion(PromptExecutionSession operation)
        {
            lock (_syncRoot)
            {
                return ReferenceEquals(_operation, operation) && _mode == MainPanelSttOperationMode.SpeechParameter
                    ? _speechCaptureCompletion
                    : null;
            }
        }

        public bool TryBeginFailure(PromptExecutionSession operation)
        {
            if (operation == null) return false;
            lock (_syncRoot)
            {
                if (!ReferenceEquals(_operation, operation) || _isFailureHandling) return false;
                _isFailureHandling = true;
                _state = MainPanelState.Stopping;
                return true;
            }
        }

        public bool Complete(PromptExecutionSession operation, out TaskCompletionSource<string> speechCaptureCompletion)
        {
            speechCaptureCompletion = null;
            if (operation == null) return false;
            lock (_syncRoot)
            {
                if (!ReferenceEquals(_operation, operation)) return false;
                speechCaptureCompletion = _speechCaptureCompletion;
                _operation = null;
                _mode = MainPanelSttOperationMode.Assist;
                _speechCaptureCompletion = null;
                _isFailureHandling = false;
                _state = MainPanelState.Idle;
                return true;
            }
        }
    }
}
