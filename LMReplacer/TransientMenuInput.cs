using System;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LMReplacer
{
    // These surfaces deliberately leave focus in the existing foreground window.
    internal sealed class TransientMenuInput : IDisposable
    {
        private const int MouseHook = 14;
        private const int KeyboardHook = 13;
        private const int LeftButtonDown = 0x0201;

        private readonly Control _surface;
        private readonly Func<Point, bool, bool> _containsInput;
        private readonly Action _dismiss;
        private readonly HookProc _mouseCallback;
        private readonly HookProc _keyboardCallback;
        private IntPtr _mouseHook;
        private IntPtr _keyboardHook;
        private bool _dismissQueued;

        public TransientMenuInput(Control surface, Func<Point, bool, bool> containsInput, Action dismiss, bool watchEscape = false)
        {
            _surface = surface;
            _containsInput = containsInput;
            _dismiss = dismiss;
            _mouseCallback = OnMouseInput;
            _keyboardCallback = OnKeyboardInput;

            IntPtr module = GetModuleHandle(null);
            _mouseHook = SetWindowsHookEx(MouseHook, _mouseCallback, module, 0);
            if (_mouseHook == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not monitor outside mouse input.");

            if (!watchEscape) return;
            _keyboardHook = SetWindowsHookEx(KeyboardHook, _keyboardCallback, module, 0);
            if (_keyboardHook == IntPtr.Zero)
            {
                int error = Marshal.GetLastWin32Error();
                Dispose();
                throw new Win32Exception(error, "Could not monitor the prompt picker's Escape key.");
            }
        }

        private IntPtr OnMouseInput(int code, IntPtr message, IntPtr data)
        {
            if (code == 0 && !_dismissQueued)
            {
                int input = message.ToInt32();
                switch (input)
                {
                    case LeftButtonDown:
                    case 0x0204: // WM_RBUTTONDOWN
                    case 0x0207: // WM_MBUTTONDOWN
                    case 0x020B: // WM_XBUTTONDOWN
                    case 0x020A: // WM_MOUSEWHEEL
                    case 0x020E: // WM_MOUSEHWHEEL
                        // MSLLHOOKSTRUCT begins with the screen point.
                        Point point = new Point(Marshal.ReadInt32(data), Marshal.ReadInt32(data, sizeof(int)));
                        if (!_containsInput(point, input == LeftButtonDown)) QueueDismiss();
                        break;
                }
            }

            return CallNextHookEx(IntPtr.Zero, code, message, data);
        }

        private IntPtr OnKeyboardInput(int code, IntPtr message, IntPtr data)
        {
            // Only inspect the virtual key on key-down. Leave the key with the foreground app.
            if (code == 0 && message.ToInt32() == 0x0100 && Marshal.ReadInt32(data) == (int)Keys.Escape)
                QueueDismiss();

            return CallNextHookEx(IntPtr.Zero, code, message, data);
        }

        private void QueueDismiss()
        {
            if (_dismissQueued || _mouseHook == IntPtr.Zero || !_surface.IsHandleCreated) return;

            _dismissQueued = true;
            _surface.BeginInvoke(new Action(() =>
            {
                if (_mouseHook != IntPtr.Zero && _surface.Visible) _dismiss();
            }));
        }

        public void Dispose()
        {
            if (_keyboardHook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_keyboardHook);
                _keyboardHook = IntPtr.Zero;
            }
            if (_mouseHook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_mouseHook);
                _mouseHook = IntPtr.Zero;
            }
        }

        private delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int id, HookProc callback, IntPtr module, uint threadId);

        [DllImport("user32.dll")]
        private static extern bool UnhookWindowsHookEx(IntPtr hook);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string moduleName);
    }
}
