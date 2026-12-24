using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace LMReplacer
{
    public static class WindowManager
    {
        [return: MarshalAs(UnmanagedType.Bool)]
        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [ComImport]
        [Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IVirtualDesktopManager
        {
            [PreserveSig]
            int IsWindowOnCurrentVirtualDesktop(IntPtr topLevelWindow, out bool onCurrentDesktop);
            [PreserveSig]
            int GetWindowDesktopId(IntPtr topLevelWindow, out Guid desktopId);
            [PreserveSig]
            int MoveWindowToDesktop(IntPtr topLevelWindow, ref Guid desktopId);
        }

        [ComImport]
        [Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A")]
        private class VirtualDesktopManagerCom
        {
        }

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO lpgui);

        [DllImport("user32.dll")]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        public static extern bool BringWindowToTop(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

        [DllImport("kernel32.dll")]
        public static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        public static extern IntPtr SetFocus(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect lpRect);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowTextLength(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr hWnd, uint gaFlags);

        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(Point point);

        [DllImport("user32.dll")]
        private static extern IntPtr ChildWindowFromPointEx(IntPtr parent, Point point, uint flags);

        [DllImport("user32.dll")]
        private static extern bool ScreenToClient(IntPtr handle, ref Point point);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr handle, out NativeRect rect);

        [DllImport("user32.dll")]
        private static extern bool IsWindowEnabled(IntPtr handle);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SendMessageTimeout(IntPtr handle, uint message, IntPtr wParam, IntPtr lParam,
            uint flags, uint timeoutMilliseconds, out IntPtr result);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PostMessage(IntPtr handle, uint message, IntPtr wParam, IntPtr lParam);

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

        [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
        private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
        private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

        [StructLayout(LayoutKind.Sequential)]
        public struct GUITHREADINFO
        {
            public uint cbSize;
            public uint flags;
            public IntPtr hwndActive;
            public IntPtr hwndFocus;
            public IntPtr hwndCapture;
            public IntPtr hwndMenuOwner;
            public IntPtr hwndMoveSize;
            public IntPtr hwndCaret;
            public Rectangle rcCaret;
        }

        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);
        public static readonly IntPtr HWND_TOP = new IntPtr(0);
        public static readonly IntPtr HWND_BOTTOM = new IntPtr(1);

        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_NOOWNERZORDER = 0x0200;
        public const uint SWP_SHOWWINDOW = 0x0040;

        public const uint WM_COPY = 0x0301;
        public const int WM_MOUSEACTIVATE = 0x0021;
        public const uint WM_NCLBUTTONDOWN = 0x00A1;
        public const int WM_NCHITTEST = 0x0084;

        public const int HTCLIENT = 1;
        public const int HTCAPTION = 2;
        public const int HTLEFT = 10;
        public const int HTRIGHT = 11;
        public const int HTTOP = 12;
        public const int HTTOPLEFT = 13;
        public const int HTTOPRIGHT = 14;
        public const int HTBOTTOM = 15;
        public const int HTBOTTOMLEFT = 16;
        public const int HTBOTTOMRIGHT = 17;

        public const int MA_NOACTIVATE = 3;

        public const int SW_RESTORE = 9;

        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int WS_EX_NOACTIVATE = 0x08000000;
        public const int WS_EX_TRANSPARENT = 0x00000020;
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOPMOST = 0x00000008;
        private const int WS_EX_LAYERED = 0x00080000;
        private const int DWMWA_CLOAKED = 14;
        private const uint GA_ROOT = 2;

        private static readonly IVirtualDesktopManager VirtualDesktopManager = CreateVirtualDesktopManager();

        public static IntPtr GetFocusedControlHandle()
        {
            try
            {
                IntPtr foregroundWindow = GetForegroundWindow();
                if (foregroundWindow == IntPtr.Zero)
                {
                    return IntPtr.Zero;
                }

                uint remoteThreadId = GetWindowThreadProcessId(foregroundWindow, out _);
                GUITHREADINFO guiInfo = new GUITHREADINFO();
                guiInfo.cbSize = (uint)Marshal.SizeOf(guiInfo);
                if (GetGUIThreadInfo(remoteThreadId, ref guiInfo))
                {
                    return guiInfo.hwndFocus;
                }
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("WindowManager Foreground Error", ex.Message);
            }

            return IntPtr.Zero;
        }

        public static int GetWindowProcessId(IntPtr hWnd)
        {
            if (hWnd == IntPtr.Zero)
            {
                return 0;
            }

            GetWindowThreadProcessId(hWnd, out uint processId);
            return unchecked((int)processId);
        }

        public static void BeginDragMove(IntPtr handle)
        {
            if (handle == IntPtr.Zero)
            {
                return;
            }

            ReleaseCapture();
            SendMessage(handle, WM_NCLBUTTONDOWN, new IntPtr(HTCAPTION), IntPtr.Zero);
        }

        public static void BeginResize(IntPtr handle, int hitTestCode)
        {
            if (handle == IntPtr.Zero)
            {
                return;
            }

            ReleaseCapture();
            SendMessage(handle, WM_NCLBUTTONDOWN, new IntPtr(hitTestCode), IntPtr.Zero);
        }

        public static void SetTopmost(IntPtr handle, bool preserveOwnerZOrder = false)
        {
            if (handle == IntPtr.Zero)
            {
                return;
            }

            uint flags = SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE;
            if (preserveOwnerZOrder) flags |= SWP_NOOWNERZORDER;
            SetWindowPos(handle, HWND_TOPMOST, 0, 0, 0, 0, flags);
        }

        public static void SetTopmostAboveAll(IntPtr handle)
        {
            if (handle == IntPtr.Zero)
            {
                return;
            }

            uint flags = SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW | SWP_NOACTIVATE;
            SetWindowPos(handle, HWND_TOPMOST, 0, 0, 0, 0, flags);
            SetWindowPos(handle, HWND_TOP, 0, 0, 0, 0, flags);
        }

        public static void SetNotTopmost(IntPtr handle, bool preserveOwnerZOrder = false)
        {
            if (handle == IntPtr.Zero)
            {
                return;
            }

            uint flags = SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE;
            if (preserveOwnerZOrder) flags |= SWP_NOOWNERZORDER;
            SetWindowPos(handle, HWND_NOTOPMOST, 0, 0, 0, 0, flags);
        }

        public static void SetNotTopmostAboveNormal(IntPtr handle)
        {
            if (handle == IntPtr.Zero)
            {
                return;
            }

            uint flags = SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW | SWP_NOACTIVATE;
            SetWindowPos(handle, HWND_NOTOPMOST, 0, 0, 0, 0, flags);
            SetWindowPos(handle, HWND_TOP, 0, 0, 0, 0, flags);
        }

        public static void MoveWindowAbove(IntPtr handle, IntPtr targetHandle)
        {
            MoveWindowBehind(handle, targetHandle);
        }

        public static void MoveWindowBehind(IntPtr handle, IntPtr anchorHandle)
        {
            if (handle == IntPtr.Zero || anchorHandle == IntPtr.Zero)
            {
                return;
            }

            IntPtr normalizedAnchorHandle = GetTopLevelWindow(anchorHandle);
            if (normalizedAnchorHandle == IntPtr.Zero || normalizedAnchorHandle == handle)
            {
                return;
            }

            SetWindowPos(handle, normalizedAnchorHandle, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }

        public static void MovePopupBehindActiveWindow(IntPtr popupHandle, IntPtr triggerWindowHandle, IntPtr focusedControlHandle)
        {
            if (popupHandle == IntPtr.Zero)
            {
                return;
            }

            IntPtr popupRoot = GetTopLevelWindow(popupHandle);
            IntPtr anchorHandle = ResolveActiveTopLevelWindow(triggerWindowHandle, focusedControlHandle);
            if (anchorHandle == IntPtr.Zero || anchorHandle == popupRoot)
            {
                SetNotTopmost(popupHandle);
                SetWindowPos(popupHandle, HWND_TOP, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW | SWP_NOACTIVATE);
                return;
            }

            SetNotTopmost(popupHandle);
            SetWindowPos(popupHandle, anchorHandle, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW | SWP_NOACTIVATE);
            MoveRelatedProcessWindowsBehind(popupHandle, anchorHandle);
        }

        public static IntPtr ResolveActiveTopLevelWindow(IntPtr triggerWindowHandle, IntPtr focusedControlHandle)
        {
            IntPtr activeFromFocus = GetActiveTopLevelWindowForThread(focusedControlHandle);
            if (activeFromFocus != IntPtr.Zero)
            {
                return activeFromFocus;
            }

            IntPtr triggerRoot = GetTopLevelWindow(triggerWindowHandle);
            if (triggerRoot != IntPtr.Zero && IsWindow(triggerRoot))
            {
                return triggerRoot;
            }

            IntPtr foregroundRoot = GetTopLevelWindow(GetForegroundWindow());
            return foregroundRoot != IntPtr.Zero && IsWindow(foregroundRoot) ? foregroundRoot : IntPtr.Zero;
        }

        public static IntPtr GetTopLevelWindow(IntPtr handle)
        {
            if (handle == IntPtr.Zero)
            {
                return IntPtr.Zero;
            }

            IntPtr root = GetAncestor(handle, GA_ROOT);
            return root == IntPtr.Zero ? handle : root;
        }

        public static bool IsPasteTargetActive(IntPtr windowHandle, IntPtr focusedControlHandle)
        {
            try
            {
                IntPtr targetRoot = GetTopLevelWindow(windowHandle);
                if (targetRoot == IntPtr.Zero || !IsWindow(targetRoot))
                {
                    return false;
                }

                IntPtr foregroundRoot = GetTopLevelWindow(GetForegroundWindow());
                if (foregroundRoot != targetRoot)
                {
                    return false;
                }

                if (focusedControlHandle == IntPtr.Zero)
                {
                    return true;
                }

                return IsWindow(focusedControlHandle)
                    && GetFocusedControlHandle() == focusedControlHandle;
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Paste Target Check Error", ex.ToString());
                return false;
            }
        }

        public static IntPtr FindTopmostExternalNormalWindowAbove(IntPtr targetHandle)
        {
            IntPtr targetRoot = GetTopLevelWindow(targetHandle);
            if (targetRoot == IntPtr.Zero || !IsWindow(targetRoot))
            {
                return IntPtr.Zero;
            }

            int targetProcessId = GetWindowProcessId(targetRoot);
            IntPtr foundHandle = IntPtr.Zero;

            EnumWindows(
                delegate (IntPtr hWnd, IntPtr lParam)
                {
                    IntPtr rootHandle = GetTopLevelWindow(hWnd);
                    if (rootHandle == IntPtr.Zero)
                    {
                        return true;
                    }

                    if (rootHandle == targetRoot)
                    {
                        return false;
                    }

                    if (!IsTargetableTopLevelWindow(rootHandle) || IsWindowTopmost(rootHandle))
                    {
                        return true;
                    }

                    int processId = GetWindowProcessId(rootHandle);
                    if (processId <= 0 || processId == targetProcessId)
                    {
                        return true;
                    }

                    foundHandle = rootHandle;
                    return false;
                },
                IntPtr.Zero);

            return foundHandle;
        }

        public static IntPtr FindNearestExternalNormalWindowAboveTargetGroup(IntPtr targetHandle)
        {
            IntPtr targetRoot = GetTopLevelWindow(targetHandle);
            if (targetRoot == IntPtr.Zero || !IsWindow(targetRoot))
            {
                return IntPtr.Zero;
            }

            int targetProcessId = GetWindowProcessId(targetRoot);
            if (targetProcessId <= 0)
            {
                return IntPtr.Zero;
            }

            IntPtr nearestExternalAboveTarget = IntPtr.Zero;
            HashSet<IntPtr> visitedRoots = new HashSet<IntPtr>();

            EnumWindows(
                delegate (IntPtr hWnd, IntPtr lParam)
                {
                    IntPtr rootHandle = GetTopLevelWindow(hWnd);
                    if (rootHandle == IntPtr.Zero || !visitedRoots.Add(rootHandle))
                    {
                        return true;
                    }

                    int processId = GetWindowProcessId(rootHandle);
                    if (rootHandle == targetRoot || processId == targetProcessId)
                    {
                        return false;
                    }

                    if (!IsTargetableTopLevelWindow(rootHandle) || IsWindowTopmost(rootHandle))
                    {
                        return true;
                    }

                    if (processId > 0)
                    {
                        nearestExternalAboveTarget = rootHandle;
                    }

                    return true;
                },
                IntPtr.Zero);

            return nearestExternalAboveTarget;
        }

        public static bool IsExternalNormalTopLevelWindow(IntPtr windowHandle, int excludedProcessId)
        {
            IntPtr rootHandle = GetTopLevelWindow(windowHandle);
            if (rootHandle == IntPtr.Zero || !IsTargetableTopLevelWindow(rootHandle) || IsWindowTopmost(rootHandle))
            {
                return false;
            }

            int processId = GetWindowProcessId(rootHandle);
            return processId > 0 && (excludedProcessId <= 0 || processId != excludedProcessId);
        }

        public static void MoveRelatedProcessWindowsBehind(IntPtr popupHandle, IntPtr activeWindowHandle)
        {
            IntPtr popupRoot = GetTopLevelWindow(popupHandle);
            IntPtr activeRoot = GetTopLevelWindow(activeWindowHandle);
            if (popupRoot == IntPtr.Zero || activeRoot == IntPtr.Zero)
            {
                return;
            }

            int activeProcessId = GetWindowProcessId(activeRoot);
            if (activeProcessId <= 0)
            {
                return;
            }

            bool popupIsTopmost = IsWindowTopmost(popupRoot);
            HashSet<IntPtr> visitedRoots = new HashSet<IntPtr>();

            EnumWindows(
                delegate (IntPtr hWnd, IntPtr lParam)
                {
                    IntPtr rootHandle = GetTopLevelWindow(hWnd);
                    if (rootHandle == IntPtr.Zero ||
                        rootHandle == popupRoot ||
                        rootHandle == activeRoot ||
                        !visitedRoots.Add(rootHandle))
                    {
                        return true;
                    }

                    if (!IsTargetableTopLevelWindow(rootHandle))
                    {
                        return true;
                    }

                    if (GetWindowProcessId(rootHandle) != activeProcessId)
                    {
                        return true;
                    }

                    if (IsWindowTopmost(rootHandle) && !popupIsTopmost)
                    {
                        return true;
                    }

                    SetWindowPos(rootHandle, popupRoot, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                    return true;
                },
                IntPtr.Zero);
        }

        public static bool IsWindowAvailableOnCurrentDesktop(IntPtr windowHandle)
        {
            IntPtr topLevelHandle = GetTopLevelWindow(windowHandle);
            if (topLevelHandle == IntPtr.Zero || !IsWindow(topLevelHandle) || !IsWindowVisible(topLevelHandle))
            {
                return false;
            }

            if (IsWindowCloaked(topLevelHandle))
            {
                return false;
            }

            if (VirtualDesktopManager == null)
            {
                return true;
            }

            try
            {
                bool onCurrentDesktop;
                int result = VirtualDesktopManager.IsWindowOnCurrentVirtualDesktop(topLevelHandle, out onCurrentDesktop);
                return result != 0 || onCurrentDesktop;
            }
            catch
            {
                return true;
            }
        }

        public static bool TryGetWindowIdentity(IntPtr windowHandle, out string processName, out string windowTitle)
        {
            processName = string.Empty;
            windowTitle = string.Empty;

            IntPtr topLevelHandle = GetTopLevelWindow(windowHandle);
            if (topLevelHandle == IntPtr.Zero || !IsWindow(topLevelHandle))
            {
                return false;
            }

            int processId = GetWindowProcessId(topLevelHandle);
            if (processId <= 0)
            {
                return false;
            }

            try
            {
                using (Process process = Process.GetProcessById(processId))
                {
                    processName = process.ProcessName ?? string.Empty;
                }
            }
            catch
            {
                return false;
            }

            windowTitle = GetWindowTextValue(topLevelHandle);
            return !string.IsNullOrWhiteSpace(processName);
        }

        public static bool DoesWindowMatchIdentity(IntPtr windowHandle, string processName, string windowTitle)
        {
            return DoesWindowMatchIdentity(windowHandle, processName, windowTitle, true);
        }

        public static bool DoesWindowMatchIdentityOnAnyDesktop(IntPtr windowHandle, string processName, string windowTitle)
        {
            return DoesWindowMatchIdentity(windowHandle, processName, windowTitle, false);
        }

        private static bool DoesWindowMatchIdentity(IntPtr windowHandle, string processName, string windowTitle, bool requireCurrentDesktop)
        {
            if (string.IsNullOrWhiteSpace(processName))
            {
                return false;
            }

            IntPtr topLevelHandle = GetTopLevelWindow(windowHandle);
            if (topLevelHandle == IntPtr.Zero || !IsWindow(topLevelHandle))
            {
                return false;
            }

            if (requireCurrentDesktop && !IsWindowAvailableOnCurrentDesktop(topLevelHandle))
            {
                return false;
            }

            if (!TryGetWindowIdentity(topLevelHandle, out string currentProcessName, out string currentWindowTitle))
            {
                return false;
            }

            if (!string.Equals(currentProcessName, processName.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string normalizedWindowTitle = (windowTitle ?? string.Empty).Trim();
            return string.IsNullOrWhiteSpace(normalizedWindowTitle) ||
                   string.Equals(currentWindowTitle, normalizedWindowTitle, StringComparison.OrdinalIgnoreCase);
        }

        public static IntPtr FindTopLevelWindow(string processName, string windowTitle)
        {
            return FindTopLevelWindow(processName, windowTitle, true);
        }

        internal static List<IntPtr> FindTopLevelWindows(string processName)
        {
            var matches = new List<IntPtr>();
            if (string.IsNullOrWhiteSpace(processName)) return matches;
            EnumWindows((handle, state) =>
            {
                if (IsTargetableTopLevelWindow(handle, true) &&
                    TryGetWindowIdentity(handle, out string currentProcess, out string title) &&
                    string.Equals(currentProcess, processName, StringComparison.OrdinalIgnoreCase))
                    matches.Add(handle);
                return true;
            }, IntPtr.Zero);
            return matches;
        }

        public static IntPtr FindTopLevelWindowOnAnyDesktop(string processName, string windowTitle)
        {
            return FindTopLevelWindow(processName, windowTitle, false);
        }

        private static IntPtr FindTopLevelWindow(string processName, string windowTitle, bool requireCurrentDesktop)
        {
            if (string.IsNullOrWhiteSpace(processName))
            {
                return IntPtr.Zero;
            }

            string normalizedProcessName = processName.Trim();
            string normalizedWindowTitle = (windowTitle ?? string.Empty).Trim();
            IntPtr processOnlyMatch = IntPtr.Zero;
            IntPtr exactMatch = IntPtr.Zero;

            EnumWindows(
                delegate (IntPtr hWnd, IntPtr lParam)
                {
                    if (!IsTargetableTopLevelWindow(hWnd, requireCurrentDesktop))
                    {
                        return true;
                    }

                    if (!TryGetWindowIdentity(hWnd, out string currentProcessName, out string currentWindowTitle))
                    {
                        return true;
                    }

                    if (!string.Equals(currentProcessName, normalizedProcessName, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }

                    if (string.IsNullOrWhiteSpace(normalizedWindowTitle))
                    {
                        exactMatch = hWnd;
                        return false;
                    }

                    if (string.Equals(currentWindowTitle, normalizedWindowTitle, StringComparison.OrdinalIgnoreCase))
                    {
                        exactMatch = hWnd;
                        return false;
                    }

                    if (processOnlyMatch == IntPtr.Zero)
                    {
                        processOnlyMatch = hWnd;
                    }

                    return true;
                },
                IntPtr.Zero);

            return exactMatch != IntPtr.Zero ? exactMatch : processOnlyMatch;
        }

        public static IntPtr GetTopLevelWindowAtPoint(Point screenPoint, params IntPtr[] ignoredHandles)
        {
            HashSet<IntPtr> ignoredRoots = new HashSet<IntPtr>();
            if (ignoredHandles != null)
            {
                foreach (IntPtr ignoredHandle in ignoredHandles)
                {
                    IntPtr rootHandle = GetTopLevelWindow(ignoredHandle);
                    if (rootHandle != IntPtr.Zero)
                    {
                        ignoredRoots.Add(rootHandle);
                    }
                }
            }

            IntPtr pointRoot = GetTopLevelWindow(WindowFromPoint(screenPoint));
            if (ignoredRoots.Contains(pointRoot))
            {
                return IntPtr.Zero;
            }
            IntPtr directMatch = NormalizePointWindow(pointRoot, screenPoint, ignoredRoots);
            if (directMatch != IntPtr.Zero)
            {
                return directMatch;
            }

            IntPtr match = IntPtr.Zero;
            EnumWindows(
                delegate (IntPtr hWnd, IntPtr lParam)
                {
                    IntPtr rootHandle = NormalizePointWindow(hWnd, screenPoint, ignoredRoots);
                    if (rootHandle == IntPtr.Zero)
                    {
                        return true;
                    }

                    match = rootHandle;
                    return false;
                },
                IntPtr.Zero);

            return match;
        }

        internal static bool TryGetWindowBounds(IntPtr windowHandle, out Rectangle bounds)
        {
            bounds = Rectangle.Empty;
            if (windowHandle == IntPtr.Zero || !GetWindowRect(windowHandle, out NativeRect rect) ||
                rect.Right <= rect.Left || rect.Bottom <= rect.Top) return false;
            bounds = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
            return true;
        }

        private static IntPtr NormalizePointWindow(IntPtr windowHandle, Point screenPoint, ISet<IntPtr> ignoredRoots)
        {
            IntPtr rootHandle = GetTopLevelWindow(windowHandle);
            if (rootHandle == IntPtr.Zero ||
                (ignoredRoots != null && ignoredRoots.Contains(rootHandle)) ||
                !IsTargetableTopLevelWindow(rootHandle))
            {
                return IntPtr.Zero;
            }

            if (!GetWindowRect(rootHandle, out NativeRect rect) || !rect.Contains(screenPoint))
            {
                return IntPtr.Zero;
            }

            return rootHandle;
        }

        // False means completion is unconfirmed (for example, a click opened a modal dialog).
        // The caller must surface that state without retrying the already-dispatched down.
        public static bool ForwardLeftClickWithoutActivation(Point screenPoint)
        {
            // Enumerate below our windows without hiding/reordering them or injecting global input.
            // Keep the normal pin-selection hit-test policy unchanged.
            IntPtr root = IntPtr.Zero;
            EnumWindows((handle, state) =>
            {
                root = NormalizePointWindow(handle, screenPoint, null);
                // Layered transparent windows pass native mouse input to the
                // windows beneath them, even across process/thread boundaries.
                const int clickThroughStyles = WS_EX_LAYERED | WS_EX_TRANSPARENT;
                if (root != IntPtr.Zero && (GetExtendedWindowStyle(root) & clickThroughStyles) == clickThroughStyles)
                    root = IntPtr.Zero;
                return root == IntPtr.Zero;
            }, IntPtr.Zero);
            if (root == IntPtr.Zero || !IsWindowEnabled(root))
                throw new InvalidOperationException("좌클릭을 전달할 수 있는 아래 창이 없습니다.");

            IntPtr target = root;
            Point clientPoint;
            while (true)
            {
                clientPoint = screenPoint;
                if (!ScreenToClient(target, ref clientPoint) || !GetClientRect(target, out NativeRect rect)
                    || !rect.Contains(clientPoint))
                    throw new InvalidOperationException("아래 창의 클릭 위치를 확인할 수 없습니다.");
                IntPtr child = ChildWindowFromPointEx(target, clientPoint, 0x0001 | 0x0002 | 0x0004);
                if (child == IntPtr.Zero || child == target) break;
                target = child;
            }
            if (clientPoint.X > short.MaxValue || clientPoint.Y > short.MaxValue)
                throw new InvalidOperationException("아래 창의 클릭 위치가 전달 범위를 벗어났습니다.");

            IntPtr foreground = GetForegroundWindow();
            IntPtr focus = GetFocusedControlHandle();
            if (foreground == IntPtr.Zero)
                throw new InvalidOperationException("기존 입력 포커스를 확인할 수 없어 좌클릭을 전달하지 않았습니다.");
            IntPtr coordinates = new IntPtr((clientPoint.Y << 16) | (clientPoint.X & 0xffff));
            try
            {
                // No WM_MOUSEACTIVATE or SetForegroundWindow: only the completed client click is relayed.
                // Allow native sent-message replies while waiting. Target click handlers may need them.
                const uint flags = 0x0002 | 0x0020; // ABORTIFHUNG | ERRORONEXIT
                const uint timeoutMilliseconds = 1000;
                bool down = SendMessageTimeout(target, 0x0201, new IntPtr(1), coordinates, flags, timeoutMilliseconds, out _) != IntPtr.Zero;
                // Always attempt release, including a timed-out call; never retry a click.
                bool up = SendMessageTimeout(target, 0x0202, IntPtr.Zero, coordinates, flags, timeoutMilliseconds, out _) != IntPtr.Zero;
                // A timed-out send may already be executing. Queue only the release so a late down
                // cannot leave the target pressed when it resumes; this never repeats the down.
                bool releaseQueued = up || PostMessage(target, 0x0202, IntPtr.Zero, coordinates);
                if (!releaseQueued && IsWindow(target))
                    throw new InvalidOperationException("아래 창에 버튼 해제를 전달하지 못했습니다. 대상 앱의 접근 권한을 확인하세요.");
                return down && up;
            }
            finally
            {
                // Some controls focus themselves from WM_LBUTTONDOWN. Restore before running the panel action.
                if (!IsPasteTargetActive(foreground, focus)
                    && (!TryRestoreForegroundWindow(foreground, focus) || !IsPasteTargetActive(foreground, focus)))
                    throw new InvalidOperationException("좌클릭 전달 후 기존 입력 포커스를 복원하지 못했습니다.");
            }
        }

        public static bool TryRestoreForegroundWindow(IntPtr windowHandle, IntPtr focusedControlHandle)
        {
            if (windowHandle == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                if (IsIconic(windowHandle))
                {
                    ShowWindowAsync(windowHandle, SW_RESTORE);
                }

                uint currentThreadId = GetCurrentThreadId();
                uint targetThreadId = GetWindowThreadProcessId(windowHandle, out _);
                bool attached = false;

                if (targetThreadId != 0 && targetThreadId != currentThreadId)
                {
                    attached = AttachThreadInput(currentThreadId, targetThreadId, true);
                }

                try
                {
                    BringWindowToTop(windowHandle);
                    bool foregroundSet = SetForegroundWindow(windowHandle);
                    if (focusedControlHandle != IntPtr.Zero)
                    {
                        SetFocus(focusedControlHandle);
                    }

                    if (foregroundSet)
                    {
                        return true;
                    }

                    return GetForegroundWindow() == windowHandle;
                }
                finally
                {
                    if (attached)
                    {
                        AttachThreadInput(currentThreadId, targetThreadId, false);
                    }
                }
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Window Restore Error", ex.ToString());
                return false;
            }
        }

        public static void TryMoveWindowToMatchDesktop(IntPtr windowHandle, IntPtr referenceWindowHandle)
        {
            if (windowHandle == IntPtr.Zero || referenceWindowHandle == IntPtr.Zero || VirtualDesktopManager == null)
            {
                return;
            }

            IntPtr targetHandle = GetTopLevelWindow(windowHandle);
            IntPtr referenceHandle = GetTopLevelWindow(referenceWindowHandle);
            if (!IsVirtualDesktopMoveCandidate(targetHandle) || !IsVirtualDesktopMoveCandidate(referenceHandle))
            {
                return;
            }

            try
            {
                Guid desktopId;
                int desktopResult = VirtualDesktopManager.GetWindowDesktopId(referenceHandle, out desktopId);
                if (desktopResult != 0 || desktopId == Guid.Empty)
                {
                    return;
                }

                VirtualDesktopManager.MoveWindowToDesktop(targetHandle, ref desktopId);
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Virtual Desktop Sync Failed", ex.ToString());
            }
        }

        private static bool IsVirtualDesktopMoveCandidate(IntPtr windowHandle)
        {
            return windowHandle != IntPtr.Zero &&
                   IsWindow(windowHandle) &&
                   IsWindowVisible(windowHandle) &&
                   !IsWindowCloaked(windowHandle);
        }

        private static IVirtualDesktopManager CreateVirtualDesktopManager()
        {
            try
            {
                return (IVirtualDesktopManager)new VirtualDesktopManagerCom();
            }
            catch
            {
                return null;
            }
        }

        private static IntPtr GetActiveTopLevelWindowForThread(IntPtr windowHandle)
        {
            if (windowHandle == IntPtr.Zero)
            {
                return IntPtr.Zero;
            }

            uint threadId = GetWindowThreadProcessId(windowHandle, out _);
            if (threadId == 0)
            {
                return IntPtr.Zero;
            }

            GUITHREADINFO guiInfo = new GUITHREADINFO();
            guiInfo.cbSize = (uint)Marshal.SizeOf(guiInfo);
            if (!GetGUIThreadInfo(threadId, ref guiInfo))
            {
                return IntPtr.Zero;
            }

            IntPtr activeRoot = GetTopLevelWindow(guiInfo.hwndActive);
            if (activeRoot != IntPtr.Zero && IsWindow(activeRoot))
            {
                return activeRoot;
            }

            IntPtr focusRoot = GetTopLevelWindow(guiInfo.hwndFocus);
            return focusRoot != IntPtr.Zero && IsWindow(focusRoot) ? focusRoot : IntPtr.Zero;
        }

        private static bool IsTargetableTopLevelWindow(IntPtr hWnd)
        {
            return IsTargetableTopLevelWindow(hWnd, true);
        }

        private static bool IsTargetableTopLevelWindow(IntPtr hWnd, bool requireCurrentDesktop)
        {
            IntPtr rootHandle = GetTopLevelWindow(hWnd);
            if (rootHandle == IntPtr.Zero || !IsWindow(rootHandle))
            {
                return false;
            }

            if (requireCurrentDesktop && !IsWindowAvailableOnCurrentDesktop(rootHandle))
            {
                return false;
            }

            if (!IsWindowVisible(rootHandle))
            {
                return false;
            }

            if (GetWindowProcessId(rootHandle) == Process.GetCurrentProcess().Id)
            {
                return false;
            }

            string className = GetWindowClassName(rootHandle);
            if (string.Equals(className, "Progman", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(className, "WorkerW", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(className, "Shell_TrayWnd", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return true;
        }

        private static string GetWindowClassName(IntPtr hWnd)
        {
            StringBuilder builder = new StringBuilder(256);
            return GetClassName(hWnd, builder, builder.Capacity) > 0 ? builder.ToString() : string.Empty;
        }

        private static long GetExtendedWindowStyle(IntPtr hWnd)
        {
            return IntPtr.Size == 8
                ? GetWindowLongPtr64(hWnd, GWL_EXSTYLE).ToInt64()
                : GetWindowLong32(hWnd, GWL_EXSTYLE);
        }

        internal static bool IsWindowTopmost(IntPtr hWnd)
        {
            return (GetExtendedWindowStyle(hWnd) & WS_EX_TOPMOST) != 0;
        }

        private static bool IsWindowCloaked(IntPtr hWnd)
        {
            try
            {
                int cloaked;
                return DwmGetWindowAttribute(hWnd, DWMWA_CLOAKED, out cloaked, sizeof(int)) == 0 && cloaked != 0;
            }
            catch
            {
                return false;
            }
        }

        private static string GetWindowTextValue(IntPtr hWnd)
        {
            int length = GetWindowTextLength(hWnd);
            if (length <= 0)
            {
                return string.Empty;
            }

            StringBuilder builder = new StringBuilder(length + 1);
            return GetWindowText(hWnd, builder, builder.Capacity) > 0 ? builder.ToString() : string.Empty;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;

            public bool Contains(Point point)
            {
                return point.X >= Left && point.X < Right && point.Y >= Top && point.Y < Bottom;
            }
        }
    }
}
