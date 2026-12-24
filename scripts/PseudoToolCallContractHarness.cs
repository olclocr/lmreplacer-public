using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using LMReplacer;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Message = LMReplacer.Message;

internal static class PseudoToolCallContractHarness
{
    private static int checks;
    private static string catalogPath;
    private static int loads;
    private static bool failLoad;
    private static readonly JArray captures = new JArray();
    private static readonly HashSet<string> ids = new HashSet<string>();
    private static readonly Assembly App = typeof(ServerSettings).Assembly;
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static void Check(bool valid, string message)
    {
        if (!valid) throw new Exception(message);
        checks++;
    }
    private static ToolItem Tool(string name, bool active = true, bool required = true)
        => new ToolItem { Name = name, IsActive = active, Description = "fixture", ScriptBody = "'fixture script must never execute'", ParametersJson = required ? "{\"type\":\"object\",\"properties\":{\"x\":{\"type\":\"number\"}},\"required\":[\"x\"],\"additionalProperties\":false}" : "{\"type\":\"object\",\"properties\":{}}" };
    private static List<ToolItem> Catalog()
    {
        loads++;
        if (failLoad) throw new IOException("fixture catalog unavailable");
        return JsonConvert.DeserializeObject<List<ToolItem>>(File.ReadAllText(catalogPath));
    }
    private static void SaveCatalog(params ToolItem[] tools) => File.WriteAllText(catalogPath, JsonConvert.SerializeObject(tools));
    private static object Owner(string kind, IEnumerable<string> allowed, bool captured, bool useTools)
    {
        var settings = (ServerSettings)Activator.CreateInstance(typeof(ServerSettings), All, null, new object[] { false }, null);
        settings.UseSystemTools = useTools; settings.PromptHubUrl = ""; settings.LogPayloads = false;
        var loader = new Func<List<ToolItem>>(Catalog);
        if (kind == "api") return Activator.CreateInstance(typeof(OpenAiApiService), All, null, new object[] { settings, loader }, null);
        var seed = new HistoryItem { ExecutedPrompt_ToolPolicyCaptured = captured, ExecutedPrompt_AllowedTools = allowed == null ? null : allowed.ToList() };
        return Activator.CreateInstance(App.GetType("LMReplacer.ResultChatSession"), All, null, new object[] { seed, settings, loader }, null);
    }
    private static OpenAiApiResponse Response(string content)
        => new OpenAiApiResponse { RawJson = "fixture raw response", Usage = new Usage { PromptTokens = 3, CompletionTokens = 4, TotalTokens = 7 }, Choices = new List<Choice> { new Choice { FinishReason = "stop", Message = new Message { Role = "assistant", Content = content, Reasoning = "fixture reasoning", ReasoningContent = "fixture thinking", ToolCallId = "fixture original tool id" } }, new Choice { Message = new Message { Role = "assistant", Content = "untouched second choice" } } } };
    private static void Convert(object owner, string kind, OpenAiApiResponse response, IEnumerable<string> allowed)
    {
        try { owner.GetType().GetMethod("DetectAndFixPseudoToolCall", All).Invoke(owner, kind == "api" ? new object[] { response, allowed } : new object[] { response }); }
        catch (TargetInvocationException ex) { throw ex.InnerException; }
    }
    private static void Case(string kind, string label, string content, string[] allowed, string expectedName, string expectedArguments, int expectedLoads, bool captured = true, bool useTools = true, bool native = false, bool emptyNative = false)
    {
        object owner = Owner(kind, allowed, captured, useTools);
        var response = Response(content);
        if (native) response.Choices[0].Message.ToolCalls = new List<ToolCall> { new ToolCall { Id = "native_fixture", Type = "function", Function = new FunctionCall { Name = "native", Arguments = "{\"kept\":true}" } } };
        if (emptyNative) response.Choices[0].Message.ToolCalls = new List<ToolCall>();
        JObject expected = JObject.FromObject(response);
        loads = 0;
        Convert(owner, kind, response, allowed);
        Check(loads == expectedLoads, kind + " " + label + " catalog load order/count");
        JObject actual = JObject.FromObject(response);
        if (expectedName != null)
        {
            var call = response.Choices[0].Message.ToolCalls.Single();
            Check(Regex.IsMatch(call.Id, "^pseudo_[0-9a-f]{8}$") && ids.Add(call.Id), "fresh eight-hex pseudo ID");
            Check(call.Type == "function" && call.Function.Name == expectedName && call.Function.Arguments == expectedArguments, kind + " " + label + " exact tool/argument selection");
            actual["choices"][0]["message"]["tool_calls"][0]["id"] = "[generated pseudo id]";
            expected["choices"][0]["message"]["content"] = "";
            expected["choices"][0]["message"]["tool_calls"] = JArray.FromObject(new[] { new ToolCall { Id = "[generated pseudo id]", Type = "function", Function = new FunctionCall { Name = expectedName, Arguments = expectedArguments } } });
        }
        Check(JToken.DeepEquals(actual, expected), kind + " " + label + " exact mutation and all other response fields preserved");
        captures.Add(new JObject { ["owner"] = kind, ["case"] = label, ["culture"] = Thread.CurrentThread.CurrentCulture.Name, ["loads"] = loads, ["response"] = actual });
    }
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify();
            string root = Path.GetFullPath(args[0]).TrimEnd('\\') + "\\";
            string sandbox = Path.GetFullPath(args[1]).TrimEnd('\\') + "\\";
            Check(root.StartsWith(sandbox, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("pseudo-tool-"), "fixture-only directory");
            Check(string.Equals(root, AppDomain.CurrentDomain.BaseDirectory, StringComparison.OrdinalIgnoreCase), "isolated executable base");
            catalogPath = Path.Combine(root, "fixture-tools.json");
            CultureInfo previous = Thread.CurrentThread.CurrentCulture;
            try
            {
                foreach (string culture in new[] { "en-US", "fr-FR", "tr-TR" })
                {
                    Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                    foreach (string kind in new[] { "api", "chat" }) Cases(kind);
                }
            }
            finally { Thread.CurrentThread.CurrentCulture = previous; }
            byte[] capture = Encoding.UTF8.GetBytes(captures.ToString(Formatting.None));
            using (var hash = SHA256.Create()) Console.WriteLine("Canonical transformation SHA256=" + BitConverter.ToString(hash.ComputeHash(capture)).Replace("-", "").ToLowerInvariant());
            Console.WriteLine("Pseudo tool conversion passed: " + checks + " production-assembly checks, " + captures.Count + " canonical response captures; no scripts, HTTP or real catalog accessed.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    private static void Cases(string kind)
    {
        SaveCatalog(Tool("first"), Tool("second"));
        string[] both = { "first", "second" };
        const string json = "{\"x\":1}";
        Case(kind, "first matching catalog entry", json, new[] { "second", "first" }, "first", json, 1);
        Case(kind, "case insensitive allow list", json, new[] { "SECOND" }, "second", json, 1);
        Case(kind, "trim policy difference", json, new[] { " second " }, kind == "api" ? null : "second", json, 1);
        Case(kind, "null allow list", json, null, kind == "api" ? "first" : null, json, 1);
        Case(kind, "empty allow list", json, new string[0], kind == "api" ? "first" : null, json, 1);
        Case(kind, "uncaptured policy", json, both, kind == "api" ? "first" : null, json, 1, false);
        Case(kind, "system tools gate difference", json, both, kind == "api" ? "first" : null, json, 1, true, false);
        foreach (string content in new string[] { null, "", " \r\n\t", "ordinary text", "unclosed {", "only closing }", "}" + "{" })
            Case(kind, "no brace pair: " + (content ?? "<null>"), content, both, null, null, 0);
        foreach (string content in new[] { "{}", "{\"x\":\"wrong type\"}", "{\"x\":1,\"extra\":2}", "{ invalid }", "{\"nested\":{\"x\":1}}", "{\"x\":1,\"note\":\"{junk}\"}" })
            Case(kind, "invalid arguments: " + content, content, both, null, null, 1);
        Case(kind, "exact whitespace substring", " explanation\n{ \"x\" : 2 }\ntrailing text ", both, "first", "{ \"x\" : 2 }", 1);
        Case(kind, "last block wins", "{\"x\":1}\n{\"x\":3}", both, "first", "{\"x\":3}", 1);
        Case(kind, "native tool calls preserved", json, both, null, null, 0, native: true);
        Case(kind, "empty native list allows conversion", json, both, "first", json, 1, emptyNative: true);
        SaveCatalog(Tool("first", false), Tool("second"));
        Case(kind, "inactive skipped", json, both, "second", json, 1);
        SaveCatalog(Tool("bad name"), Tool("without_required", true, false), Tool("second"));
        Case(kind, "invalid and no-required skipped", json, new[] { "bad name", "without_required", "second" }, "second", json, 1);
        SaveCatalog(Tool("first"));
        foreach (var response in new[] { null, new OpenAiApiResponse(), new OpenAiApiResponse { Choices = new List<Choice>() }, new OpenAiApiResponse { Choices = new List<Choice> { new Choice() } } })
        {
            var owner = Owner(kind, both, true, true); loads = 0;
            string before = JsonConvert.SerializeObject(response); Convert(owner, kind, response, both);
            Check(loads == 0 && JsonConvert.SerializeObject(response) == before, "missing response/message does not load catalog or mutate");
        }
        var broken = new OpenAiApiResponse { Choices = new List<Choice> { null } };
        try { Convert(Owner(kind, both, true, true), kind, broken, both); throw new Exception("null choice unexpectedly accepted"); }
        catch (NullReferenceException) { checks++; }
        object sameOwner = Owner(kind, both, true, true); var recoverable = Response(json);
        failLoad = true; loads = 0;
        try { Convert(sameOwner, kind, recoverable, both); }
        finally { failLoad = false; }
        Check(loads == 1 && recoverable.Choices[0].Message.Content == json && recoverable.Choices[0].Message.ToolCalls == null, "catalog failure preserves original response at caller catch boundary");
        Convert(sameOwner, kind, recoverable, both);
        Check(recoverable.Choices[0].Message.ToolCalls.Single().Function.Name == "first", "same owner recovers after catalog IO failure");
    }
}
