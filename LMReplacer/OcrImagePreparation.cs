using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace LMReplacer
{
    internal static class OcrImagePreparation
    {
        internal static Size GetTargetSize(int width, int height, int maxDimension)
        {
            if (width <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(width));
            }
            if (height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(height));
            }
            if (maxDimension <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxDimension));
            }

            if (width <= maxDimension / 2 && height <= maxDimension / 2)
            {
                return new Size(width * 2, height * 2);
            }

            if (width <= maxDimension && height <= maxDimension)
            {
                return new Size(width, height);
            }

            double scale = Math.Min(
                maxDimension / (double)width,
                maxDimension / (double)height);
            int targetWidth = Math.Max(1, (int)Math.Floor(width * scale));
            int targetHeight = Math.Max(1, (int)Math.Floor(height * scale));
            return new Size(targetWidth, targetHeight);
        }

        internal static Bitmap Prepare(Bitmap source, int maxDimension)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            Size targetSize = GetTargetSize(source.Width, source.Height, maxDimension);
            var preparedBitmap = new Bitmap(targetSize.Width, targetSize.Height);
            try
            {
                using (Graphics graphics = Graphics.FromImage(preparedBitmap))
                {
                    graphics.CompositingMode = CompositingMode.SourceCopy;
                    graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    graphics.DrawImage(source, 0, 0, targetSize.Width, targetSize.Height);
                }

                return preparedBitmap;
            }
            catch
            {
                preparedBitmap.Dispose();
                throw;
            }
        }
    }
}
