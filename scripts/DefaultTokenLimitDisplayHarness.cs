using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using LMReplacer;
using Newtonsoft.Json.Linq;

internal static class DefaultTokenLimitDisplayHarness
{
    private static int checks;
    private static string root;
    private static readonly Type ProviderType = typeof(ServerSettings).Assembly.GetType("LMReplacer.DefaultSettingsProvider");
    private static readonly Type OptionsType = typeof(ServerSettings).Assembly.GetType("LMReplacer.DefaultSettingsLoadOptions");
    private static readonly FieldInfo LabelField = typeof(SettingForm).GetField("LblMaxTokens", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly MethodInfo Refresh = typeof(SettingForm).GetMethod("UpdateMaxTokensLabel", BindingFlags.Instance | BindingFlags.NonPublic);
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
        checks++;
    }
    private static string LocalPath => Path.Combine(root, "default_settings.local.json");
    private static object Provider => ProviderType.GetProperty("Instance").GetValue(null);
    private static JObject Bundle()
    {
        return JObject.Parse(@"{'schema_version':1,'bootstrap_webhub_url':'','server_settings':{'base_url':'http://127.0.0.1:1','model_name':'fixture','ocr_api_url':'http://127.0.0.1:1','ocr_model_name':'fixture','prompt_hub_url':''},'server_runtime':{}}");
    }
    private static JToken[] Slots(JObject bundle)
    {
        return new[] { bundle["server_settings"], bundle["server_settings"], bundle["server_runtime"], bundle["server_runtime"] };
    }
    private static readonly string[] Names = { "max_tokens", "max_model_len", "max_model_len", "model_len" };
    private static void Load(JObject bundle)
    {
        File.WriteAllText(LocalPath, bundle.ToString());
        var options = Activator.CreateInstance(OptionsType);
        OptionsType.GetProperty("AllowWebHub").SetValue(options, false);
        OptionsType.GetProperty("UseCache").SetValue(options, false);
        OptionsType.GetProperty("BypassCache").SetValue(options, true);
        var task = (Task)ProviderType.GetMethod("LoadAsync").Invoke(Provider, new[] { options });
        task.GetAwaiter().GetResult();
        object result = task.GetType().GetProperty("Result").GetValue(task);
        Check((string)result.GetType().GetProperty("Source").GetValue(result) == "local", "real offline provider loads local fixture");
    }
    private static void Display(SettingForm form, Label label, string expected)
    {
        label.Text = "stale fixture text";
        Refresh.Invoke(form, null);
        Check(label.Text == expected, "label expected '" + expected + "', actual '" + label.Text + "'");
        Refresh.Invoke(form, null);
        Check(label.Text == expected, "repeat display is stable");
        Check(!label.IsHandleCreated, "display check never opens a label window");
    }
    private sealed class ValueCase
    {
        internal JToken Value;
        internal string Display;
        internal ValueCase(JToken value, string display) { Value = value; Display = display; }
    }
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify();
            root = Path.GetFullPath(args[0]).TrimEnd('\\') + "\\";
            string sandbox = Path.GetFullPath(args[1]).TrimEnd('\\') + "\\";
            Check(root.StartsWith(sandbox, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("token-limit-"), "fixture-only directory required");
            Check(string.Equals(root, AppDomain.CurrentDomain.BaseDirectory, StringComparison.OrdinalIgnoreCase), "isolated application base");
            Check(Path.GetFullPath(SettingsService.AppFolderPath).TrimEnd('\\') + "\\" == root, "settings directory is fixture-owned");
            var form = (SettingForm)FormatterServices.GetUninitializedObject(typeof(SettingForm));
            File.Delete(LocalPath);
            Refresh.Invoke(form, null);
            Check(!File.Exists(LocalPath), "missing label guard does not load defaults");
            using (var label = new Label())
            {
                LabelField.SetValue(form, label);
                File.WriteAllText(LocalPath, "{ invalid fixture JSON");
                Display(form, label, "");
                File.WriteAllText(LocalPath, Bundle().ToString());
                Display(form, label, "");
                var values = new[] {
                    new ValueCase(JValue.CreateNull(), ""), new ValueCase(0, ""), new ValueCase(-1, ""),
                    new ValueCase(1, "1"), new ValueCase(4096L, "4096"), new ValueCase(long.MaxValue, "9223372036854775807"),
                    new ValueCase(long.MinValue, ""), new ValueCase(4096.0m, "4096"), new ValueCase(1.25m, ""),
                    new ValueCase("", ""), new ValueCase(" ", ""), new ValueCase("64", "64"),
                    new ValueCase(" 64 ", "64"), new ValueCase("+32", "32"), new ValueCase("00003", "3"),
                    new ValueCase("1,234", "1234"), new ValueCase("1,5", "15"), new ValueCase("1.000", "1"),
                    new ValueCase("1.5", ""), new ValueCase("2e3", ""), new ValueCase("not a number", ""),
                    new ValueCase("9223372036854775807", "9223372036854775807"), new ValueCase("9223372036854775808", ""),
                    new ValueCase(decimal.MaxValue, ""), new ValueCase(true, ""), new ValueCase(new JArray(42), ""),
                    new ValueCase(new JObject { ["value"] = 42 }, ""), new ValueCase(new JValue(new DateTime(2026, 1, 2)), "")
                };
                CultureInfo previous = Thread.CurrentThread.CurrentCulture;
                try
                {
                    foreach (string culture in new[] { "en-US", "fr-FR", "th-TH" })
                    {
                        Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                        for (int slot = 0; slot < 4; slot++)
                        foreach (var value in values)
                        {
                            var bundle = Bundle();
                            Slots(bundle)[slot][Names[slot]] = value.Value.DeepClone();
                            Load(bundle);
                            string bytesBefore = File.ReadAllText(LocalPath);
                            Display(form, label, value.Display);
                            Check(File.ReadAllText(LocalPath) == bytesBefore, "metadata display never rewrites defaults");
                        }
                        for (int first = 0; first < 4; first++)
                        {
                            var bundle = Bundle();
                            for (int slot = 0; slot < 4; slot++) Slots(bundle)[slot][Names[slot]] = slot < first ? new JValue("invalid") : new JValue(100 + slot);
                            Load(bundle);
                            Display(form, label, (100 + first).ToString(CultureInfo.InvariantCulture));
                        }
                        var missingRuntime = Bundle(); missingRuntime.Remove("server_runtime");
                        Load(missingRuntime); Display(form, label, "");
                        var explicitNullRuntime = Bundle(); explicitNullRuntime["server_runtime"] = JValue.CreateNull();
                        Load(explicitNullRuntime); Display(form, label, "");
                    }
                }
                finally { Thread.CurrentThread.CurrentCulture = previous; }
            }
            Console.WriteLine("Default token limit display passed: " + checks + " production-label/provider checks; no window or real Hub accessed.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
