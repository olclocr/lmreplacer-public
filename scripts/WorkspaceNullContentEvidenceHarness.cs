using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using LMReplacer;
using Newtonsoft.Json.Linq;

internal static class WorkspaceNullContentEvidenceHarness
{
    private static int checks;
    private static string root;
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); checks++; }
    private static string PathInRoot(string relative)
    {
        string path = Path.GetFullPath(Path.Combine(root, relative));
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new Exception("fixture path escapes GUID root");
        return path;
    }
    private static JObject Request(string operation, string path, string field = "content")
        => new JObject { ["operation"] = operation, ["path"] = path, [field] = JValue.CreateNull() };
    private static void Failed(JObject response)
        => Check(!(bool)response["ok"] && !string.IsNullOrWhiteSpace((string)response["error"]), "operation returns a visible failure");
    private static async Task<object> Dispatch(ToolItem tool, JObject request)
    {
        var type = typeof(ServerSettings).Assembly.GetType("LMReplacer.ToolScriptExecutor");
        object executor = Activator.CreateInstance(type, true);
        var task = (Task)type.GetMethod("ExecuteAsync", All).Invoke(executor, new object[] { tool, request.ToString(), CancellationToken.None });
        await task;
        return task.GetType().GetProperty("Result").GetValue(task);
    }
    private static T Property<T>(object value, string name) => (T)value.GetType().GetProperty(name).GetValue(value);
    private static ToolItem BuiltIn(bool strict)
    {
        var properties = new JObject { ["operation"] = new JObject { ["type"] = "string" }, ["path"] = new JObject { ["type"] = "string" } };
        if (strict) properties["content"] = new JObject { ["type"] = "string" };
        return new ToolItem { Name = "workspace_file", ParametersJson = new JObject { ["type"] = "object", ["properties"] = properties, ["required"] = new JArray("operation", "path"), ["additionalProperties"] = !strict }.ToString() };
    }
    private static async Task Evidence()
    {
        string existing = PathInRoot("ai_workspace\\existing.txt"); Directory.CreateDirectory(Path.GetDirectoryName(existing));
        foreach (string field in new[] { "content", "text" })
        {
            File.WriteAllText(existing, "original fixture data");
            Failed(JObject.Parse(WorkspaceFileIoService.Execute(Request("write", "existing.txt", field).ToString())));
            Check(File.ReadAllBytes(existing).Length == 0, "direct null " + field + " returns error after truncating existing fixture");
        }
        string created = PathInRoot("ai_workspace\\created.txt");
        Failed(JObject.Parse(WorkspaceFileIoService.Execute(Request("create", "created.txt").ToString())));
        Check(File.Exists(created) && new FileInfo(created).Length == 0, "direct null create returns error after creating empty fixture");
        File.WriteAllText(existing, "original fixture data");
        var append = Request("append", "existing.txt");
        Failed(JObject.Parse(WorkspaceFileIoService.Execute(append.ToString())));
        Check(File.ReadAllText(existing) == "original fixture data", "null append without newline returns error without changing existing bytes");
        append["prepend_newline"] = true;
        Failed(JObject.Parse(WorkspaceFileIoService.Execute(append.ToString())));
        Check(File.ReadAllText(existing) == "original fixture data" + Environment.NewLine, "null append with newline returns error after appending newline");

        File.WriteAllText(existing, "original fixture data");
        object strict = await Dispatch(BuiltIn(true), Request("write", "existing.txt"));
        Check(!Property<bool>(strict, "Succeeded") && Property<object>(strict, "FailureKind").ToString() == "InvalidArguments" && File.ReadAllText(existing) == "original fixture data", "strict content-string schema rejects before IO");
        object permissive = await Dispatch(BuiltIn(false), Request("write", "existing.txt"));
        Check(Property<bool>(permissive, "Succeeded"), "permissive schema reaches built-in dispatch");
        Failed(JObject.Parse(Property<string>(permissive, "Output")));
        Check(File.ReadAllBytes(existing).Length == 0, "permissive built-in schema reproduces mutation-before-error");

        var recovery = Request("write", "existing.txt"); recovery["content"] = "recovered fixture data";
        Check((bool)JObject.Parse(WorkspaceFileIoService.Execute(recovery.ToString()))["ok"] && File.ReadAllText(existing) == "recovered fixture data", "normal write recovers after null-content error");
        var absent = new JObject { ["operation"] = "write", ["path"] = "existing.txt" };
        Check((bool)JObject.Parse(WorkspaceFileIoService.Execute(absent.ToString()))["ok"] && File.ReadAllBytes(existing).Length == 0, "omitted content retains existing successful empty-write behavior");
    }
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify();
            root = Path.GetFullPath(args[0]).TrimEnd('\\') + "\\";
            string sandbox = Path.GetFullPath(args[1]).TrimEnd('\\') + "\\";
            Check(root.StartsWith(sandbox, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("workspace-null-"), "GUID fixture root required");
            Check(string.Equals(root, AppDomain.CurrentDomain.BaseDirectory, StringComparison.OrdinalIgnoreCase), "isolated application base");
            Task.Run(Evidence).GetAwaiter().GetResult();
            Console.WriteLine("Workspace null-content evidence: " + checks + " real filesystem/validator/dispatch checks; conditional pre-existing data-loss behavior confirmed, product unchanged.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
