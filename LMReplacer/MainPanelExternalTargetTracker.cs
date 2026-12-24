using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace LMReplacer
{
    internal sealed class MainPanelExternalTargetTracker
    {
        private const int RestoreStabilizationDelayMilliseconds = 80;

        private readonly int _currentProcessId;
        private IntPtr _lastExternalWindowHandle;
        private IntPtr _lastExternalFocusedHandle;

        public MainPanelExternalTargetTracker()
            : this(Process.GetCurrentProcess().Id)
        {
        }

        internal MainPanelExternalTargetTracker(int currentProcessId)
        {
            _currentProcessId = currentProcessId;
        }

        public void CaptureCurrentExternalContext()
        {
            IntPtr foregroundWindow = WindowManager.GetForegroundWindow();
            if (foregroundWindow == IntPtr.Zero ||
                WindowManager.GetWindowProcessId(foregroundWindow) == _currentProcessId)
            {
                return;
            }

            _lastExternalWindowHandle = foregroundWindow;
            _lastExternalFocusedHandle = WindowManager.GetFocusedControlHandle();
        }

        public MainPanelExternalTargetContext Snapshot()
        {
            if (_lastExternalWindowHandle == IntPtr.Zero)
            {
                return null;
            }

            return new MainPanelExternalTargetContext(
                _lastExternalWindowHandle,
                _lastExternalFocusedHandle);
        }

        public async Task<bool> RestoreAsync(MainPanelExternalTargetContext target)
        {
            if (target == null || target.IsEmpty)
            {
                return false;
            }

            bool restored = WindowManager.TryRestoreForegroundWindow(
                target.WindowHandle,
                target.FocusedControlHandle);
            if (restored)
            {
                await Task.Delay(RestoreStabilizationDelayMilliseconds).ConfigureAwait(false);
            }

            bool active = restored && WindowManager.IsPasteTargetActive(target.WindowHandle, target.FocusedControlHandle);
            if (!active)
            {
                LoggingService.AppendToLog("Main Panel Target Restore Failed",
                    $"Expected window: {target.WindowHandle}; expected control: {target.FocusedControlHandle}; " +
                    $"foreground: {WindowManager.GetForegroundWindow()}; focused control: {WindowManager.GetFocusedControlHandle()}");
            }
            return active;
        }
    }
}
