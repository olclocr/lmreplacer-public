using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using LMReplacer;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static class HistoryPersistenceContractHarness
{
    private static int checks;
    private static string path;
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }
    private static HistoryService New() => (HistoryService)Activator.CreateInstance(typeof(HistoryService), true);
    private static HistoryItem Item(string id) => new HistoryItem { Id = id, ReplacementText = "fixture " + id };
    private static string[] Backups() => Directory.GetFiles(Path.GetDirectoryName(path), "history.json.load-failed-*.bak");
    private static string Log()
    {
        if (!File.Exists(SettingsService.LogFilePath)) return "";
        using (var file = new FileStream(SettingsService.LogFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(file)) return reader.ReadToEnd();
    }
    private static int LogOffset()
    {
        string marker = "History fixture barrier " + Guid.NewGuid().ToString("N");
        LoggingService.AppendToLog(marker);
        Wait(() => {
            string log = Log(); int index = log.IndexOf(marker, StringComparison.Ordinal);
            return index >= 0 && log.IndexOf("------------------------------", index, StringComparison.Ordinal) >= 0;
        }, "actual logger did not complete fixture barrier");
        return Log().Length;
    }
    private static void Wait(Func<bool> condition, string message)
    {
        var deadline = Stopwatch.StartNew(); Exception last = null;
        while (deadline.Elapsed < TimeSpan.FromSeconds(4))
        {
            try { if (condition()) { checks++; return; } }
            catch (IOException ex) { last = ex; }
            catch (JsonException ex) { last = ex; }
            Thread.Sleep(10);
        }
        throw new TimeoutException(message, last);
    }
    private static JArray Saved() => JArray.Parse(File.ReadAllText(path));
    private static void Cases()
    {
        File.Delete(path); var service = New();
        Check(service.GetHistory().Count == 0 && !File.Exists(path), "missing history loads empty without forced save");
        service.AddRange(Enumerable.Range(0, 55).Select(index => Item("fixture-" + index)));
        Wait(() => Saved().Count == 50 && (string)Saved()[0]["Id"] == "fixture-5", "range/cap save did not finish");
        Check(service.GetHistory().Count == 50 && service.GetHistory()[49].Id == "fixture-54", "50-item order retained");
        var copy = service.GetHistory(); copy.Clear();
        Check(service.GetHistory().Count == 50, "returned list is isolated from list mutation");
        Check(service.GetHistoryIndex("FIXTURE-54") == 49 && service.GetHistoryIndex(null) == -1, "ID lookup remains case insensitive");
        Check(service.UpdateHistoryItem("FIXTURE-54", item => item.ReplacementText = "updated fixture") != null, "existing update returns item");
        Wait(() => (string)Saved()[49]["ReplacementText"] == "updated fixture", "update save did not finish");
        service.AddToHistory(Item("inserted-fixture"), 0);
        Wait(() => (string)Saved()[0]["Id"] == "inserted-fixture" && Saved().Count == 50, "insert/cap save did not finish");
        service.ClearHistory(); Wait(() => Saved().Count == 0, "clear save did not finish");
        foreach (string malformed in new[] { "{ invalid history fixture 한글", "null", "{}" })
        {
            File.WriteAllText(path, malformed); byte[] originalBytes = File.ReadAllBytes(path); var before = Backups(); service = New();
            string[] added = Backups().Except(before).ToArray();
            Check(service.GetHistory().Count == 0 && !File.Exists(path) && added.Length == 1 && File.ReadAllBytes(added[0]).SequenceEqual(originalBytes), "failed history is quarantined before empty fallback with exact bytes");
            byte[] backupBytes = File.ReadAllBytes(added[0]); File.Delete(added[0]);
            int offset = LogOffset(); service.AddToHistory(Item("backup-missing-fixture"));
            Wait(() => Log().Substring(offset).Contains("Cannot save history"), "missing history backup refusal not logged");
            Check(!File.Exists(path), "missing history backup prevents replacement");
            File.WriteAllBytes(added[0], backupBytes);
            service.AddToHistory(Item("repaired-fixture"));
            Wait(() => Saved().Count == 2 && (string)Saved()[1]["Id"] == "repaired-fixture", "quarantine repair save did not finish");
            Check(File.Exists(added[0]), "repair preserves failed-source backup");
        }
        const string lockedText = "{ locked history fixture";
        File.WriteAllText(path, lockedText); var backups = Backups(); int logStart = LogOffset();
        using (var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            service = New(); service.AddToHistory(Item("blocked-fixture"));
            Wait(() => Log().Substring(logStart).Contains("History Recovery Failed") && Log().Substring(logStart).Contains("History Save Error"), "actual logger did not expose blocked history recovery/save");
        }
        Check(File.ReadAllText(path) == lockedText && Backups().Length == backups.Length, "blocked quarantine/save preserves original history");
        logStart = LogOffset(); service.AddToHistory(Item("still-blocked-fixture"));
        Wait(() => Log().Substring(logStart).Contains("Cannot save history"), "unquarantined source refusal not visible");
        Check(File.ReadAllText(path) == lockedText, "lock release alone does not authorize overwrite");
        service = New(); Check(!File.Exists(path) && Backups().Length == backups.Length + 1, "fresh load recovers quarantine after unlock");
        File.WriteAllText(path, "concurrent history fixture"); logStart = LogOffset();
        service.AddToHistory(Item("conflicted-fixture"));
        Wait(() => Log().Substring(logStart).Contains("History Save Error"), "reappearing-source refusal not logged");
        Check(File.ReadAllText(path) == "concurrent history fixture", "reappearing source is preserved");
        File.Delete(path); service.AddToHistory(Item("final-fixture"));
        Wait(() => Saved().Count == 2 && (string)Saved()[1]["Id"] == "final-fixture", "recovery after conflict did not finish");
        Check(New().GetHistory().Select(item => item.Id).SequenceEqual(new[] { "conflicted-fixture", "final-fixture" }), "final file reloads completely with existing in-memory failure semantics");
        Wait(() => Directory.GetFiles(Path.GetDirectoryName(path), ".history.json.*.tmp").Length == 0, "history temporary files left behind");
    }
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify();
            string root = Path.GetFullPath(args[0]).TrimEnd('\\') + "\\";
            string sandbox = Path.GetFullPath(args[1]).TrimEnd('\\') + "\\";
            Check(root.StartsWith(sandbox, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("history-persistence-") && string.Equals(root, AppDomain.CurrentDomain.BaseDirectory, StringComparison.OrdinalIgnoreCase), "GUID-owned application root required");
            path = Path.Combine(root, "history.json");
            Check(Path.GetFullPath(SettingsService.LogFilePath).StartsWith(root, StringComparison.OrdinalIgnoreCase), "actual logger writes only fixture files");
            string defaultsPath = Path.Combine(root, "default_settings.local.json");
            var defaults = JObject.Parse(File.ReadAllText(defaultsPath));
            defaults["bootstrap_webhub_url"] = ""; defaults["server_settings"]["prompt_hub_url"] = "";
            File.WriteAllText(defaultsPath, defaults.ToString());
            SettingsService.Instance.SaveServerSettings(new ServerSettings { LogPayloads = true, PromptHubUrl = "", ApiKey = null, OcrApiKey = null });
            LoggingService.StartLogger();
            try { Cases(); }
            finally { LoggingService.StopLogger(); }
            Console.WriteLine("History persistence passed: " + checks + " actual async filesystem/logger checks; no production scheduling or user files changed.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
