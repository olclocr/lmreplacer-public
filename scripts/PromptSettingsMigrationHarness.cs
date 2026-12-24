using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using LMReplacer;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static class PromptSettingsMigrationHarness
{
    private static int checks;
    private static readonly Encoding Utf8 = new UTF8Encoding(false);
    private static string SourcePath => SettingsService.PromptsFilePath;
    private static string BackupPath => SourcePath + ".before-yaml-autoprompt-migration.bak";
    private static void Check(bool value, string message)
    {
        if (!value) throw new Exception(message);
        checks++;
    }
    private static T Field<T>(string name) => (T)typeof(SettingsService).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(SettingsService.Instance);
    private static JObject Prompt() => new JObject {
        ["Id"] = "c27a44bd-698e-441a-8746-6e9a9a888d36", ["Title"] = "fixture title", ["Description"] = "old plain policy",
        ["Prompt"] = "body {text}", ["CreatorId"] = "fixture creator", ["FutureField"] = new JObject { ["nested"] = 19 }
    };
    private static JArray Legacy(JObject prompt = null)
    {
        prompt = prompt ?? Prompt();
        prompt["InputDescriptions"] = new JArray(new JObject { ["InputType"] = "text", ["Description"] = "legacy text" });
        return new JArray(prompt);
    }
    private static void Setup(string json, string previousBackup = null)
    {
        if (File.Exists(BackupPath)) File.Delete(BackupPath);
        if (Directory.Exists(BackupPath)) Directory.Delete(BackupPath);
        File.WriteAllText(SourcePath, json, Utf8);
        if (previousBackup != null) File.WriteAllText(BackupPath, previousBackup, Utf8);
        SettingsService.Instance.InvalidateCache();
    }
    private static List<PromptItem> LoadVisible(out string diagnostic)
    {
        TextWriter original = Console.Out;
        using (var capture = new StringWriter())
        {
            try { Console.SetOut(capture); return SettingsService.Instance.LoadPrompts(); }
            finally { Console.SetOut(original); diagnostic = capture.ToString(); }
        }
    }
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify();
            string root = Path.GetFullPath(args[0]).TrimEnd('\\') + "\\";
            string sandbox = Path.GetFullPath(args[1]).TrimEnd('\\') + "\\";
            Check(root.StartsWith(sandbox, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("prompt-migration-"), "test-owned directory");
            Check(string.Equals(root, AppDomain.CurrentDomain.BaseDirectory, StringComparison.OrdinalIgnoreCase), "isolated process base");
            foreach (string path in new[] { SettingsService.AppFolderPath, SourcePath, SettingsService.ServerConfigFilePath })
                Check(Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase), "settings IO stays isolated");
            SettingsService.Instance.SaveServerSettings(new ServerSettings { PromptHubUrl = "" });
            ConversionAndBackups();
            NoOpAndAliases();
            QuarantineAndRecovery();
            LockedSource();
            Console.WriteLine("Prompt settings migration passed: " + checks + " production-assembly filesystem checks; no user settings or Hub accessed.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    private static void ConversionAndBackups()
    {
        var prompt = Prompt();
        prompt["InputDescriptions"] = new JArray {
            new JObject { ["InputType"] = " TEXT ", ["Description"] = "path\\root \"quoted\"\r\nnext\rline\nend\ttab" },
            new JObject { ["input_type"] = "red", ["description"] = "  " },
            new JObject { ["InputType"] = " ", ["Description"] = "ignored" },
            new JObject { ["InputType"] = "blue", ["Description"] = "" }, null, 7
        };
        prompt["inputDescriptions"] = new JArray(new JObject { ["InputType"] = "green", ["Description"] = "lower alias ignored" });
        string json = new JArray(prompt).ToString(Formatting.None) + "\r\n";
        string policy = "Description of input:\n  allof:\n    - \"{TEXT} path\\\\root \\\"quoted\\\"\\nnext\\nline\\nend\\ttab\"\n    - \"{red}   \"";
        Setup(json);
        var loaded = SettingsService.Instance.LoadPrompts();
        Check(loaded.Count == 1 && loaded[0].Description == policy, "exact YAML escaping/type trimming/description whitespace/upper alias precedence");
        Check(loaded[0].Title == "fixture title" && loaded[0].Prompt == "body {text}" && loaded[0].CreatorId == "fixture creator", "current model metadata retained");
        Check(File.ReadAllBytes(BackupPath).SequenceEqual(Utf8.GetBytes(json)), "pre-migration backup preserves original bytes");
        var migrated = JArray.Parse(File.ReadAllText(SourcePath));
        Check(migrated[0]["InputDescriptions"] == null && migrated[0]["inputDescriptions"] == null, "both legacy fields removed");
        var expected = (JObject)prompt.DeepClone(); expected.Remove("InputDescriptions"); expected.Remove("inputDescriptions"); expected["Description"] = policy;
        Check(JToken.DeepEquals(migrated, new JArray(expected)), "all unrelated/unknown JSON fields retained");
        byte[] after = File.ReadAllBytes(SourcePath);
        Check(ReferenceEquals(loaded, SettingsService.Instance.LoadPrompts()), "cached prompt list identity retained");
        SettingsService.Instance.InvalidateCache();
        Check(SettingsService.Instance.LoadPrompts()[0].Description == policy && File.ReadAllBytes(SourcePath).SequenceEqual(after), "second load is idempotent and does not rewrite migrated JSON");
        Check(File.ReadAllBytes(BackupPath).SequenceEqual(Utf8.GetBytes(json)), "second load keeps original backup");
        Setup(Legacy().ToString(), "older backup bytes");
        Check(SettingsService.Instance.LoadPrompts()[0].Description.Contains("{text} legacy text") && File.ReadAllText(BackupPath) == "older backup bytes", "existing migration backup never overwritten");
    }
    private static void NoOpAndAliases()
    {
        foreach (JToken descriptions in new JToken[] { new JArray(), new JArray(null, 9, new JObject()), new JArray(new JObject { ["InputType"] = "", ["Description"] = "missing type" }) })
        {
            var prompt = Prompt(); prompt["InputDescriptions"] = descriptions;
            string json = new JArray(prompt).ToString(); Setup(json);
            Check(SettingsService.Instance.LoadPrompts()[0].Description == "old plain policy", "empty/unusable legacy descriptions preserve existing Description");
            Check(JArray.Parse(File.ReadAllText(SourcePath))[0]["InputDescriptions"] == null && File.ReadAllText(BackupPath) == json, "empty legacy array still migrates/removes field with backup");
        }
        var lower = Prompt(); lower["inputDescriptions"] = new JArray(new JObject { ["input_type"] = "clipboard", ["description"] = "lower case" });
        Setup(new JArray(lower).ToString());
        Check(SettingsService.Instance.LoadPrompts()[0].Description == "Description of input:\n  allof:\n    - \"{clipboard} lower case\"", "lower property aliases migrate");
        foreach (JToken nonArray in new JToken[] { JValue.CreateNull(), new JObject(), new JValue("legacy scalar") })
        {
            var prompt = Prompt(); prompt["InputDescriptions"] = nonArray;
            prompt["inputDescriptions"] = new JArray(new JObject { ["InputType"] = "text", ["Description"] = "ignored" });
            string json = new JArray(prompt).ToString(Formatting.None) + " \r\n"; Setup(json);
            Check(SettingsService.Instance.LoadPrompts()[0].Description == "old plain policy", "non-array upper field blocks lower alias under existing null-coalescing semantics");
            Check(File.ReadAllText(SourcePath) == json && !File.Exists(BackupPath), "non-array descriptions are a byte-preserving no-op");
        }
        string current = new JArray(Prompt()).ToString(Formatting.None) + "\r\n"; Setup(current);
        Check(SettingsService.Instance.LoadPrompts()[0].Description == "old plain policy" && File.ReadAllText(SourcePath) == current && !File.Exists(BackupPath), "current Description-only JSON is untouched");
        Setup("[]\r\n");
        Check(SettingsService.Instance.LoadPrompts().Count == 0 && File.ReadAllText(SourcePath) == "[]\r\n" && !File.Exists(BackupPath), "empty prompt list no-op");
    }
    private static void QuarantineAndRecovery()
    {
        foreach (string invalid in new[] { "not JSON", "null", "{\"root\":1}", "[ {\"InputDescriptions\":" })
        {
            Setup(invalid);
            string diagnostic;
            var loaded = LoadVisible(out diagnostic);
            string recovery = Field<string>("_promptRecoveryBackupPath");
            Check(loaded.Count == 0 && Field<bool>("_promptLoadFailed") && diagnostic.Contains("[Settings Load Error]"), "invalid JSON failure remains visible and flagged");
            Check(!File.Exists(SourcePath) && File.Exists(recovery) && File.ReadAllText(recovery) == invalid, "invalid source quarantined intact");
            Check(!File.Exists(BackupPath), "invalid root does not create migration backup");
            SettingsService.Instance.SavePrompts(new List<PromptItem> { new PromptItem { Title = "repaired", Description = "current" } });
            Check(!Field<bool>("_promptLoadFailed") && File.Exists(recovery), "save recovery resets failure while retaining quarantine");
            SettingsService.Instance.InvalidateCache();
            Check(SettingsService.Instance.LoadPrompts().Single().Title == "repaired", "same service recovers after invalid input");
        }
        string legacy = Legacy().ToString(); Setup(legacy); Directory.CreateDirectory(BackupPath);
        string failure;
        Check(LoadVisible(out failure).Count == 0 && failure.Contains("[Settings Load Error]"), "unwritable backup blocks migration visibly");
        string quarantined = Field<string>("_promptRecoveryBackupPath");
        Check(File.ReadAllText(quarantined) == legacy && !File.Exists(SourcePath), "backup failure preserves/quarantines source");
        Directory.Delete(BackupPath);
        SettingsService.Instance.SavePrompts(new List<PromptItem> { new PromptItem { Title = "backup repaired" } });
        Check(SettingsService.Instance.LoadPrompts()[0].Title == "backup repaired", "recovery after backup failure");
    }
    private static void LockedSource()
    {
        string legacy = Legacy().ToString(); Setup(legacy);
        using (var locked = new FileStream(SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            string diagnostic;
            Check(LoadVisible(out diagnostic).Count == 0 && diagnostic.Contains("[Settings Load Error]"), "locked replacement failure remains visible");
            Check(File.ReadAllText(SourcePath) == legacy && File.ReadAllText(BackupPath) == legacy, "locked source and migration backup stay intact");
            Check(Field<bool>("_promptLoadFailed") && Field<string>("_promptRecoveryBackupPath") == null, "failed quarantine is not reported as successful");
            try { SettingsService.Instance.SavePrompts(new List<PromptItem>()); throw new Exception("unquarantined source overwritten"); }
            catch (IOException ex) { Check(ex.Message.Contains("quarantined safely"), "save guard prevents loss of unquarantined data"); }
        }
        SettingsService.Instance.InvalidateCache();
        Check(SettingsService.Instance.LoadPrompts()[0].Description.Contains("{text} legacy text") && !Field<bool>("_promptLoadFailed"), "same service recovers after releasing file lock");
        Check(!Directory.GetFiles(AppDomain.CurrentDomain.BaseDirectory, ".prompts.json.*.tmp").Any(), "atomic-write temporary files cleaned on failure and recovery");
    }
}
