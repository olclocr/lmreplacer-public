using System;
using System.Diagnostics;

namespace LMReplacer
{
    internal sealed class MainPanelPinnedTargetResolver
    {
        private const int LookupIntervalMilliseconds = 500;

        private IntPtr _cachedTargetHandle;
        private DateTime _lastLookupAtUtc = DateTime.MinValue;

        public PinnedTargetWindowState Resolve(
            MainPanelSettings settings,
            MainPanelExternalTargetContext lastExternalTarget,
            out IntPtr targetHandle,
            out IntPtr foregroundWindow)
        {
            targetHandle = IntPtr.Zero;
            foregroundWindow = IntPtr.Zero;
            if (settings == null || string.IsNullOrWhiteSpace(settings.PinnedTargetProcessName))
            {
                Invalidate();
                return PinnedTargetWindowState.Invalid;
            }

            IntPtr candidateHandle = _cachedTargetHandle;
            if (!WindowManager.DoesWindowMatchIdentityOnAnyDesktop(candidateHandle, settings.PinnedTargetProcessName, settings.PinnedTargetWindowTitle))
            {
                candidateHandle = IntPtr.Zero;
                _cachedTargetHandle = IntPtr.Zero;
            }

            DateTime utcNow = DateTime.UtcNow;
            if (candidateHandle == IntPtr.Zero &&
                (utcNow - _lastLookupAtUtc).TotalMilliseconds >= LookupIntervalMilliseconds)
            {
                _lastLookupAtUtc = utcNow;
                candidateHandle = WindowManager.FindTopLevelWindowOnAnyDesktop(settings.PinnedTargetProcessName, settings.PinnedTargetWindowTitle);
                _cachedTargetHandle = candidateHandle;
            }

            if (candidateHandle == IntPtr.Zero)
            {
                return PinnedTargetWindowState.Invalid;
            }

            targetHandle = candidateHandle;
            if (!WindowManager.IsWindowAvailableOnCurrentDesktop(targetHandle))
            {
                return PinnedTargetWindowState.NotOnCurrentDesktop;
            }

            if (WindowManager.IsIconic(targetHandle))
            {
                return PinnedTargetWindowState.Minimized;
            }

            foregroundWindow = WindowManager.GetTopLevelWindow(WindowManager.GetForegroundWindow());
            int targetProcessId = WindowManager.GetWindowProcessId(targetHandle);
            int foregroundProcessId = WindowManager.GetWindowProcessId(foregroundWindow);
            if (foregroundProcessId == Process.GetCurrentProcess().Id &&
                lastExternalTarget != null &&
                !lastExternalTarget.IsEmpty)
            {
                IntPtr lastExternalRoot = WindowManager.GetTopLevelWindow(lastExternalTarget.WindowHandle);
                if (lastExternalRoot != IntPtr.Zero)
                {
                    foregroundWindow = lastExternalRoot;
                    foregroundProcessId = WindowManager.GetWindowProcessId(foregroundWindow);
                }
            }

            return foregroundWindow == targetHandle ||
                   (targetProcessId > 0 && targetProcessId == foregroundProcessId)
                ? PinnedTargetWindowState.Selected
                : PinnedTargetWindowState.Unselected;
        }

        public void Cache(IntPtr targetHandle)
        {
            _cachedTargetHandle = WindowManager.GetTopLevelWindow(targetHandle);
            _lastLookupAtUtc = DateTime.UtcNow;
        }

        public void Invalidate()
        {
            _cachedTargetHandle = IntPtr.Zero;
            _lastLookupAtUtc = DateTime.MinValue;
        }
    }
}
