using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using LMReplacer;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static class OcrImagePreparationHarness
{
    private static int checks;
    private static readonly JArray captures = new JArray();
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); checks++; }
    private static object Call(string method, params object[] args)
    {
        try { return typeof(OcrService).GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, args); }
        catch (TargetInvocationException ex) { throw ex.InnerException; }
    }
    private static Size Target(int width, int height, int max) => (Size)Call("GetNativeOcrTargetSize", width, height, max);
    private static Bitmap Prepare(Bitmap bitmap, int max) => (Bitmap)Call("PrepareNativeOcrBitmap", bitmap, max);
    private static void Invalid(Action action, string parameter, bool nullArgument = false)
    {
        try { action(); throw new Exception("invalid OCR image input accepted"); }
        catch (ArgumentException ex)
        {
            Check((nullArgument ? ex is ArgumentNullException : ex is ArgumentOutOfRangeException) && ex.ParamName == parameter, "image validation type/order/parameter: " + parameter);
        }
    }
    private static string Pixels(Bitmap bitmap)
    {
        using (var data = new MemoryStream())
        using (var writer = new BinaryWriter(data))
        using (var hash = SHA256.Create())
        {
            writer.Write(bitmap.Width); writer.Write(bitmap.Height); writer.Write((int)bitmap.PixelFormat);
            writer.Write(bitmap.HorizontalResolution); writer.Write(bitmap.VerticalResolution);
            for (int y = 0; y < bitmap.Height; y++) for (int x = 0; x < bitmap.Width; x++) writer.Write(bitmap.GetPixel(x, y).ToArgb());
            writer.Flush();
            return BitConverter.ToString(hash.ComputeHash(data.ToArray())).Replace("-", "").ToLowerInvariant();
        }
    }
    private static Bitmap Source(PixelFormat format)
    {
        var bitmap = new Bitmap(8, 6, format); bitmap.SetResolution(300, 144);
        if (format == PixelFormat.Format8bppIndexed)
        {
            var palette = bitmap.Palette;
            for (int index = 0; index < palette.Entries.Length; index++) palette.Entries[index] = Color.FromArgb(255, index, (index * 3) % 256, 255 - index);
            bitmap.Palette = palette;
            var data = bitmap.LockBits(new Rectangle(0, 0, 8, 6), ImageLockMode.WriteOnly, format);
            try
            {
                Check(data.Stride > 0, "generated indexed fixture has positive stride");
                var bytes = new byte[data.Stride * 6];
                for (int y = 0; y < 6; y++) for (int x = 0; x < 8; x++) bytes[y * data.Stride + x] = (byte)(x + y * 16);
                Marshal.Copy(bytes, 0, data.Scan0, bytes.Length);
            }
            finally { bitmap.UnlockBits(data); }
        }
        else for (int y = 0; y < 6; y++) for (int x = 0; x < 8; x++) bitmap.SetPixel(x, y, Color.FromArgb(format == PixelFormat.Format32bppArgb ? 40 + (x * 17 + y * 9) % 216 : 255, x * 31, y * 47, (x * 11 + y * 19) % 256));
        return bitmap;
    }
    private static void Dimensions()
    {
        int[][] cases = {
            new[] { 1,1,10,2,2 }, new[] { 5,5,10,10,10 }, new[] { 5,4,10,10,8 }, new[] { 6,4,10,6,4 },
            new[] { 10,10,10,10,10 }, new[] { 20,10,10,10,5 }, new[] { 10,20,10,5,10 },
            new[] { 1000,1,10,10,1 }, new[] { 1,1000,10,1,10 }, new[] { 8,4,3,3,1 },
            new[] { 4,8,3,1,3 }, new[] { 4,4,3,3,3 }, new[] { 2,2,1,1,1 }, new[] { 1,1,3,2,2 }, new[] { 2,2,3,2,2 },
            new[] { 1,1,int.MaxValue,2,2 }, new[] { int.MaxValue,int.MaxValue,int.MaxValue,int.MaxValue,int.MaxValue },
            new[] { 1073741823,1,int.MaxValue,2147483646,2 }, new[] { 1073741824,1,int.MaxValue,1073741824,1 },
            new[] { int.MaxValue,int.MaxValue,1,1,1 }
        };
        foreach (int[] item in cases)
        for (int round = 0; round < 2; round++)
        {
            Size actual = Target(item[0], item[1], item[2]);
            Check(actual == new Size(item[3], item[4]), "exact target dimensions: " + string.Join(",", item) + "; actual=" + actual);
            Check(actual.Width > 0 && actual.Height > 0 && actual.Width <= item[2] && actual.Height <= item[2], "target remains positive and bounded without overflow");
        }
        Invalid(() => Target(0,0,0), "width"); Invalid(() => Target(-1,1,1), "width");
        Invalid(() => Target(1,0,0), "height"); Invalid(() => Target(1,-1,1), "height");
        Invalid(() => Target(1,1,0), "maxDimension"); Invalid(() => Target(1,1,-1), "maxDimension");
        Invalid(() => Prepare(null,0), "source", true);
    }
    private static void Bitmaps()
    {
        int[][] sizes = { new[] { 32,16,12 }, new[] { 16,16,12 }, new[] { 12,8,6 }, new[] { 5,5,3 }, new[] { 1,1,1 } };
        foreach (var format in new[] { PixelFormat.Format24bppRgb, PixelFormat.Format32bppArgb, PixelFormat.Format8bppIndexed })
        using (var bitmap = Source(format))
        {
            string original = Pixels(bitmap);
            Invalid(() => Prepare(bitmap,0), "maxDimension");
            foreach (int[] size in sizes)
            {
                string first = null;
                for (int round = 0; round < 2; round++)
                using (var prepared = Prepare(bitmap, size[0]))
                {
                    Check(prepared.Size == new Size(size[1],size[2]) && prepared.PixelFormat == PixelFormat.Format32bppArgb, "exact preparation dimensions/output pixel format");
                    Check(!ReferenceEquals(bitmap,prepared), "preparation always returns an owned clone");
                    string pixels = Pixels(prepared);
                    if (round == 0) first = pixels; else Check(pixels == first, "repeat preparation has identical pixels/metadata");
                    captures.Add(new JObject { ["format"] = format.ToString(), ["max"] = size[0], ["round"] = round, ["pixels"] = pixels });
                    prepared.SetPixel(0,0,Color.FromArgb(255,255,1,254));
                    Check(Pixels(bitmap) == original, "mutating prepared clone leaves original pixels/metadata intact");
                }
                Check(Pixels(bitmap) == original, "disposing prepared images leaves caller image usable");
            }
        }
        using (var source = Source(PixelFormat.Format32bppArgb))
        using (var prepared = Prepare(source,12))
        {
            string preparedPixels = Pixels(prepared);
            source.Dispose(); Check(Pixels(prepared) == preparedPixels, "prepared pixels/metadata survive caller disposing source");
            try { Prepare(source,0); throw new Exception("disposed source accepted"); }
            catch (ArgumentException ex) { Check(!(ex is ArgumentOutOfRangeException), "disposed-source access fails before max-dimension check"); }
        }
    }
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify();
            string root=Path.GetFullPath(args[0]).TrimEnd('\\')+"\\"; string sandbox=Path.GetFullPath(args[1]).TrimEnd('\\')+"\\";
            Check(root.StartsWith(sandbox,StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("ocr-image-") && string.Equals(root,AppDomain.CurrentDomain.BaseDirectory,StringComparison.OrdinalIgnoreCase), "isolated image fixture root");
            Dimensions(); Bitmaps();
            using (var hash=SHA256.Create()) Console.WriteLine("OCR prepared-pixel captures SHA256="+BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(captures.ToString(Formatting.None)))).Replace("-", "").ToLowerInvariant());
            Console.WriteLine("OCR image preparation passed: "+checks+" actual math/GDI checks; "+captures.Count+" pixel captures; no OcrEngine, screenshot or user images.");
            return 0;
        }
        catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
