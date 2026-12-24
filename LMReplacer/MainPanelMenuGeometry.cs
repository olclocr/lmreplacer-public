using System;
using System.Collections.Generic;
using System.Drawing;

namespace LMReplacer
{
    internal static class MainPanelMenuGeometry
    {
        internal const int MagneticDistance = 10;

        public static Rectangle SnapBelow(Rectangle desired, Rectangle? header,
            IEnumerable<Rectangle> stationaryButtons, Func<Rectangle, Rectangle> workingArea)
        {
            long best = MagneticDistance * MagneticDistance + 1;
            Rectangle snapped = desired;
            if (header.HasValue) TrySnap(desired, header.Value, true, workingArea, ref best, ref snapped);
            foreach (Rectangle upper in stationaryButtons)
                TrySnap(desired, upper, false, workingArea, ref best, ref snapped);
            snapped.Location = ConstrainLocation(snapped.Location, snapped.Size, workingArea(snapped));
            return snapped;
        }

        private static void TrySnap(Rectangle desired, Rectangle upper, bool isHeader,
            Func<Rectangle, Rectangle> workingArea, ref long best, ref Rectangle snapped)
        {
            long dx = (long)desired.Left - upper.Left;
            long dy = (long)desired.Top - upper.Bottom;
            if (Math.Abs(dx) > MagneticDistance || Math.Abs(dy) > MagneticDistance) return;
            long distance = dx * dx + dy * dy;
            if (distance >= best) return;
            var candidate = new Rectangle(upper.Left, upper.Bottom, upper.Width, isHeader ? desired.Height : upper.Height);
            if (!workingArea(candidate).Contains(candidate)) return;
            best = distance;
            snapped = candidate;
        }

        public static Rectangle FollowBelow(Rectangle origin, Rectangle rootOrigin, Rectangle root)
        {
            origin.Offset(root.Left - rootOrigin.Left, root.Bottom - rootOrigin.Bottom);
            return origin;
        }

        public static Point ConstrainLocation(Point point, Size size, Rectangle area)
        {
            return new Point(Math.Max(area.Left, Math.Min(point.X, area.Right - size.Width)),
                Math.Max(area.Top, Math.Min(point.Y, area.Bottom - size.Height)));
        }
    }
}
