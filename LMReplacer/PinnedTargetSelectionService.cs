using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace LMReplacer
{
    internal sealed class PinnedTargetSelectionResult
    {
        public PinnedTargetSelectionResult(IntPtr windowHandle, Point clickPointOnScreen)
        {
            WindowHandle = windowHandle;
            ClickPointOnScreen = clickPointOnScreen;
        }

        public IntPtr WindowHandle { get; }

        public Point ClickPointOnScreen { get; }
    }

    internal sealed class PinnedTargetSelectionService : IDisposable
    {
        private const int WH_MOUSE_LL = 14;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_RBUTTONDOWN = 0x0204;

        private readonly LowLevelMouseProc _hookCallback;
        private readonly List<IntPtr> _ignoredHandles = new List<IntPtr>();
        private TaskCompletionSource<PinnedTargetSelectionResult> _completionSource;
        private IntPtr _hookHandle;
        private bool _disposed;

        public PinnedTargetSelectionService()
        {
            _hookCallback = HookCallback;
        }

        private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

        public Task<PinnedTargetSelectionResult> SelectNextLeftClickAsync(params IntPtr[] ignoredHandles)
        {
            ThrowIfDisposed();

            CancelSelection();
            _ignoredHandles.Clear();
            if (ignoredHandles != null)
            {
                _ignoredHandles.AddRange(ignoredHandles);
            }

            _completionSource = new TaskCompletionSource<PinnedTargetSelectionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            _hookHandle = SetWindowsHookEx(WH_MOUSE_LL, _hookCallback, GetCurrentModuleHandle(), 0);
            if (_hookHandle == IntPtr.Zero)
            {
                _completionSource = null;
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not install mouse hook for pinned target selection.");
            }

            return _completionSource.Task;
        }

        public void CancelSelection()
        {
            TaskCompletionSource<PinnedTargetSelectionResult> completionSource = _completionSource;
            UninstallHook();
            _completionSource = null;
            completionSource?.TrySetResult(null);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            CancelSelection();
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0)
                {
                    int message = wParam.ToInt32();
                    if (message == WM_LBUTTONDOWN)
                    {
                        MSLLHOOKSTRUCT hookData = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                        Point clickPoint = new Point(hookData.Point.X, hookData.Point.Y);
                        IntPtr targetHandle = WindowManager.GetTopLevelWindowAtPoint(clickPoint, _ignoredHandles.ToArray());
                        if (targetHandle != IntPtr.Zero)
                        {
                            CompleteSelection(new PinnedTargetSelectionResult(targetHandle, clickPoint));
                        }
                    }
                    else if (message == WM_RBUTTONDOWN)
                    {
                        CompleteSelection(null);
                    }
                }
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Pinned Target Selection Failed", ex.ToString());
                CompleteSelection(null);
            }

            return CallNextHookEx(_hookHandle, nCode, wParam, lParam);
        }

        private void CompleteSelection(PinnedTargetSelectionResult result)
        {
            TaskCompletionSource<PinnedTargetSelectionResult> completionSource = _completionSource;
            UninstallHook();
            _completionSource = null;
            completionSource?.TrySetResult(result);
        }

        private void UninstallHook()
        {
            if (_hookHandle == IntPtr.Zero)
            {
                return;
            }

            UnhookWindowsHookEx(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(GetType().FullName);
            }
        }

        private static IntPtr GetCurrentModuleHandle()
        {
            using (Process process = Process.GetCurrentProcess())
            using (ProcessModule module = process.MainModule)
            {
                return GetModuleHandle(module.ModuleName);
            }
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSLLHOOKSTRUCT
        {
            public POINT Point;
            public uint MouseData;
            public uint Flags;
            public uint Time;
            public IntPtr ExtraInfo;
        }
    }
}
