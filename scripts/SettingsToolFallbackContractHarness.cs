using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using LMReplacer;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static class SettingsToolFallbackContractHarness
{
    private static int checks;
    private static string root;
    private static readonly Encoding Utf8 = new UTF8Encoding(false);
    private static SettingsService Service => SettingsService.Instance;
    private static string ToolsPath => SettingsService.ToolsFilePath;
    private static string SttPath => SttSettingsService.SettingsFilePath;
    private static string LegacyPath => Path.Combine(root, "main_panel_setting.json");
    private static ToolItem Tool(string name = "fixture_tool") => new ToolItem { Name = name, Description = "fixture", ParametersJson = "{\"type\":\"object\",\"properties\":{}}", ScriptBody = "'fixture result'", IsActive = true };
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
        checks++;
    }
    private static void Write(string path, string content)
    {
        Check(Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase), "fixture write stays in isolated root");
        File.WriteAllText(path, content, Utf8);
    }
    private static string[] Backups(string path) => Directory.GetFiles(root, Path.GetFileName(path) + ".load-failed-*.bak");
    private static string NewBackup(string path, string[] before, string original)
    {
        var added = Backups(path).Except(before).ToArray();
        Check(added.Length == 1 && File.ReadAllBytes(added[0]).SequenceEqual(Utf8.GetBytes(original)), "one backup preserves exact failed-source bytes");
        Check(!File.Exists(path), "failed source quarantined before fallback is returned");
        return added[0];
    }
    private static string Capture(Action action)
    {
        TextWriter previous = Console.Out;
        using (var writer = new StringWriter())
        {
            Console.SetOut(writer);
            try { action(); }
            finally { Console.SetOut(previous); }
            return writer.ToString();
        }
    }
    private static void RefusesToolSave(List<ToolItem> tools)
    {
        try { Service.SaveTools(tools); throw new Exception("unsafe tool overwrite accepted"); }
        catch (IOException ex) { Check(ex.Message.Contains("failed source could not be quarantined safely"), "tool recovery refusal remains explicit"); }
    }
    private static void NoTemporaryWrites() => Check(Directory.GetFiles(root, ".*.tmp").Length == 0, "atomic writer leaves no temporary file");
    private static string SttLog() => File.Exists(SttLogService.LogFilePath) ? File.ReadAllText(SttLogService.LogFilePath) : "";
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify();
            root = Path.GetFullPath(args[0]).TrimEnd('\\') + "\\";
            string sandbox = Path.GetFullPath(args[1]).TrimEnd('\\') + "\\";
            Check(root.StartsWith(sandbox, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("settings-tool-"), "dedicated test-owned root");
            Check(string.Equals(root, AppDomain.CurrentDomain.BaseDirectory, StringComparison.OrdinalIgnoreCase), "isolated executable base");
            foreach (string path in new[] { SettingsService.AppFolderPath, ToolsPath, SttPath, SttLogService.LogFilePath })
                Check(Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase), "all settings and logs are fixture-owned");
            var defaults = JObject.Parse(File.ReadAllText(Path.Combine(root, "default_settings.local.json")));
            defaults["bootstrap_webhub_url"] = ""; defaults["server_settings"]["prompt_hub_url"] = "";
            defaults["tools"] = JArray.FromObject(new[] { Tool() });
            defaults["stt_settings"] = JObject.FromObject(new { web_socket_url = "ws://127.0.0.1:1/fixture", chunk_milliseconds = 90 });
            defaults["main_panel_settings"] = JObject.FromObject(new { manual_prompt_count = 2, capture_overlay_red_width = 222 });
            Write(Path.Combine(root, "default_settings.local.json"), defaults.ToString());
            Tools();
            Stt();
            AtomicWriteFailures();
            MainPanelRecovery();
            NoTemporaryWrites();
            Console.WriteLine("Settings/tool fallback passed: " + checks + " production-assembly filesystem/validation checks; no real Hub, audio or user settings accessed.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    private static void Tools()
    {
        File.Delete(ToolsPath); Service.InvalidateCache();
        var defaults = Service.LoadTools();
        Check(defaults.Count == 1 && defaults[0].Name == "fixture_tool" && defaults[0].IsDefinitionValid && File.Exists(ToolsPath), "missing tools use actual validated local defaults and persist");
        foreach (string malformed in new[] { "{ invalid fixture tools 한글", "{}", "42" })
        {
            Write(ToolsPath, malformed); Service.InvalidateCache();
            var before = Backups(ToolsPath);
            List<ToolItem> loaded = null;
            string diagnostic = Capture(() => loaded = Service.LoadTools());
            Check(diagnostic.Contains("Tools Load Error") && diagnostic.Contains("Quarantined tool settings"), "tool load/recovery diagnostics remain visible");
            string backup = NewBackup(ToolsPath, before, malformed);
            Check(loaded.Single().Name == "fixture_tool" && loaded[0].IsDefinitionValid, "fallback uses real default validator");
            byte[] backupBytes = File.ReadAllBytes(backup); File.Delete(backup);
            RefusesToolSave(loaded);
            Check(!File.Exists(ToolsPath), "missing recovery backup prevents tools replacement");
            File.WriteAllBytes(backup, backupBytes);
            Service.SaveTools(loaded); Service.InvalidateCache();
            Check(Service.LoadTools().Single().Name == "fixture_tool" && File.Exists(backup), "tools replacement reloads and keeps original backup");
            NoTemporaryWrites();
        }
        foreach (string empty in new[] { "null", "[]" })
        {
            Write(ToolsPath, empty); Service.InvalidateCache(); int before = Backups(ToolsPath).Length;
            Check(Service.LoadTools().Count == 0 && File.ReadAllText(ToolsPath) == empty && Backups(ToolsPath).Length == before, "null/empty tools are accepted empty lists without quarantine/default substitution");
        }
        var invalid = Tool("invalid name!");
        Service.SaveTools(new List<ToolItem> { Tool("valid_fixture"), invalid });
        Check(!invalid.IsActive && !string.IsNullOrWhiteSpace(invalid.ValidationError), "real definition validation disables invalid tool and reports cause");
        Service.InvalidateCache(); var validated = Service.LoadTools();
        Check(validated.Count == 2 && validated[0].IsDefinitionValid && !validated[1].IsActive && !validated[1].IsDefinitionValid, "invalid definition stays visible rather than quarantining whole file");
        Write(ToolsPath, "[]");
        Check(Service.LoadTools().Count == 2, "cached list retained until explicit invalidation");
        Service.InvalidateCache(); Check(Service.LoadTools().Count == 0, "invalidation loads current filesystem state");

        const string blocked = "{ locked fixture tools";
        Write(ToolsPath, blocked); Service.InvalidateCache();
        var backups = Backups(ToolsPath);
        List<ToolItem> fallback = null;
        using (var locked = new FileStream(ToolsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            string diagnostic = Capture(() => fallback = Service.LoadTools());
            Check(diagnostic.Contains("Settings Recovery Error"), "blocked quarantine reports failure");
            RefusesToolSave(fallback);
        }
        Check(File.ReadAllText(ToolsPath) == blocked && Backups(ToolsPath).Length == backups.Length, "blocked quarantine/save preserves original tools bytes");
        RefusesToolSave(fallback);
        Service.InvalidateCache(); Capture(() => fallback = Service.LoadTools());
        string recovered = NewBackup(ToolsPath, backups, blocked);
        Write(ToolsPath, "concurrent fixture replacement"); RefusesToolSave(fallback);
        Check(File.ReadAllText(ToolsPath) == "concurrent fixture replacement" && File.ReadAllText(recovered) == blocked, "reappearing source is not overwritten after quarantine");
        File.Delete(ToolsPath); Service.SaveTools(fallback); Service.InvalidateCache();
        Check(Service.LoadTools().Single().Name == "fixture_tool", "tools recover after source conflict removed");
    }
    private static void Stt()
    {
        File.Delete(SttPath); File.Delete(LegacyPath);
        var service = new SttSettingsService();
        Check(service.Load().WebSocketUrl == "ws://127.0.0.1:1/fixture" && File.Exists(SttPath), "missing STT uses real local defaults and persists");
        foreach (string malformed in new[] { "{ invalid fixture STT 한글", "null", "[]" })
        {
            Write(SttPath, malformed); var before = Backups(SttPath);
            var settings = service.Load();
            string backup = NewBackup(SttPath, before, malformed);
            Check(settings.WebSocketUrl == "ws://127.0.0.1:1/fixture" && SttLog().Contains("Load STT Settings Failed") && SttLog().Contains("STT Settings Recovery"), "STT fallback and actual file-log diagnostics");
            settings.WebSocketUrl = " ws://127.0.0.1:1/saved "; settings.ChunkMilliseconds = 1; settings.AutorunPromptId = " ";
            byte[] backupBytes = File.ReadAllBytes(backup); File.Delete(backup);
            int logOffset = SttLog().Length; service.Save(settings);
            Check(!File.Exists(SttPath) && settings.ChunkMilliseconds == 1 && SttLog().Substring(logOffset).Contains("Cannot save STT settings"), "missing STT backup refuses before normalization/write and logs failure");
            File.WriteAllBytes(backup, backupBytes);
            service.Save(settings);
            var reloaded = new SttSettingsService().Load();
            Check(reloaded.WebSocketUrl == "ws://127.0.0.1:1/saved" && reloaded.ChunkMilliseconds == 50 && reloaded.AutorunPromptId == "none", "replacement persists normalized values through real deserializer");
            Check(File.Exists(backup), "STT recovery backup survives replacement");
            NoTemporaryWrites();
        }
        string original = File.ReadAllText(SttPath); int logStart = SttLog().Length;
        service.Save(null);
        Check(File.ReadAllText(SttPath) == original && SttLog().Substring(logStart).Contains("Save STT Settings Skipped"), "null STT save preserves bytes and logs actual skip");
        const string blocked = "{ locked fixture STT";
        Write(SttPath, blocked); var backups = Backups(SttPath);
        SttSettings fallback;
        using (var locked = new FileStream(SttPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            fallback = service.Load(); service.Save(fallback);
        }
        Check(File.ReadAllText(SttPath) == blocked && Backups(SttPath).Length == backups.Length && SttLog().Contains("STT Settings Recovery Failed"), "blocked STT quarantine and save preserve source and log failure");
        logStart = SttLog().Length; service.Save(fallback);
        Check(File.ReadAllText(SttPath) == blocked && SttLog().Substring(logStart).Contains("Cannot save STT settings"), "STT save still refuses unquarantined source after lock release");
        fallback = service.Load(); NewBackup(SttPath, backups, blocked);
        Write(SttPath, "concurrent STT fixture replacement"); service.Save(fallback);
        Check(File.ReadAllText(SttPath) == "concurrent STT fixture replacement", "STT recovery refuses reappearing source");
        File.Delete(SttPath); service.Save(fallback);
        Check(service.Load().WebSocketUrl == "ws://127.0.0.1:1/fixture", "STT recovery after conflict removed");

        File.Delete(SttPath); Write(LegacyPath, "{\"WebSocketUrl\":\" ws://127.0.0.1:1/legacy \",\"ChunkMilliseconds\":1}");
        string legacy = File.ReadAllText(LegacyPath);
        Check(new SttSettingsService().Load().WebSocketUrl == "ws://127.0.0.1:1/legacy" && File.Exists(SttPath) && File.ReadAllText(LegacyPath) == legacy, "valid legacy STT migrates to current file without changing legacy source");
        Write(LegacyPath, "{ invalid legacy fixture");
        Check(new SttSettingsService().Load().WebSocketUrl == "ws://127.0.0.1:1/legacy", "current STT takes precedence over invalid legacy file");
        File.Delete(SttPath); backups = Backups(LegacyPath);
        Check(new SttSettingsService().Load().WebSocketUrl == "ws://127.0.0.1:1/fixture" && !File.Exists(SttPath) && File.ReadAllText(LegacyPath) == "{ invalid legacy fixture" && Backups(LegacyPath).Length == backups.Length, "malformed legacy fallback preserves legacy source without current-file save/quarantine");
        File.Delete(LegacyPath);
        Check(new SttSettingsService().LoadAsync(null, TimeSpan.FromMilliseconds(50), false).GetAwaiter().GetResult().WebSocketUrl == "ws://127.0.0.1:1/fixture", "async missing-file path uses explicitly offline real provider");
    }
    private static void MainPanelRecovery()
    {
        string path = MainPanelSettingsService.SettingsFilePath;
        Check(Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase), "Main Panel settings are fixture-owned");
        File.Delete(path); File.Delete(SttPath);
        var service = new MainPanelSettingsService();
        var settings = service.Load();
        Check(settings.ManualPromptCount == 2 && settings.CaptureOverlayRedWidth == 222 && File.Exists(path), "missing Main Panel settings use real local defaults and persist");
        foreach (string malformed in new[] { "{ invalid panel fixture 한글", "null", "[]" })
        {
            Write(path, malformed); var before = Backups(path);
            settings = service.Load(); string backup = NewBackup(path, before, malformed);
            Check(settings.ManualPromptCount == 2 && SttLog().Contains("Load Main Panel Settings Failed") && SttLog().Contains("Main Panel Settings Recovery"), "panel fallback and actual diagnostics");
            settings.ManualPromptCount = 3; settings.CaptureOverlayRedWidth = 444;
            byte[] backupBytes = File.ReadAllBytes(backup); File.Delete(backup);
            try { service.SaveOrThrow(settings); throw new Exception("panel replacement accepted without backup"); }
            catch (IOException ex) { Check(ex.Message.Contains("failed source could not be quarantined safely"), "missing panel backup refuses replacement"); }
            Check(!File.Exists(path), "missing panel backup leaves current file absent");
            File.WriteAllBytes(backup, backupBytes);
            service.SaveOrThrow(settings);
            var reloaded = new MainPanelSettingsService().Load();
            Check(reloaded.ManualPromptCount == 3 && reloaded.CaptureOverlayRedWidth == 444 && File.Exists(backup), "panel replacement roundtrip preserves failed-source backup");
            NoTemporaryWrites();
        }
        string original = File.ReadAllText(path); int logStart = SttLog().Length;
        service.Save(null);
        Check(File.ReadAllText(path) == original && SttLog().Substring(logStart).Contains("Save Main Panel Settings Skipped"), "panel null Save skips visibly without mutation");
        try { service.SaveOrThrow(null); throw new Exception("panel null SaveOrThrow accepted"); }
        catch (ArgumentNullException) { checks++; }
        const string blocked = "{ locked panel fixture";
        Write(path, blocked); var backups = Backups(path);
        using (var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) settings = service.Load();
        Check(File.ReadAllText(path) == blocked && Backups(path).Length == backups.Length && SttLog().Contains("Main Panel Settings Recovery Failed"), "blocked panel quarantine preserves source and reports failure");
        try { service.SaveOrThrow(settings); throw new Exception("unquarantined panel source overwritten"); }
        catch (IOException ex) { Check(ex.Message.Contains("failed source could not be quarantined safely"), "panel SaveOrThrow reports recovery refusal"); }
        logStart = SttLog().Length; service.Save(settings);
        Check(File.ReadAllText(path) == blocked && SttLog().Substring(logStart).Contains("Save Main Panel Settings Failed"), "panel Save catches and logs same refusal");
        settings = service.Load(); NewBackup(path, backups, blocked);
        Write(path, "concurrent panel replacement");
        try { service.SaveOrThrow(settings); throw new Exception("concurrent panel replacement overwritten"); }
        catch (IOException) { checks++; }
        Check(File.ReadAllText(path) == "concurrent panel replacement", "panel conflict preserves source");
        File.Delete(path); service.SaveOrThrow(settings);
        Check(service.Load().ManualPromptCount == 2, "panel recovers after conflict removal");
        File.Delete(path);
        Write(SttPath, "{\"mainpanelmanualpromptcount\":3,\"MainPanelShowOcr\":false}");
        string legacy = File.ReadAllText(SttPath);
        settings = new MainPanelSettingsService().Load();
        Check(settings.ManualPromptCount == 3 && settings.ShowOcr == false && File.Exists(path) && File.ReadAllText(SttPath) == legacy, "case-insensitive legacy aliases migrate without changing STT source");
        Write(path, "{\"ManualPromptCount\":1,\"MainPanelManualPromptCount\":3}");
        Check(new MainPanelSettingsService().Load().ManualPromptCount == 3, "existing legacy alias wins over modern field in same file");
        File.Delete(path); Write(SttPath, "{ invalid panel legacy"); backups = Backups(SttPath);
        settings = new MainPanelSettingsService().Load();
        Check(settings.ManualPromptCount == 2 && !File.Exists(path) && File.ReadAllText(SttPath) == "{ invalid panel legacy" && Backups(SttPath).Length == backups.Length, "invalid legacy fallback leaves original source without quarantine or current-file save");
        service = new MainPanelSettingsService(); settings = service.Load(); service.SaveOrThrow(settings);
        Check(File.Exists(path) && File.ReadAllText(SttPath) == "{ invalid panel legacy", "explicit panel save creates separate current file after legacy failure");
        File.Delete(path); File.Delete(SttPath);
        Check(new MainPanelSettingsService().LoadAsync(null, TimeSpan.FromMilliseconds(50), false).GetAwaiter().GetResult().ManualPromptCount == 2, "panel async missing-file load uses explicitly offline provider");
        NoTemporaryWrites();
    }
    private static void AtomicWriteFailures()
    {
        byte[] toolsBefore = File.ReadAllBytes(ToolsPath);
        using (var locked = new FileStream(ToolsPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            try { Service.SaveTools(new List<ToolItem> { Tool("new_fixture") }); throw new Exception("locked tools replaced"); }
            catch (IOException) { checks++; }
        }
        Check(File.ReadAllBytes(ToolsPath).SequenceEqual(toolsBefore), "failed atomic tools replacement preserves prior bytes"); NoTemporaryWrites();
        Service.SaveTools(new List<ToolItem> { Tool("recovered_fixture") }); Service.InvalidateCache();
        Check(Service.LoadTools().Single().Name == "recovered_fixture", "tools atomic writer recovers after lock release");
        byte[] sttBefore = File.ReadAllBytes(SttPath); int logStart = SttLog().Length;
        var service = new SttSettingsService(); var settings = service.Load(); settings.WebSocketUrl = "ws://127.0.0.1:1/recovered";
        using (var locked = new FileStream(SttPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) service.Save(settings);
        Check(File.ReadAllBytes(SttPath).SequenceEqual(sttBefore) && SttLog().Substring(logStart).Contains("Save STT Settings Failed"), "failed atomic STT replacement preserves bytes and logs failure"); NoTemporaryWrites();
        service.Save(settings); Check(service.Load().WebSocketUrl == settings.WebSocketUrl, "STT atomic writer recovers after lock release");
    }
}
