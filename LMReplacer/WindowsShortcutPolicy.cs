using System.Text;
using System.Windows.Forms;

namespace LMReplacer
{
    internal static class WindowsShortcutPolicy
    {
        internal static string BuildSendKeysShortcut(Keys key, uint modifiers)
        {
            if (key == Keys.None)
            {
                return null;
            }

            var sb = new StringBuilder();
            if ((modifiers & (uint)GlobalHotkey.MOD_CONTROL) != 0) sb.Append("^");
            if ((modifiers & (uint)GlobalHotkey.MOD_SHIFT) != 0) sb.Append("+");
            if ((modifiers & (uint)GlobalHotkey.MOD_ALT) != 0) sb.Append("%");

            string keyToken = GetSendKeysToken(key);
            if (string.IsNullOrEmpty(keyToken))
            {
                return null;
            }

            sb.Append(keyToken);
            return sb.ToString();
        }

        private static string GetSendKeysToken(Keys key)
        {
            if (key >= Keys.A && key <= Keys.Z)
            {
                return key.ToString().ToLowerInvariant();
            }

            if (key >= Keys.D0 && key <= Keys.D9)
            {
                return ((int)key - (int)Keys.D0).ToString();
            }

            if (key >= Keys.NumPad0 && key <= Keys.NumPad9)
            {
                return "{NUMPAD" + ((int)key - (int)Keys.NumPad0).ToString() + "}";
            }

            if (key >= Keys.F1 && key <= Keys.F24)
            {
                return "{" + key + "}";
            }

            switch (key)
            {
                case Keys.Back: return "{BACKSPACE}";
                case Keys.Tab: return "{TAB}";
                case Keys.Enter: return "{ENTER}";
                case Keys.Escape: return "{ESC}";
                case Keys.Space: return " ";
                case Keys.PageUp: return "{PGUP}";
                case Keys.PageDown: return "{PGDN}";
                case Keys.End: return "{END}";
                case Keys.Home: return "{HOME}";
                case Keys.Left: return "{LEFT}";
                case Keys.Up: return "{UP}";
                case Keys.Right: return "{RIGHT}";
                case Keys.Down: return "{DOWN}";
                case Keys.Insert: return "{INSERT}";
                case Keys.Delete: return "{DELETE}";
                case Keys.Oemcomma: return ",";
                case Keys.OemPeriod: return ".";
                case Keys.OemMinus: return "-";
                case Keys.Oemplus: return "=";
                default: return null;
            }
        }

        public static bool TryGetConflict(Keys key, uint modifiers, out string conflictMessage)
        {
            conflictMessage = null;
            uint control = (uint)GlobalHotkey.MOD_CONTROL;
            uint shift = (uint)GlobalHotkey.MOD_SHIFT;
            uint alt = (uint)GlobalHotkey.MOD_ALT;
            string hotkeyText = FollowingActionExecutionPlan.FormatShortcut(key, modifiers);

            if (modifiers == alt && (key == Keys.Tab || key == Keys.F4 || key == Keys.Escape || key == Keys.Space))
            {
                conflictMessage = $"이 단축키({hotkeyText})는 Windows 기본 단축키와 충돌합니다.";
                return true;
            }

            if (modifiers == control && key == Keys.Escape)
            {
                conflictMessage = $"이 단축키({hotkeyText})는 Windows 시작 메뉴 단축키와 충돌합니다.";
                return true;
            }

            if (modifiers == (control | shift) && key == Keys.Escape)
            {
                conflictMessage = $"이 단축키({hotkeyText})는 Windows 작업 관리자 단축키와 충돌합니다.";
                return true;
            }

            if (modifiers == (control | alt) && key == Keys.Delete)
            {
                conflictMessage = $"이 단축키({hotkeyText})는 Windows 보안 화면 단축키와 충돌합니다.";
                return true;
            }

            if (modifiers == control && IsCommonWindowsEditingShortcut(key))
            {
                conflictMessage = $"이 단축키({hotkeyText})는 Windows 기본 편집/파일 단축키와 충돌합니다.";
                return true;
            }

            if ((modifiers == 0 || modifiers == alt) && key == Keys.PrintScreen)
            {
                conflictMessage = $"이 단축키({hotkeyText})는 Windows 화면 캡처 단축키와 충돌합니다.";
                return true;
            }

            return false;
        }

        private static bool IsCommonWindowsEditingShortcut(Keys key)
        {
            switch (key)
            {
                case Keys.A:
                case Keys.C:
                case Keys.F:
                case Keys.N:
                case Keys.O:
                case Keys.P:
                case Keys.S:
                case Keys.V:
                case Keys.W:
                case Keys.X:
                case Keys.Y:
                case Keys.Z:
                    return true;
                default:
                    return false;
            }
        }
    }
}
