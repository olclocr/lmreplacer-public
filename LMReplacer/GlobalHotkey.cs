using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LMReplacer
{
    public class GlobalHotkey : IDisposable
    {
        
        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        public static bool IsHotKeyAvailable(IntPtr hWnd, uint fsModifiers, Keys vk)
        {
            const int testId = 9999;
            bool success = RegisterHotKey(hWnd, testId, fsModifiers, (uint)vk);
            if (success)
            {
                UnregisterHotKey(hWnd, testId);
                return true;
            }
            return false;
        }

        
        public const int MOD_ALT = 0x0001;
        public const int MOD_CONTROL = 0x0002;
        public const int MOD_SHIFT = 0x0004;
        public const int MOD_WIN = 0x0008;

        
        public const int WM_HOTKEY = 0x0312;

        private IntPtr _hWnd;
        private int _id;
        private bool _isRegistered = false;

        
        public GlobalHotkey(IntPtr hWnd, int id, uint modifiers, Keys key)
        {
            _hWnd = hWnd;
            _id = id;

            if (RegisterHotKey(_hWnd, _id, modifiers, (uint)key))
            {
                _isRegistered = true;
            }
            else
            {
                
                throw new Exception($"단축키 등록에 실패했습니다. (Key: {modifiers} + {key}). 다른 프로그램이 이 단축키를 사용 중일 수 있습니다.");
            }
        }

        public void Dispose()
        {
            if (_isRegistered)
            {
                UnregisterHotKey(_hWnd, _id);
                _isRegistered = false;
            }
            GC.SuppressFinalize(this);
        }
    }
}