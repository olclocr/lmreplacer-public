using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using LMReplacer;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static class SettingsSecretCodecHarness
{
    private static readonly Assembly App = typeof(SettingsService).Assembly;
    private static readonly Type Codec = App.GetType("LMReplacer.SettingsSecretCodec") ?? typeof(SettingsService);
    private static readonly byte[] Entropy = Encoding.Unicode.GetBytes("ReplacerLM_Salt_Value");
    private static int checks;
    private static void Check(bool value, string message)
    {
        if (!value) throw new Exception(message);
        checks++;
    }
    private static string Invoke(string name, params object[] args)
    {
        try { return (string)Codec.GetMethod(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Invoke(null, args); }
        catch (TargetInvocationException ex) { throw ex.InnerException; }
    }
    private static string Protect(string value, bool keep = false) => Invoke("ProtectSecret", value, keep);
    private static string Unprotect(string value, bool plain = false, bool keep = false, bool fail = false) => Invoke("UnprotectSecret", value, plain, keep, fail);
    private static T Field<T>(string name) => (T)typeof(SettingsService).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(SettingsService.Instance);
    private static string NativeDecode(string value) => Encoding.Unicode.GetString(ProtectedData.Unprotect(Convert.FromBase64String(value), Entropy, DataProtectionScope.CurrentUser));
    private static string WrongEntropy() => Convert.ToBase64String(ProtectedData.Protect(Encoding.Unicode.GetBytes("fixture wrong-entropy value"), Encoding.Unicode.GetBytes("fixture-other-entropy"), DataProtectionScope.CurrentUser));
    private static ServerSettings Settings(string api, string ocr) => new ServerSettings { ApiKey = api, OcrApiKey = ocr, ServiceProvider = "vllm", PromptHubUrl = "", ModelName = "fixture model" };
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify();
            string root = Path.GetFullPath(args[0]).TrimEnd('\\') + "\\";
            string sandbox = Path.GetFullPath(args[1]).TrimEnd('\\') + "\\";
            Check(root.StartsWith(sandbox, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("settings-secret-"), "test-owned directory");
            Check(string.Equals(root, AppDomain.CurrentDomain.BaseDirectory, StringComparison.OrdinalIgnoreCase), "isolated process base");
            // Async invalid-file fallback must use test-owned offline defaults.
            string defaultsPath = Path.Combine(args[0], "default_settings.local.json");
            var defaults = JObject.Parse(File.ReadAllText(defaultsPath));
            defaults["bootstrap_webhub_url"] = ""; defaults["server_settings"]["prompt_hub_url"] = "";
            File.WriteAllText(defaultsPath, defaults.ToString(), new UTF8Encoding(false));
            foreach (string path in new[] { SettingsService.AppFolderPath, SettingsService.ServerConfigFilePath, SettingsService.LogFilePath })
                Check(Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase), "settings/log writes stay isolated");
            CodecBehavior();
            Task.Run(PersistenceBehavior).GetAwaiter().GetResult();
            Console.WriteLine("Settings secret codec passed: " + checks + " production-assembly CurrentUser DPAPI/filesystem checks; fixture secrets only, no Hub accessed.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    private static void CodecBehavior()
    {
        foreach (string value in new string[] { null, "", "  fixture key  ", "한글 🔑\r\nline\t", "YOUR_API_KEY_HERE", "QmFzZTY0IGZpeHR1cmU=" })
        foreach (bool keep in new[] { false, true })
        for (int round = 0; round < 2; round++)
        {
            string protectedValue = Protect(value, keep);
            if (string.IsNullOrEmpty(value) || (keep && value == "YOUR_API_KEY_HERE"))
                Check(protectedValue == value, "null/empty/kept-placeholder encoding unchanged");
            else
                Check(protectedValue != value && NativeDecode(protectedValue) == value, "saved format remains Unicode/Base64/CurrentUser DPAPI with existing entropy");
            Check(Unprotect(protectedValue, false, keep, true) == value, "codec round trip preserves plaintext including whitespace/Unicode");
        }
        foreach (string value in new string[] { null, "" })
        foreach (bool plain in new[] { false, true })
        foreach (bool keep in new[] { false, true })
        foreach (bool fail in new[] { false, true })
            Check(Unprotect(value, plain, keep, fail) == value, "empty decode bypasses flags");
        foreach (bool plain in new[] { false, true })
        foreach (bool fail in new[] { false, true })
            Check(Unprotect("YOUR_API_KEY_HERE", plain, true, fail) == "YOUR_API_KEY_HERE", "placeholder bypass precedes strict decode failure");
        foreach (string invalid in new[] { "fixture-invalid-base64!", Convert.ToBase64String(new byte[] { 1, 2, 3 }), WrongEntropy() })
        foreach (bool plain in new[] { false, true })
        foreach (bool keep in new[] { false, true })
        foreach (bool fail in new[] { false, true })
        {
            if (fail)
            {
                try { Unprotect(invalid, plain, keep, true); throw new Exception("invalid secret accepted in strict mode"); }
                catch (CryptographicException ex) { Check(ex.Message.StartsWith("Stored secret could not be ") && ex.InnerException != null && !ex.ToString().Contains(invalid), "strict decoder keeps visible generic failure without secret disclosure"); }
            }
            else Check(Unprotect(invalid, plain, keep, false) == (plain ? invalid : ""), "existing plaintext/empty compatibility fallback preserved");
        }
    }
    private static async Task PersistenceBehavior()
    {
        foreach (string api in new string[] { null, "", "YOUR_API_KEY_HERE", "fixture-api-secret 한글" })
        foreach (string ocr in new string[] { null, "", "YOUR_API_KEY_HERE", "fixture-ocr-secret" })
        {
            var source = Settings(api, ocr); string before = JsonConvert.SerializeObject(source);
            SettingsService.Instance.SaveServerSettings(source);
            Check(JsonConvert.SerializeObject(source) == before && ReferenceEquals(source, SettingsService.Instance.LoadServerSettings()), "save keeps source plaintext and cache identity");
            var saved = JObject.Parse(File.ReadAllText(SettingsService.ServerConfigFilePath));
            string encodedApi = (string)saved["ApiKey"], encodedOcr = (string)saved["OcrApiKey"];
            Check(string.IsNullOrEmpty(api) || api == "YOUR_API_KEY_HERE" ? encodedApi == api : encodedApi != api && NativeDecode(encodedApi) == api, "API persisted encoding/placeholder policy");
            Check(string.IsNullOrEmpty(ocr) ? encodedOcr == ocr : encodedOcr != ocr && NativeDecode(encodedOcr) == ocr, "OCR persisted encoding includes placeholder value");
            SettingsService.Instance.InvalidateCache();
            var loaded = SettingsService.Instance.LoadServerSettings();
            Check(loaded.ApiKey == api && loaded.OcrApiKey == ocr && loaded.ModelName == "fixture model", "sync persisted secret round trip");
            SettingsService.Instance.InvalidateCache();
            loaded = await SettingsService.Instance.LoadServerSettingsAsync();
            Check(loaded.ApiKey == api && loaded.OcrApiKey == ocr && !Field<bool>("_serverSettingsLoadFailed"), "async persisted secret round trip");
        }
        foreach (bool asyncLoad in new[] { false, true })
        foreach (string legacyOcr in new[] { "fixture-legacy-ocr!", WrongEntropy() })
        {
            SettingsService.Instance.SaveServerSettings(Settings("fixture-valid-api", "initial ocr"));
            var saved = JObject.Parse(File.ReadAllText(SettingsService.ServerConfigFilePath)); saved["OcrApiKey"] = legacyOcr;
            File.WriteAllText(SettingsService.ServerConfigFilePath, saved.ToString()); SettingsService.Instance.InvalidateCache();
            var loaded = asyncLoad ? await SettingsService.Instance.LoadServerSettingsAsync() : SettingsService.Instance.LoadServerSettings();
            Check(loaded.ApiKey == "fixture-valid-api" && loaded.OcrApiKey == legacyOcr && !Field<bool>("_serverSettingsLoadFailed"), "OCR legacy fallback does not trigger API-style quarantine");
            Check(File.Exists(SettingsService.ServerConfigFilePath), "OCR compatibility load retains source file");
        }
        foreach (bool asyncLoad in new[] { false, true })
        foreach (string invalidApi in new[] { "fixture-invalid-api!", WrongEntropy() })
        {
            SettingsService.Instance.SaveServerSettings(Settings("initial api", "initial ocr"));
            var saved = JObject.Parse(File.ReadAllText(SettingsService.ServerConfigFilePath)); saved["ApiKey"] = invalidApi;
            string raw = saved.ToString(); File.WriteAllText(SettingsService.ServerConfigFilePath, raw); SettingsService.Instance.InvalidateCache();
            TextWriter original = Console.Out; string diagnostic;
            using (var capture = new StringWriter())
            {
                try
                {
                    Console.SetOut(capture);
                    var loaded = asyncLoad ? await SettingsService.Instance.LoadServerSettingsAsync() : SettingsService.Instance.LoadServerSettings();
                    Check(loaded.ApiKey != invalidApi && Field<bool>("_serverSettingsLoadFailed"), "strict API decryption failure uses existing flagged fallback");
                }
                finally { Console.SetOut(original); diagnostic = capture.ToString(); }
            }
            string backup = Field<string>("_serverSettingsRecoveryBackupPath");
            Check(!File.Exists(SettingsService.ServerConfigFilePath) && File.Exists(backup) && File.ReadAllText(backup) == raw, "strict API failure quarantines source intact");
            Check(diagnostic.Contains("[Settings Load Error]") && !diagnostic.Contains(invalidApi), "console failure diagnostics retain visibility without invalid-secret contents");
            SettingsService.Instance.SaveServerSettings(Settings("repaired api", "repaired ocr")); SettingsService.Instance.InvalidateCache();
            var repaired = await SettingsService.Instance.LoadServerSettingsAsync();
            Check(repaired.ApiKey == "repaired api" && repaired.OcrApiKey == "repaired ocr" && !Field<bool>("_serverSettingsLoadFailed") && File.Exists(backup), "same owner recovers after strict secret failure without losing quarantine");
        }
    }
}
