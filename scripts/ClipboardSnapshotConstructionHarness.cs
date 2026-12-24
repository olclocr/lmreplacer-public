using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using LMReplacer;

internal static class ClipboardSnapshotConstructionHarness
{
    private static readonly Assembly App = typeof(ClipboardController).Assembly;
    private static readonly Type Factory = App.GetType("LMReplacer.ClipboardSnapshotFactory");
    private static int checks;
    private static void Check(bool value, string message)
    {
        if (!value) throw new Exception(message);
        checks++;
    }
    private static object Invoke(Type type, string method, params object[] args)
    {
        try { return type.GetMethod(method, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Invoke(null, args); }
        catch (TargetInvocationException ex) { throw ex.InnerException; }
    }
    private static object Clone(string format, object value, ICollection<IDisposable> owned) =>
        Invoke(Factory ?? typeof(ClipboardController), "CloneClipboardValue", format, value, owned);
    private static void Fails<T>(Action action, string message) where T : Exception
    {
        try { action(); } catch (T ex) { Check(ex.Message.Contains(message), "failure message: " + message); return; }
        throw new Exception("Expected " + typeof(T).Name);
    }
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify();
            string root = Path.GetFullPath(args[0]).TrimEnd('\\') + "\\";
            string sandbox = Path.GetFullPath(args[1]).TrimEnd('\\') + "\\";
            Check(root.StartsWith(sandbox, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("clipboard-snapshot-"), "test-owned directory");
            Check(string.Equals(root, AppDomain.CurrentDomain.BaseDirectory, StringComparison.OrdinalIgnoreCase), "isolated process base");
            Check(Path.GetFullPath(SettingsService.AppFolderPath).StartsWith(root, StringComparison.OrdinalIgnoreCase), "isolated settings and logs");
            SettingsService.Instance.SaveServerSettings(new ServerSettings { PromptHubUrl = "" });
            Cloning();
            if (Factory != null)
            {
                Materialization();
                RichEditMaterialization();
                FileContentsMaterialization();
            }
            Console.WriteLine("Clipboard snapshot construction passed: " + checks + " production-assembly checks; factory materialization " + (Factory == null ? "not yet extracted" : "covered") + ".");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    private static void Cloning()
    {
        for (int round = 0; round < 3; round++)
        {
            var owned = new List<IDisposable>();
            foreach (object immutable in new object[] { "text 한글", new Uri("https://example.invalid/path"), 42, new DateTime(1970, 1, 1) })
                Check(ReferenceEquals(Clone("immutable", immutable, owned), immutable), "immutable object reused");
            Check(owned.Count == 0, "immutable data adds no resources");
            byte[] bytes = { 1, 2, 3 };
            var bytesCopy = (byte[])Clone("bytes", bytes, owned);
            bytesCopy[0] = 9;
            Check(bytes[0] == 1 && bytesCopy.SequenceEqual(new byte[] { 9, 2, 3 }), "byte array clone isolated");
            string[] strings = { "a", null, "b" };
            var stringsCopy = (string[])Clone("strings", strings, owned);
            stringsCopy[0] = "new";
            Check(strings[0] == "a" && stringsCopy[1] == null, "string array clone isolated");
            int[,] matrix = { { 1, 2 }, { 3, 4 } };
            var matrixCopy = (int[,])Clone("matrix", matrix, owned);
            matrixCopy[1, 1] = 8;
            Check(matrix[1, 1] == 4 && matrixCopy.Rank == 2, "value array shape retained");
            var collection = new StringCollection(); collection.AddRange(new[] { "a", null });
            var collectionCopy = (StringCollection)Clone("files", collection, owned);
            collectionCopy[0] = "new";
            Check(collection[0] == "a" && collectionCopy[1] == null, "StringCollection clone isolated");
            using (var source = new MemoryStream(new byte[] { 4, 5, 6 }))
            {
                source.Position = 2;
                var copy = (MemoryStream)Clone("stream", source, owned);
                Check(source.Position == 2 && copy.Position == 0 && copy.ToArray().SequenceEqual(new byte[] { 4, 5, 6 }), "seekable stream copied from start and restored");
                Check(owned.Contains(copy), "stream ownership registered");
                copy.WriteByte(9);
                Check(source.ToArray()[0] == 4, "stream contents isolated");
            }
            using (var source = new ReadStream(false, false))
            {
                var copy = (MemoryStream)Clone("stream", source, owned);
                Check(copy.ToArray().SequenceEqual(new byte[] { 2, 3 }), "nonseek stream copied from current position");
            }
            using (var source = new ReadStream(true, true))
            {
                Fails<IOException>(() => Clone("broken", source, owned), "read failed");
                Check(source.Position == 1 && source.CanRead, "stream failure restores source without disposal");
            }
            using (var source = new Bitmap(2, 2))
            {
                source.SetPixel(0, 0, Color.Red);
                var copy = (Bitmap)Clone("image", source, owned);
                copy.SetPixel(0, 0, Color.Blue);
                Check(source.GetPixel(0, 0).ToArgb() == Color.Red.ToArgb() && copy.GetPixel(0, 0).ToArgb() == Color.Blue.ToArgb(), "image clone isolated");
                Check(owned.Contains(copy), "image ownership registered");
            }
            foreach (object value in new object[] { new object(), new object[] { "unsupported" }, new List<int> { 1 } })
            {
                try { Clone("custom-format", value, owned); throw new Exception("unsupported data accepted"); }
                catch (InvalidOperationException ex) { Check(ex.GetType().Name == "ClipboardOperationException" && ex.Message.Contains("custom-format") && ex.Message.Contains(value.GetType().FullName), "unsupported type failure exposes format and type"); }
            }
            var snapshotType = App.GetType("LMReplacer.ClipboardSnapshot");
            var snapshot = (IDisposable)Activator.CreateInstance(snapshotType, new object[] { new DataObject(), new[] { "image", "stream" }, (uint)37, owned });
            snapshot.Dispose(); snapshot.Dispose();
            foreach (var resource in owned)
            {
                if (resource is Stream) Check(!((Stream)resource).CanRead, "snapshot owns stream cleanup");
                if (resource is Bitmap) Fails<ArgumentException>(() => ((Bitmap)resource).GetPixel(0, 0), "");
            }
            try { snapshotType.GetMethod("GetDataObject", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(snapshot, null); throw new Exception("disposed snapshot returned data"); }
            catch (TargetInvocationException ex) { Check(ex.InnerException is ObjectDisposedException, "disposed snapshot access fails"); }
        }
    }
    private static object Create(IDataObject source) => Invoke(Factory, "Create", source, (uint)73);
    private static object Property(object value, string name) => value.GetType().GetProperty(name).GetValue(value);
    private static DataObject Data(object value) => (DataObject)value.GetType().GetMethod("GetDataObject", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(value, null);
    private static void Materialization()
    {
        using (var empty = (IDisposable)Create(null))
            Check((bool)Property(empty, "IsEmpty") && (uint)Property(empty, "SequenceNumber") == 73 && Data(empty) == null, "null clipboard materializes empty snapshot");
        using (var empty = (IDisposable)Create(new ExternalData(new[] { " ", null })))
            Check((bool)Property(empty, "IsEmpty") && ((string[])Property(empty, "Formats")).Length == 0, "blank formats removed");
        for (int round = 0; round < 3; round++)
        {
            byte[] bytes = { 7, 8 };
            var source = new ExternalData(new[] { "Text", "text", " ", "Bytes", "EnterpriseDataProtectionId" });
            source.Values["Text"] = "unchanged"; source.Values["Bytes"] = bytes;
            using (var snapshot = (IDisposable)Create(source))
            {
                Check(((string[])Property(snapshot, "Formats")).SequenceEqual(new[] { "Text", "Bytes" }), "format order, deduplication and metadata skip");
                Check(source.Reads.SequenceEqual(new[] { "Text", "Bytes", "EnterpriseDataProtectionId" }), "only explicit formats read once in order");
                Check((uint)Property(snapshot, "SequenceNumber") == 73 && !(bool)Property(snapshot, "IsEmpty"), "sequence retained");
                var copied = (byte[])Data(snapshot).GetData("Bytes", false); copied[0] = 0;
                Check(bytes[0] == 7 && (string)Data(snapshot).GetData("Text", false) == "unchanged", "materialized data remains isolated");
            }
            var invalid = new ExternalData(new[] { "required" });
            Fails<InvalidOperationException>(() => Create(invalid), "Clipboard format 'required' returned no data.");
            invalid.Values["required"] = "recovered";
            using (var recovered = (IDisposable)Create(invalid)) Check((string)Data(recovered).GetData("required", false) == "recovered", "recovery after missing format");
            var unsupported = new ExternalData(new[] { "bad" }); unsupported.Values["bad"] = new object();
            Fails<InvalidOperationException>(() => Create(unsupported), "unsupported data type");
            var throwing = new ExternalData(new[] { "throws" }) { ThrowOnRead = true };
            Fails<IOException>(() => Create(throwing), "external read failed");
        }
        using (var skipped = (IDisposable)Create(new ExternalData(new[] { "enterprisedataprotectionid" })))
            Check((bool)Property(skipped, "IsEmpty") && Data(skipped) == null, "all skipped formats yield empty snapshot");
        using (var image = new Bitmap(2, 2))
        using (var stream = new MemoryStream(new byte[] { 4, 3, 2, 1 }))
        {
            image.SetPixel(0, 0, Color.Red); stream.Position = 2;
            var source = new ExternalData(new[] { "Image", "Stream", "required" });
            source.Values["Image"] = image; source.Values["Stream"] = stream;
            Fails<InvalidOperationException>(() => Create(source), "returned no data");
            Check(image.GetPixel(0, 0).ToArgb() == Color.Red.ToArgb() && stream.Position == 2 && stream.CanRead, "failed snapshot leaves external resources usable");
            source.Values["required"] = "recovered";
            Bitmap imageCopy; MemoryStream streamCopy;
            using (var snapshot = (IDisposable)Create(source))
            {
                imageCopy = (Bitmap)Data(snapshot).GetData("Image", false);
                streamCopy = (MemoryStream)Data(snapshot).GetData("Stream", false);
                image.SetPixel(0, 0, Color.Blue);
                Check(imageCopy.GetPixel(0, 0).ToArgb() == Color.Red.ToArgb() && streamCopy.ToArray().SequenceEqual(new byte[] { 4, 3, 2, 1 }), "recovered snapshot owns independent resources");
                Check(stream.Position == 2, "materialization restores stream position");
            }
            Check(!streamCopy.CanRead && stream.CanRead, "snapshot disposes copied stream only");
            Fails<ArgumentException>(() => imageCopy.GetPixel(0, 0), "");
            Check(image.GetPixel(0, 0).ToArgb() == Color.Blue.ToArgb(), "snapshot disposal keeps external image alive");
        }
    }
    private static void FileContentsMaterialization()
    {
        var source = new ExternalData(new[] { DataFormats.UnicodeText, "FileContents" });
        source.Values[DataFormats.UnicodeText] = "file label";
        try
        {
            Create(source);
            throw new Exception("Partial file snapshot accepted");
        }
        catch (InvalidOperationException ex)
        {
            Check((string)Property(ex, "UnavailableFormat") == "FileContents", "unreadable file is distinguished from a complete snapshot");
        }
        using (var content = new MemoryStream(new byte[] { 3, 2, 1 }))
        {
            source.Values["FileContents"] = content;
            using (var snapshot = (IDisposable)Create(source))
                Check(((MemoryStream)Data(snapshot).GetData("FileContents", false)).ToArray().SequenceEqual(content.ToArray()),
                    "readable file contents survive a retry");
        }
    }

    private static void RichEditMaterialization()
    {
        const string format = "Rich Text Format Without Objects";
        const string text = "Synthetic report ▣\r\n한글";
        const string rtf = @"{\rtf1\ansi Synthetic report}";
        var source = new ExternalData(new[] { format, DataFormats.UnicodeText, DataFormats.Rtf });
        source.Values[DataFormats.UnicodeText] = text;
        source.Values[DataFormats.Rtf] = rtf;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            using (var snapshot = (IDisposable)Create(source))
            {
                Check(((string[])Property(snapshot, "Formats")).SequenceEqual(new[] { DataFormats.UnicodeText, DataFormats.Rtf }),
                    "unavailable Rich Edit alternative is omitted while text and ordinary RTF are retained");
                Check((string)Data(snapshot).GetData(DataFormats.UnicodeText, false) == text, "Unicode text payload survives");
                Check((string)Data(snapshot).GetData(DataFormats.Rtf, false) == rtf, "ordinary RTF payload survives");
            }
        }
        Check(source.Reads.SequenceEqual(new[] { format, DataFormats.UnicodeText, DataFormats.Rtf, format, DataFormats.UnicodeText, DataFormats.Rtf }),
            "each repeated capture reads the explicit formats once in order");

        var ansi = new ExternalData(new[] { DataFormats.Text, format.ToLowerInvariant() });
        ansi.Values[DataFormats.Text] = "Synthetic report";
        using (var snapshot = (IDisposable)Create(ansi))
            Check((string)Data(snapshot).GetData(DataFormats.Text, false) == "Synthetic report", "ANSI text supports a later case-insensitive unavailable alternative");

        var rtfOnly = new ExternalData(new[] { format, DataFormats.Rtf });
        rtfOnly.Values[DataFormats.Rtf] = rtf;
        using (var snapshot = (IDisposable)Create(rtfOnly))
            Check((string)Data(snapshot).GetData(DataFormats.Rtf, false) == rtf, "readable ordinary RTF is sufficient without plain text");

        Fails<InvalidOperationException>(() => Create(new ExternalData(new[] { format })), "returned no data");
        var emptyText = new ExternalData(new[] { format, DataFormats.UnicodeText });
        emptyText.Values[DataFormats.UnicodeText] = string.Empty;
        Fails<InvalidOperationException>(() => Create(emptyText), "returned no data");

        var unrelatedMissing = new ExternalData(new[] { format, DataFormats.UnicodeText, "required" });
        unrelatedMissing.Values[DataFormats.UnicodeText] = text;
        Fails<InvalidOperationException>(() => Create(unrelatedMissing), "Clipboard format 'required' returned no data.");

        var readable = new ExternalData(new[] { format });
        using (var bytes = new MemoryStream(new byte[] { 1, 2, 3 }))
        {
            readable.Values[format] = bytes;
            using (var snapshot = (IDisposable)Create(readable))
                Check(((MemoryStream)Data(snapshot).GetData(format, false)).ToArray().SequenceEqual(bytes.ToArray()),
                    "available Rich Edit alternative is retained even when it is the only format");
        }
    }
    private sealed class ExternalData : IDataObject
    {
        private readonly string[] formats;
        public readonly Dictionary<string, object> Values = new Dictionary<string, object>();
        public readonly List<string> Reads = new List<string>();
        public bool ThrowOnRead;
        public ExternalData(string[] formats) { this.formats = formats; }
        public string[] GetFormats(bool autoConvert) { if (autoConvert) throw new Exception("auto conversion changed"); return formats; }
        public object GetData(string format, bool autoConvert)
        {
            if (autoConvert) throw new Exception("auto conversion changed");
            Reads.Add(format);
            if (ThrowOnRead) throw new IOException("external read failed");
            return Values.TryGetValue(format, out object value) ? value : null;
        }
        public object GetData(string format) => throw new NotSupportedException();
        public object GetData(Type format) => throw new NotSupportedException();
        public bool GetDataPresent(string format, bool autoConvert) => throw new NotSupportedException();
        public bool GetDataPresent(string format) => throw new NotSupportedException();
        public bool GetDataPresent(Type format) => throw new NotSupportedException();
        public string[] GetFormats() => throw new NotSupportedException();
        public void SetData(string format, bool autoConvert, object data) => throw new NotSupportedException();
        public void SetData(string format, object data) => throw new NotSupportedException();
        public void SetData(Type format, object data) => throw new NotSupportedException();
        public void SetData(object data) => throw new NotSupportedException();
    }
    private sealed class ReadStream : Stream
    {
        private readonly bool seek;
        private readonly bool fail;
        private long position = 1;
        public ReadStream(bool seek, bool fail) { this.seek = seek; this.fail = fail; }
        public override bool CanRead => true;
        public override bool CanSeek => seek;
        public override bool CanWrite => false;
        public override long Length => 3;
        public override long Position { get => position; set { if (!seek) throw new NotSupportedException(); position = value; } }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (fail) throw new IOException("read failed");
            int copied = 0;
            while (copied < count && position < 3) buffer[offset + copied++] = (byte)(++position);
            return copied;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Flush() { }
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
