using System.Drawing;

namespace LMReplacer
{
    internal static class BorderlessResizeHitTester
    {
        public static int GetResizeHit(Size clientSize, Point point, int thickness)
        {
            bool left = point.X <= thickness;
            bool right = point.X >= clientSize.Width - thickness;
            bool top = point.Y <= thickness;
            bool bottom = point.Y >= clientSize.Height - thickness;

            if (left && top)
            {
                return WindowManager.HTTOPLEFT;
            }

            if (right && top)
            {
                return WindowManager.HTTOPRIGHT;
            }

            if (left && bottom)
            {
                return WindowManager.HTBOTTOMLEFT;
            }

            if (right && bottom)
            {
                return WindowManager.HTBOTTOMRIGHT;
            }

            if (left)
            {
                return WindowManager.HTLEFT;
            }

            if (right)
            {
                return WindowManager.HTRIGHT;
            }

            if (top)
            {
                return WindowManager.HTTOP;
            }

            if (bottom)
            {
                return WindowManager.HTBOTTOM;
            }

            return WindowManager.HTCLIENT;
        }
    }
}
