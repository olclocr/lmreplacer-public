using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LMReplacer;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static class ToolExecutionPolicyEvidenceHarness
{
    private const string Marker = "FIXTURE_EXECUTED_CONSTANT";
    private static int checks;
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); checks++; }
    private static ToolItem Tool(string name, string required = "x", bool active = true)
        => new ToolItem { Name = name, IsActive = active, Description = "constant-only evidence fixture", ScriptBody = "'" + Marker + "'", ParametersJson = "{\"type\":\"object\",\"properties\":{\"" + required + "\":{\"type\":\"number\"}},\"required\":[\"" + required + "\"]}" };
    private static string Reply(string toolName, bool pseudo, string arguments, bool final = false)
    {
        var message = new JObject { ["role"] = "assistant", ["content"] = final ? "fixture final" : pseudo ? arguments : null };
        if (!pseudo && !final) message["tool_calls"] = JArray.FromObject(new[] { new ToolCall { Id = "fixture_native_id", Type = "function", Function = new FunctionCall { Name = toolName, Arguments = arguments } } });
        return new JObject { ["choices"] = new JArray(new JObject { ["message"] = message, ["finish_reason"] = final || pseudo ? "stop" : "tool_calls" }), ["usage"] = JObject.FromObject(new { prompt_tokens = 2, completion_tokens = 3, total_tokens = 5 }) }.ToString(Formatting.None);
    }
    private static async Task<List<JObject>> Serve(TcpListener listener, string[] replies)
    {
        var requests = new List<JObject>();
        foreach (string reply in replies)
        using (var socket = await listener.AcceptTcpClientAsync())
        using (var stream = socket.GetStream())
        {
            socket.ReceiveTimeout = 8000; socket.SendTimeout = 8000;
            var header = new List<byte>();
            while (true)
            {
                int value = stream.ReadByte(); if (value < 0 || header.Count > 65536) throw new IOException("invalid fixture HTTP headers");
                header.Add((byte)value); int count = header.Count;
                if (count >= 4 && header[count - 4] == 13 && header[count - 3] == 10 && header[count - 2] == 13 && header[count - 1] == 10) break;
            }
            string headers = Encoding.ASCII.GetString(header.ToArray());
            Check(headers.StartsWith("POST ") && headers.Split('\r')[0].Contains("chat/completions"), "actual chat-completions request reaches loopback only");
            int length = int.Parse(headers.Split(new[] { "\r\n" }, StringSplitOptions.None).Single(line => line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)).Split(':')[1]);
            byte[] body = new byte[length]; int read = 0;
            while (read < length) { int count = await stream.ReadAsync(body, read, length - read); if (count == 0) throw new IOException("short fixture HTTP body"); read += count; }
            requests.Add(JObject.Parse(Encoding.UTF8.GetString(body)));
            byte[] response = Encoding.UTF8.GetBytes(reply);
            byte[] prefix = Encoding.ASCII.GetBytes("HTTP/1.1 200 Fixture\r\nContent-Type: application/json\r\nContent-Length: " + response.Length + "\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(prefix, 0, prefix.Length); await stream.WriteAsync(response, 0, response.Length);
        }
        return requests;
    }
    private static async Task Case(string name, bool useTools, bool toolNone, List<string> allowed, bool pseudo, string toolName, string arguments, string expectedOutput, bool chat = false)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        bool hasToolTurn = expectedOutput != null;
        string initial = Reply(toolName, pseudo, arguments);
        Task<List<JObject>> server = Task.Run(() => Serve(listener, hasToolTurn ? new[] { initial, Reply(null, false, null, true) } : new[] { initial }));
        try
        {
            var settings = (ServerSettings)Activator.CreateInstance(typeof(ServerSettings), All, null, new object[] { false }, null);
            settings.BaseUrl = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/v1/chat/completions";
            settings.ApiKey = ""; settings.ModelName = "fixture-model"; settings.ServiceProvider = "openai";
            settings.UseSystemTools = useTools; settings.LogPayloads = false; settings.PromptHubUrl = "";
            var prompt = new PromptItem { ToolNone = toolNone, Tools = allowed, SystemPrompt = "fixture system", EnableThinking = false };
            Task operation;
            OpenAiApiResponse result = null;
            if (!chat)
            {
                var service = new PromptExecutionService(new OpenAiApiService(settings), SettingsService.Instance);
                operation = Task.Run(async () => result = await service.ExecuteApiWithToolLoopAsync("fixture user", prompt, settings, CancellationToken.None));
            }
            else
            {
                var seed = new HistoryItem { ExecutedPrompt_ToolPolicyCaptured = true, ExecutedPrompt_AllowedTools = allowed ?? new List<string>(), SelectedText = "fixture user", SystemPrompt = "fixture system" };
                object session = Activator.CreateInstance(typeof(ServerSettings).Assembly.GetType("LMReplacer.ResultChatSession"), All, null, new object[] { seed, settings, SettingsService.Instance }, null);
                operation = (Task)session.GetType().GetMethod("ContinueAssistantAsync", All).Invoke(session, new object[] { false, CancellationToken.None });
            }
            Task both = Task.WhenAll(operation, server);
            Task timeout = Task.Delay(TimeSpan.FromSeconds(12));
            Task first = await Task.WhenAny(operation, server, timeout);
            if (first != timeout) await first;
            if (await Task.WhenAny(both, timeout) != both) throw new TimeoutException("bounded loopback evidence timed out: " + name + "; operation=" + operation.Status + "; server=" + server.Status + "; result=" + result?.Choices?.FirstOrDefault()?.Message?.Content);
            await both;
            var requests = await server;
            var advertised = ((JArray)requests[0]["tools"] ?? new JArray()).Select(tool => (string)tool["function"]["name"]).ToArray();
            if (!useTools || toolNone) Check(advertised.Length == 0, name + " request advertises no tools");
            else if (allowed != null) Check(advertised.SequenceEqual(allowed), name + " request advertises selected tools only");
            if (hasToolTurn)
            {
                var toolResult = requests[1]["messages"].Single(message => (string)message["role"] == "tool");
                string output = (string)toolResult["content"];
                Check(expectedOutput == Marker ? output == Marker : output.StartsWith(expectedOutput), name + " actual execution output: " + output);
                if (!chat) Check(result.ToolExecutionHistory.Count == 1 && result.ToolExecutionHistory[0].Result == output && result.Choices[0].Message.Content == "fixture final", name + " real tool-loop history and final response");
            }
            else Check(result != null && result.ToolExecutionHistory.Count == 0 && requests.Count == 1, name + " no tool loop entered");
            Console.WriteLine("CHARACTERIZED " + name + ": advertised=" + advertised.Length + "; tool turn=" + hasToolTurn + "; constant script executed=" + (expectedOutput == Marker));
        }
        finally { listener.Stop(); }
    }
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify();
            string root = Path.GetFullPath(args[0]).TrimEnd('\\') + "\\";
            string sandbox = Path.GetFullPath(args[1]).TrimEnd('\\') + "\\";
            Check(root.StartsWith(sandbox, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("tool-policy-"), "isolated evidence directory");
            Check(string.Equals(root, AppDomain.CurrentDomain.BaseDirectory, StringComparison.OrdinalIgnoreCase) && Path.GetFullPath(SettingsService.ToolsFilePath).StartsWith(root, StringComparison.OrdinalIgnoreCase), "persisted catalog is fixture-owned");
            string defaultsPath = Path.Combine(root, "default_settings.local.json");
            var defaults = JObject.Parse(File.ReadAllText(defaultsPath));
            defaults["bootstrap_webhub_url"] = ""; defaults["server_settings"]["prompt_hub_url"] = "";
            File.WriteAllText(defaultsPath, defaults.ToString());
            SettingsService.Instance.SaveTools(new List<ToolItem> { Tool("fixture_constant"), Tool("allowed_other", "y"), Tool("inactive_fixture", "x", false) });
            Task.Run(async () => {
                await Case("global-off pseudo", false, false, null, true, "fixture_constant", "{\"x\":1}", Marker);
                await Case("global-off native", false, false, null, false, "fixture_constant", "{\"x\":1}", Marker);
                await Case("prompt-none pseudo", true, true, null, true, "fixture_constant", "{\"x\":1}", Marker);
                await Case("prompt-none native", true, true, null, false, "fixture_constant", "{\"x\":1}", Marker);
                await Case("unselected native", true, false, new List<string> { "allowed_other" }, false, "fixture_constant", "{\"x\":1}", Marker);
                await Case("unselected pseudo", true, false, new List<string> { "allowed_other" }, true, "fixture_constant", "{\"x\":1}", null);
                await Case("unknown native", true, false, null, false, "unknown_fixture", "{\"x\":1}", "[Error] Unknown or inactive tool:");
                await Case("inactive native", true, false, null, false, "inactive_fixture", "{\"x\":1}", "[Error] Unknown or inactive tool:");
                await Case("invalid arguments native", true, false, null, false, "fixture_constant", "{\"x\":\"invalid\"}", "[Error] Invalid tool arguments:");
                await Case("selected native", true, false, new List<string> { "fixture_constant" }, false, "fixture_constant", "{\"x\":1}", Marker);
                await Case("chat global-off native", false, false, new List<string> { "fixture_constant" }, false, "fixture_constant", "{\"x\":1}", "[Error] Unknown, inactive, or not permitted tool:", true);
                await Case("chat unselected native", true, false, new List<string> { "allowed_other" }, false, "fixture_constant", "{\"x\":1}", "[Error] Unknown, inactive, or not permitted tool:", true);
            }).GetAwaiter().GetResult();
            Console.WriteLine("Current execution policy characterized: " + checks + " real HTTP/catalog/Jint checks; existing authorization gaps are findings, not approved behavior. Constant-only scripts; no external effects.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
