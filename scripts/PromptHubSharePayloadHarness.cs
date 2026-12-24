using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using LMReplacer;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static class PromptHubSharePayloadHarness
{
    private static int checks;
    private static readonly JArray Evidence = new JArray();
    private static void Check(bool value, string message)
    {
        if (!value) throw new Exception(message);
        checks++;
    }
    private static PromptItem Prompt() => new PromptItem {
        Id = Guid.Parse("58d7b185-c519-42fa-8395-66baa55c35ab"), CreatorId = "fixture creator", Title = "title 한글", Description = "Description of input:\n  allof:\n    - \"{text} fixture\"",
        Prompt = "body {text}", Arguments = new List<string> { "text", "custom" }, Keywords = new List<string> { "key" },
        SystemPrompt = "LEGACY SYSTEM", ActionType = PromptActionType.None, ToolNone = true, ReasoningEffort = "high"
    };
    private static ServerSettings Settings() => new ServerSettings {
        PromptHubUrl = "", ModelName = "fixture model", Temperature = 0.7, UseModelDefaultTemperature = false,
        ApiKey = "fixture-api-secret", OcrApiKey = "fixture-ocr-secret", BaseSystemPrompt = "PRIVATE GLOBAL SYSTEM"
    };
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify();
            string root = Path.GetFullPath(args[0]).TrimEnd('\\') + "\\";
            string sandbox = Path.GetFullPath(args[1]).TrimEnd('\\') + "\\";
            Check(root.StartsWith(sandbox, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("hub-share-"), "test-owned directory");
            Check(string.Equals(root, AppDomain.CurrentDomain.BaseDirectory, StringComparison.OrdinalIgnoreCase), "isolated process base");
            Check(Path.GetFullPath(SettingsService.AppFolderPath).StartsWith(root, StringComparison.OrdinalIgnoreCase), "isolated settings and logs");
            SettingsService.Instance.SaveServerSettings(Settings());
            Task.Run(Contracts).GetAwaiter().GetResult();
            File.WriteAllText(Path.Combine(args[0], "share-payloads.json"), Evidence.ToString(Formatting.Indented), new UTF8Encoding(false));
            Console.WriteLine("Prompt Hub share payload passed: " + checks + " production-assembly HTTP checks; " + Evidence.Count + " fixture payloads captured; no real Hub accessed.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    private static async Task<JObject> Share(string name, PromptItem prompt, ServerSettings settings, List<ToolItem> tools = null, bool pythonValid = true, int[] statuses = null)
    {
        string beforePrompt = JsonConvert.SerializeObject(prompt), beforeSettings = JsonConvert.SerializeObject(settings), beforeTools = JsonConvert.SerializeObject(tools);
        var wires = await Capture(name, async client => {
            var result = await client.SharePromptAsync(prompt, settings, tools);
            Check(result.Success, "share acknowledgement succeeds: " + name);
        }, statuses ?? new[] { 200 }, pythonValid);
        Check(JsonConvert.SerializeObject(prompt) == beforePrompt && JsonConvert.SerializeObject(settings) == beforeSettings && JsonConvert.SerializeObject(tools) == beforeTools, "share does not mutate prompt/settings/catalog: " + name);
        return wires.Last();
    }
    private static async Task Contracts()
    {
        var settings = Settings(); var prompt = Prompt();
        var body = await Share("default", prompt, settings);
        Check((string)body["prompt_id"] == prompt.Id.ToString() && (string)body["creator_id"] == "fixture creator" && (string)body["title"] == "title 한글" && (string)body["prompt_content"] == "body {text}", "identity and prompt fields");
        Check((string)body["description"] == prompt.Description && (string)body["system_prompt"] == "LEGACY SYSTEM" && (string)body["rag_content"] == "", "description-only policy and legacy system/RAG");
        Check(body["arguments"].Values<string>().SequenceEqual(new[] { "text", "custom" }) && body["keywords"].Values<string>().SequenceEqual(new[] { "key" }) && (bool)body["is_public"], "argument/keyword order and public flag");
        Check((string)body["operation_method"] == "NoAction" && (string)body["shared_model_name"] == "fixture model" && (double)body["shared_temperature"] == 0.7 && !(bool)body["shared_use_model_default_temperature"], "action compatibility and shared model settings");
        Check(body["reasoning_effort"] == null && body["enable_thinking"] == null && body["tools"] == null && body["parent_prompt_id"] == null && body["selected_following_action_preset_id"] == null, "current omitted fields and nullable omission preserved");
        Check(body["following_action_presets"] is JArray && !body["following_action_presets"].Any(), "empty presets serialized as array");
        var preset = new SystemPromptPreset { Id = Guid.Parse("e345d25b-a6b6-4c55-8b2e-d4bcb120b2fe"), Name = "linked", Content = "CURRENT LINKED SYSTEM" };
        settings.SystemPrompts = new List<SystemPromptPreset> { preset };
        prompt.SystemPromptId = preset.Id; prompt.EnableThinking = false; prompt.ParentPromptId = "parent fixture";
        prompt.ActionType = PromptActionType.Clipboard; prompt.PostActionDelaySeconds = 1.5m; prompt.PostActionHotkey = Keys.F8; prompt.PostActionHotkeyModifiers = 6;
        var action = new FollowingActionPreset { Id = Guid.Parse("cbe5ca3b-9196-4a44-8712-42ff460f1e92"), Name = null, Description = null, PopupSkip = true, ActionType = PromptActionType.None, PostActionDelaySeconds = 2.5m, PostActionHotkey = Keys.F9, PostActionHotkeyModifiers = 3 };
        prompt.FollowingActionPresets = new List<FollowingActionPreset> { null, action }; prompt.SelectedFollowingActionPresetId = action.Id; prompt.UseAiFollowingAction = true;
        body = await Share("linked-presets", prompt, settings);
        Check((string)body["system_prompt"] == preset.Content && (bool)body["enable_thinking"] == false && (string)body["parent_prompt_id"] == "parent fixture", "linked system takes priority and nullable false retained");
        Check((string)body["operation_method"] == "Clipboard" && (decimal)body["post_action_delay_seconds"] == 1.5m && (int)body["post_action_hotkey"] == (int)Keys.F8 && (uint)body["post_action_hotkey_modifiers"] == 6, "post-action fields preserved");
        var projected = body["following_action_presets"].Single();
        Check((bool)projected["popup_skip"], "PopupSkip is included in the shared preset");
        var parser = typeof(PromptItem).Assembly.GetType("LMReplacer.PromptHubImportPayloadParser");
        var preparation = (PromptHubImportPreparation)parser.GetMethod("BuildPreparation").Invoke(null,
            new object[] { body, "http://fixture.invalid", prompt.CreatorId, prompt.Id.ToString(), new List<PromptItem>(), new List<ToolItem>() });
        Check(preparation.ImportedPrompt.FollowingActionPresets.Single().PopupSkip, "Shared popup policy survives desktop import");
        ((JObject)projected).Remove("popup_skip");
        preparation = (PromptHubImportPreparation)parser.GetMethod("BuildPreparation").Invoke(null,
            new object[] { body, "http://fixture.invalid", prompt.CreatorId, prompt.Id.ToString(), new List<PromptItem>(), new List<ToolItem>() });
        Check(!preparation.ImportedPrompt.FollowingActionPresets.Single().PopupSkip, "Older Hub presets default to normal popup behavior");
        Check((string)projected["following_action_preset_id"] == action.Id.ToString() && (string)projected["name"] == "" && (string)projected["description"] == "" && (string)projected["operation_method"] == "NoAction" && (decimal)projected["post_action_delay_seconds"] == 2.5m && (int)projected["post_action_hotkey"] == (int)Keys.F9 && (uint)projected["post_action_hotkey_modifiers"] == 3, "preset projection skips null and preserves identity/values");
        Check((bool)body["use_ai_following_action"] && (string)body["selected_following_action_preset_id"] == action.Id.ToString(), "selected preset and AI mode fields");
        settings.UseModelDefaultTemperature = true; prompt.Description = null; prompt.Arguments = null; prompt.Keywords = null; prompt.FollowingActionPresets = null; prompt.SystemPromptId = null; prompt.SystemPrompt = null;
        body = await Share("nullable-default-model", prompt, settings);
        Check(body["shared_temperature"] == null && (bool)body["shared_use_model_default_temperature"] && (string)body["description"] == "" && body["system_prompt"] == null && body["arguments"] == null && body["keywords"] == null && !body["following_action_presets"].Any(), "default-temperature and legacy/null omission semantics");
        prompt = Prompt(); prompt.ToolNone = false; prompt.Tools = new List<string> { "valid", "VALID", " " };
        var valid = new ToolItem { Name = "valid", IsActive = false, Description = "fixture tool", ParametersJson = "{\"type\":\"object\"}", ScriptBody = "var result = {};" };
        var tools = new List<ToolItem> { valid, new ToolItem { Name = "invalid", ParametersJson = "bad JSON", ScriptBody = "var result = {};" } };
        body = await Share("resolved-tool", prompt, settings, tools);
        Check(body["tools"].Count() == 1 && (string)body["tools"][0]["name"] == "valid" && (string)body["tools"][0]["script_body"] == valid.ScriptBody && body["tools"][0]["is_active"] == null, "share resolves unique valid tools even when inactive under existing share policy");
        prompt.Tools = new List<string> { "missing", "invalid", " valid " };
        body = await Share("legacy-name-fallback", prompt, settings, tools, false);
        Check(body["tools"].Values<string>().SequenceEqual(new[] { "missing", "invalid", " valid " }), "unknown/invalid/untrimmed names retain existing fallback strings");
        prompt.ToolNone = true;
        body = await Share("disabled-tools", prompt, settings, tools);
        Check(body["tools"] == null && (bool)body["tool_none"], "tool none omits resolved tools");
        body = await Share("retry", prompt, settings, tools, true, new[] { 500, 200 });
        var unavailable = await new ManagementHubClient("").SharePromptAsync(null, null);
        Check(unavailable.FailureKind == PromptHubFailureKind.Disabled, "disabled Hub preflight precedes argument validation");
        var invalid = await new ManagementHubClient("http://127.0.0.1:1").SharePromptAsync(null, settings);
        Check(invalid.FailureKind == PromptHubFailureKind.InvalidRequest && !invalid.Success, "invalid request rejected before network");
        await Capture("http-error", async client => {
            var result = await client.SharePromptAsync(prompt, settings, tools);
            Check(!result.Success && result.FailureKind == PromptHubFailureKind.HttpStatus && (int)result.StatusCode == 422 && result.Message.Contains("fixture detail"), "HTTP failure remains typed and visible");
        }, new[] { 422 });
        prompt.SystemPromptId = Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff");
        await Capture("preparation-recovery", async client => {
            var failed = await client.SharePromptAsync(prompt, settings, tools);
            Check(!failed.Success && failed.FailureKind == PromptHubFailureKind.Unexpected && failed.Exception is InvalidOperationException, "missing linked system fails visibly before sending");
            prompt.SystemPromptId = preset.Id;
            Check((await client.SharePromptAsync(prompt, settings, tools)).Success, "same client recovers after preparation failure");
        }, new[] { 200 });
        using (var cts = new CancellationTokenSource())
        {
            cts.Cancel();
            try { await new ManagementHubClient("").SharePromptAsync(null, null, null, cts.Token); throw new Exception("pre-cancel ignored"); }
            catch (OperationCanceledException) { checks++; }
        }
        using (var cts = new CancellationTokenSource())
        {
            await Capture("cancelled", async client => {
                try { await client.SharePromptAsync(prompt, settings, tools, cts.Token); throw new Exception("in-flight cancel ignored"); }
                catch (OperationCanceledException) { checks++; }
            }, new[] { 0 }, true, () => cts.Cancel());
        }
        await Share("repeated-after-errors", prompt, settings, tools);
    }
    private static async Task<List<JObject>> Capture(string name, Func<ManagementHubClient, Task> action, int[] statuses, bool pythonValid = true, Action received = null)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        var client = new ManagementHubClient("http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port);
        var server = Task.Run(async () => {
            var captured = new List<JObject>();
            foreach (int status in statuses)
            using (var socket = await listener.AcceptTcpClientAsync())
            using (var stream = socket.GetStream())
            {
                var header = new List<byte>();
                while (true)
                {
                    int value = stream.ReadByte(); if (value < 0) throw new IOException("Missing request headers"); header.Add((byte)value); int count = header.Count;
                    if (count >= 4 && header[count - 4] == 13 && header[count - 3] == 10 && header[count - 2] == 13 && header[count - 1] == 10) break;
                }
                string headers = Encoding.ASCII.GetString(header.ToArray());
                Check(headers.StartsWith("POST /api/prompts HTTP/1.1") && headers.IndexOf("application/json", StringComparison.OrdinalIgnoreCase) >= 0 && headers.IndexOf("Authorization:", StringComparison.OrdinalIgnoreCase) < 0, "existing route/content type/authorization headers preserved");
                int length = int.Parse(headers.Split(new[] { "\r\n" }, StringSplitOptions.None).Single(line => line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)).Split(':')[1]);
                byte[] bytes = new byte[length]; int read = 0;
                while (read < length) { int count = await stream.ReadAsync(bytes, read, length - read); if (count == 0) throw new IOException("Short request body"); read += count; }
                string raw = Encoding.UTF8.GetString(bytes);
                Check(!raw.Contains("fixture-api-secret") && !raw.Contains("fixture-ocr-secret") && !raw.Contains("PRIVATE GLOBAL SYSTEM"), "only allowed prompt metadata leaves settings boundary");
                var body = JObject.Parse(raw); captured.Add(body);
                Evidence.Add(new JObject { ["case"] = name + "-" + captured.Count, ["python_valid"] = pythonValid, ["body"] = body.DeepClone() });
                received?.Invoke();
                if (status == 0) { await Task.Delay(250); continue; }
                byte[] response = Encoding.UTF8.GetBytes(status >= 400 ? "{\"detail\":\"fixture detail\"}" : "{\"status\":\"success\"}");
                byte[] prefix = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + " Fixture\r\nContent-Type: application/json\r\nContent-Length: " + response.Length + "\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(prefix, 0, prefix.Length); await stream.WriteAsync(response, 0, response.Length);
            }
            return captured;
        });
        try
        {
            Task request = action(client);
            if (await Task.WhenAny(request, Task.Delay(15000)) != request) throw new TimeoutException("Share fixture exceeded 15 seconds");
            await request;
            var result = await server;
            if (result.Count > 1) Check(result.All(body => JToken.DeepEquals(body, result[0])), "retry request payloads remain identical");
            return result;
        }
        finally { listener.Stop(); }
    }
}
