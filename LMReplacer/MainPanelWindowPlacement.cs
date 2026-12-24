using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace LMReplacer
{
    internal static class MainPanelWindowPlacement
    {
        public static void ApplySavedBounds(Form form, int savedX, int savedY, int savedWidth, int savedHeight, Rectangle defaultBounds)
        {
            if (form == null)
            {
                return;
            }

            Rectangle proposedBounds = defaultBounds;
            if (savedWidth > 0 && savedHeight > 0)
            {
                Rectangle savedBounds = new Rectangle(savedX, savedY, savedWidth, savedHeight);
                if (IsVisibleOnAnyWorkingArea(savedBounds))
                {
                    proposedBounds = savedBounds;
                }
            }

            form.Bounds = proposedBounds;
        }

        public static bool IsVisibleOnAnyWorkingArea(Rectangle bounds)
        {
            return Screen.AllScreens.Any(screen => HasMinimumVisibleArea(screen.WorkingArea, bounds));
        }

        private static bool HasMinimumVisibleArea(Rectangle screenBounds, Rectangle windowBounds)
        {
            Rectangle visibleBounds = Rectangle.Intersect(screenBounds, windowBounds);
            if (visibleBounds.IsEmpty)
            {
                return false;
            }

            int visibleArea = visibleBounds.Width * visibleBounds.Height;
            int windowArea = windowBounds.Width * windowBounds.Height;
            int minimumArea = Math.Min(
                Math.Max(1, windowArea / 5),
                80 * 60);

            return visibleArea >= minimumArea;
        }
    }
}
