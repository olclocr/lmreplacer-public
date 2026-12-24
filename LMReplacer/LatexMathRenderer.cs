using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Media.Imaging;
using WpfMath.Parsers;
using WpfMath.Rendering;
using XamlMath;
using XamlMath.Exceptions;

namespace LMReplacer
{
    // Renders the math subset of TeX locally. No TeX process, HTML, file commands or clipboard.
    internal static class LatexMathRenderer
    {
        private const int MmAnisotropic = 8;
        [DllImport("gdiplus.dll")]
        private static extern uint GdipEmfToWmfBits(IntPtr metafile, uint size, byte[] buffer, int mappingMode, int flags);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteEnhMetaFile(IntPtr metafile);

        internal static bool TryAppend(RichTextBox target, string latex, Font font, Color color, bool display)
        {
            try
            {
                ValidateSize(latex);
                var formula = WpfTeXFormulaParser.Instance.Parse(latex);
                double scale = font.SizeInPoints * 96.0 / 72.0;
                var brush = new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromRgb(color.R, color.G, color.B));
                var background = new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromRgb(target.BackColor.R, target.BackColor.G, target.BackColor.B));
                var environment = WpfTeXEnvironment.Create(display ? TexStyle.Display : TexStyle.Text,
                    scale, "Arial", brush, background);
                var bounds = formula.RenderToGeometry(environment, scale).Bounds;
                if (bounds.IsEmpty || bounds.Width > 4096 || bounds.Height > 2048)
                    throw new ArgumentException("수식의 표시 크기가 제한을 초과합니다.");
                var bitmap = formula.RenderToBitmap(environment, scale, 2, 2);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using (var stream = new MemoryStream())
                {
                    encoder.Save(stream);
                    target.Select(target.TextLength, 0);
                    int previousLength = target.TextLength;
                    target.SelectedRtf = BuildImageRtf(ToWindowsMetafile(stream, bitmap.PixelWidth, bitmap.PixelHeight, target.BackColor), bitmap.PixelWidth, bitmap.PixelHeight);
                    if (target.TextLength <= previousLength)
                        throw new ArgumentException("수식 이미지를 표시하지 못했습니다.");
                }
                return true;
            }
            catch (TexException ex)
            {
                LoggingService.AppendToLog("Math render failed", ex.Message);
                return false;
            }
            catch (ArgumentException ex)
            {
                LoggingService.AppendToLog("Math render failed", ex.Message);
                return false;
            }
        }

        private static byte[] ToWindowsMetafile(Stream png, int width, int height, Color background)
        {
            png.Position = 0;
            using (var image = Image.FromStream(png))
            using (var reference = new Bitmap(1, 1))
            using (var graphics = Graphics.FromImage(reference))
            using (var recorded = new MemoryStream())
            {
                Metafile metafile;
                IntPtr device = graphics.GetHdc();
                try { metafile = new Metafile(recorded, device, new Rectangle(0, 0, width, height), MetafileFrameUnit.Pixel, EmfType.EmfOnly); }
                finally { graphics.ReleaseHdc(device); }
                using (metafile)
                {
                    using (var drawing = Graphics.FromImage(metafile))
                    {
                        drawing.Clear(background);
                        drawing.DrawImage(image, new Rectangle(0, 0, width, height));
                    }
                    IntPtr handle = metafile.GetHenhmetafile();
                    try
                    {
                        uint size = GdipEmfToWmfBits(handle, 0, null, MmAnisotropic, 0);
                        if (size == 0) throw new ArgumentException("수식 이미지를 변환하지 못했습니다.");
                        var bytes = new byte[size];
                        if (GdipEmfToWmfBits(handle, size, bytes, MmAnisotropic, 0) != size)
                            throw new ArgumentException("수식 이미지 변환이 완료되지 않았습니다.");
                        return bytes;
                    }
                    finally { DeleteEnhMetaFile(handle); }
                }
            }
        }

        private static void ValidateSize(string latex)
        {
            if (string.IsNullOrWhiteSpace(latex) || latex.Length > 4096)
                throw new ArgumentException("수식이 비어 있거나 길이 제한을 초과합니다.");
            int depth = 0;
            for (int i = 0; i < latex.Length; i++)
            {
                if (latex[i] == '\\') { i++; continue; }
                if (latex[i] == '{' && ++depth > 32)
                    throw new ArgumentException("수식의 중첩 제한을 초과합니다.");
                if (latex[i] == '}') depth--;
            }
        }

        private static string BuildImageRtf(byte[] image, int width, int height)
        {
            var rtf = new StringBuilder(image.Length * 2 + 128);
            // WinForms RichEdit consumes WMF pictures; PNG RTF is silently discarded on some versions.
            rtf.Append(@"{\rtf1\ansi{\pict\wmetafile8\picw").Append(width).Append(@"\pich").Append(height);
            rtf.Append(@"\picwgoal").Append(width * 15).Append(@"\pichgoal").Append(height * 15).Append(' ');
            foreach (byte value in image) rtf.Append(value.ToString("x2", CultureInfo.InvariantCulture));
            return rtf.Append("}}").ToString();
        }
    }
}
