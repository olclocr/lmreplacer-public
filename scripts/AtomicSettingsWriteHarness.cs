using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LMReplacer;

internal static class AtomicSettingsWriteHarness
{
    private static int checks;
    private static string root;
    private static void Check(bool value, string message)
    {
        if (!value) throw new Exception(message);
        checks++;
    }
    private static string Fixture(string relative)
    {
        string path = Path.GetFullPath(Path.Combine(root, relative));
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new Exception("Refuse atomic fixture outside root");
        return path;
    }
    private static byte[] Expected(string content) => Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(content ?? "")).ToArray();
    private sealed class Writer
    {
        internal string Name;
        internal string DirectoryError;
        internal MethodInfo Method;
        internal Writer(string type, string directoryError)
        {
            Name = type; DirectoryError = directoryError;
            Method = typeof(SettingsService).Assembly.GetType("LMReplacer." + type).GetMethod("WriteAllTextAtomically", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        }
        internal void Write(string path, string content)
        {
            try { Method.Invoke(null, new object[] { path, content }); }
            catch (TargetInvocationException ex) { throw ex.InnerException; }
        }
    }
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify();
            root = Path.GetFullPath(args[0]).TrimEnd('\\') + "\\";
            string sandbox = Path.GetFullPath(args[1]).TrimEnd('\\') + "\\";
            Check(root.StartsWith(sandbox, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("atomic-settings-"), "GUID-owned fixture required");
            Check(string.Equals(root, AppDomain.CurrentDomain.BaseDirectory, StringComparison.OrdinalIgnoreCase), "isolated executable base");
            foreach (var writer in new[] {
                new Writer("SettingsService", "Settings directory could not be determined."),
                new Writer("SttSettingsService", "STT settings directory could not be determined."),
                new Writer("MainPanelSettingsService", "Main panel settings directory could not be determined."),
                new Writer("HistoryService", "History directory could not be determined.") })
            {
                Cases(writer);
                ConcurrentReplacement(writer);
            }
            Console.WriteLine("Atomic settings writes passed: " + checks + " production-writer filesystem checks across four owners; fixture-only paths.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    private static void CleanTemporaryFiles(string directory, string sentinel)
    {
        var temporary = Directory.GetFiles(directory, ".*.tmp");
        Check(temporary.Length == 1 && temporary[0] == sentinel && File.ReadAllText(sentinel) == "unrelated fixture temporary file", "writer cleans only its own temporary path");
    }
    private static void Cases(Writer writer)
    {
        string directory = Fixture(writer.Name);
        Directory.CreateDirectory(directory);
        string path = Fixture(writer.Name + "\\settings.json");
        string sentinel = Fixture(writer.Name + "\\.settings.json.unrelated.tmp");
        File.WriteAllText(sentinel, "unrelated fixture temporary file");
        foreach (string content in new string[] { null, "", "ASCII", "한글 🔑\r\nline\t", "unpaired surrogate: \ud800", new string('가', 12000) })
        {
            File.Delete(path);
            writer.Write(path, content);
            Check(File.ReadAllBytes(path).SequenceEqual(Expected(content)), writer.Name + " creates exact UTF-8 BOM bytes");
            string replacement = "replacement " + content;
            for (int round = 0; round < 2; round++)
            {
                writer.Write(path, replacement);
                Check(File.ReadAllBytes(path).SequenceEqual(Expected(replacement)), writer.Name + " repeated replacement preserves exact bytes");
            }
            CleanTemporaryFiles(directory, sentinel);
        }
        foreach (string invalid in new string[] { null, "fixture-file-without-directory.json" })
        {
            try { writer.Write(invalid, "must not write"); throw new Exception("directory-free write accepted"); }
            catch (InvalidOperationException ex) { Check(ex.Message == writer.DirectoryError, "owner-specific missing-directory diagnostic preserved"); }
        }
        byte[] before = File.ReadAllBytes(path);
        using (var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            try { writer.Write(path, "blocked fixture"); throw new Exception("locked destination replaced"); }
            catch (IOException) { checks++; }
        }
        Check(File.ReadAllBytes(path).SequenceEqual(before), "failed replace preserves prior data");
        CleanTemporaryFiles(directory, sentinel);
        writer.Write(path, "recovered fixture");
        Check(File.ReadAllBytes(path).SequenceEqual(Expected("recovered fixture")), "writer recovers after lock release");
        string collision = Fixture(writer.Name + "\\directory-target"); Directory.CreateDirectory(collision);
        File.WriteAllText(Path.Combine(collision, "sentinel.txt"), "directory fixture remains");
        try { writer.Write(collision, "must not write"); throw new Exception("directory destination overwritten"); }
        catch (IOException) { checks++; }
        Check(File.ReadAllText(Path.Combine(collision, "sentinel.txt")) == "directory fixture remains", "directory collision preserves existing contents");
        CleanTemporaryFiles(directory, sentinel);
        string blockedParent = Fixture(writer.Name + "\\parent-is-file"); File.WriteAllText(blockedParent, "parent fixture remains");
        try { writer.Write(Path.Combine(blockedParent, "child.json"), "must not write"); throw new Exception("file parent accepted"); }
        catch (IOException) { checks++; }
        Check(File.ReadAllText(blockedParent) == "parent fixture remains", "parent creation failure preserves source");
        CleanTemporaryFiles(directory, sentinel);
        writer.Write(Fixture(writer.Name + "\\nested\\settings.json"), "nested fixture");
        Check(File.ReadAllBytes(Fixture(writer.Name + "\\nested\\settings.json")).SequenceEqual(Expected("nested fixture")), "missing parent directories created by existing policy");
    }
    private static void ConcurrentReplacement(Writer writer)
    {
        string path = Fixture(writer.Name + "\\concurrent.json");
        string[] values = Enumerable.Range(0, 8).Select(index => "fixture candidate " + index + "\n" + new string((char)('a' + index), 10000)).ToArray();
        byte[][] candidates = values.Select(Expected).ToArray();
        writer.Write(path, values[0]);
        var failures = new ConcurrentBag<Exception>();
        var readFailures = new ConcurrentBag<Exception>();
        var observed = new ConcurrentBag<byte[]>();
        using (var readerStarted = new ManualResetEventSlim())
        {
            var reader = Task.Run(() => {
                for (int round = 0; round < 128; round++)
                {
                    try
                    {
                        using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        using (var bytes = new MemoryStream()) { file.CopyTo(bytes); observed.Add(bytes.ToArray()); }
                    }
                    catch (IOException ex) { readFailures.Add(ex); }
                    catch (UnauthorizedAccessException ex) { readFailures.Add(ex); }
                    if (round == 0) readerStarted.Set();
                    Thread.Yield();
                }
            });
            Check(readerStarted.Wait(TimeSpan.FromSeconds(5)), "concurrent reader starts within bound");
            Task[] writes = values.Select(value => Task.Run(() => {
                try { writer.Write(path, value); }
                catch (Exception ex) { failures.Add(ex); }
            })).ToArray();
            Check(Task.WaitAll(writes.Concat(new[] { reader }).ToArray(), TimeSpan.FromSeconds(20)), "bounded concurrent fixture finishes");
        }
        Check(failures.All(ex => ex is IOException || ex is UnauthorizedAccessException), "concurrent failures, if any, remain visible filesystem errors");
        Check(observed.Count > 0 && observed.Count + readFailures.Count == 128 && observed.All(bytes => candidates.Any(candidate => candidate.SequenceEqual(bytes))), "completed reads contain complete candidates; native IO failures remain explicit");
        bool present = File.Exists(path);
        Check(!present ? !failures.IsEmpty : candidates.Any(candidate => candidate.SequenceEqual(File.ReadAllBytes(path))), "final data is a complete candidate or a visible concurrent write failure");
        Console.WriteLine(writer.Name + " concurrent fixture: write failures=" + failures.Count + "; read failures=" + readFailures.Count + "; final file present=" + present);
        writer.Write(path, "after-concurrent recovery fixture");
        Check(File.ReadAllBytes(path).SequenceEqual(Expected("after-concurrent recovery fixture")), "single write recovers after concurrent native IO failures");
        CleanTemporaryFiles(Fixture(writer.Name), Fixture(writer.Name + "\\.settings.json.unrelated.tmp"));
    }
}
