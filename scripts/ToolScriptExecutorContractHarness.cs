using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using LMReplacer;
using Newtonsoft.Json.Linq;

internal static class ToolScriptExecutorContractHarness
{
    private static int checks;
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Type Executor = typeof(ServerSettings).Assembly.GetType("LMReplacer.ToolScriptExecutor");
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); checks++; }
    private static object New(TimeSpan timeout, int statements, int recursion)
    {
        try { return Activator.CreateInstance(Executor, All, null, new object[] { timeout, statements, recursion }, null); }
        catch (TargetInvocationException ex) { throw ex.InnerException; }
    }
    private static object Call(object target, string method, params object[] args)
    {
        try { return target.GetType().GetMethod(method, All).Invoke(target, args); }
        catch (TargetInvocationException ex) { throw ex.InnerException; }
    }
    private static T Property<T>(object value, string name) => (T)value.GetType().GetProperty(name, All).GetValue(value);
    private static ToolItem Custom(string script = "'fixture recovered'") => new ToolItem { Name = "fixture_custom", Description = "fixture", ParametersJson = "{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}", ScriptBody = script, IsActive = true };
    private static async Task<object> Execute(object executor, ToolItem tool, string arguments = "{}", CancellationToken token = default(CancellationToken))
    {
        var task = (Task)Call(executor, "ExecuteAsync", tool, arguments, token);
        if (await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(4))) != task) throw new TimeoutException("fixture executor did not finish within external bound");
        await task;
        return task.GetType().GetProperty("Result").GetValue(task);
    }
    private static void Success(object result, string expected)
    {
        Check(Property<bool>(result, "Succeeded") && Property<object>(result, "FailureKind").ToString() == "None", "typed success result");
        Check(Property<string>(result, "Output") == expected && Property<string>(result, "ErrorMessage") == "", "exact successful output");
        Check((string)Call(result, "GetToolOutput", CancellationToken.None) == expected, "successful tool output preserved");
    }
    private static void Failure(object result, string kind, string prefix)
    {
        Check(!Property<bool>(result, "Succeeded") && Property<object>(result, "FailureKind").ToString() == kind && Property<string>(result, "Output") == "", "typed failure kind: " + kind);
        Check(!string.IsNullOrWhiteSpace(Property<string>(result, "ErrorMessage")), "failure contains diagnostic");
        Check(((string)Call(result, "GetToolOutput", CancellationToken.None)).StartsWith(prefix), "failure output remains visible: " + kind);
    }
    private static void Canceled(object result, CancellationToken token)
    {
        Check(!Property<bool>(result, "Succeeded") && Property<object>(result, "FailureKind").ToString() == "Canceled", "typed canceled result; actual=" + Property<object>(result, "FailureKind") + "; " + Property<string>(result, "ErrorMessage"));
        try { Call(result, "GetToolOutput", token); throw new Exception("cancellation returned success-looking text"); }
        catch (OperationCanceledException ex) { Check(ex.CancellationToken == token, "canceled output throws with caller token"); }
    }
    private static async Task Contracts(string root)
    {
        foreach (var values in new[] { new[] { 0, 20, 5 }, new[] { 1000, 0, 5 }, new[] { 1000, 20, 0 } })
        {
            try { New(TimeSpan.FromMilliseconds(values[0]), values[1], values[2]); throw new Exception("invalid executor limit accepted"); }
            catch (ArgumentOutOfRangeException) { checks++; }
        }
        object executor = New(TimeSpan.FromSeconds(2), 1000000, 64);
        try { await Execute(executor, null); throw new Exception("null definition accepted"); }
        catch (ArgumentNullException) { checks++; }
        foreach (string arguments in new string[] { null, "", " \r\n", "{}" }) Success(await Execute(executor, Custom(), arguments), "fixture recovered");
        foreach (string arguments in new[] { "{ invalid }", "null", "[]", "{\"unexpected\":1}" })
            Failure(await Execute(executor, Custom(), arguments), "InvalidArguments", "[Error] Invalid tool arguments:");
        foreach (string script in new string[] { null, "", "function (" })
            Failure(await Execute(executor, Custom(script)), "InvalidDefinition", "[Error] Invalid tool definition:");
        var badName = Custom(); badName.Name = "invalid name";
        Failure(await Execute(executor, badName), "InvalidDefinition", "[Error] Invalid tool definition:");
        Failure(await Execute(executor, Custom("throw new Error('fixture runtime failure');")), "ScriptError", "[Error] Script execution failed:");
        Success(await Execute(executor, Custom("null")), "null");
        Success(await Execute(executor, Custom("undefined")), "undefined");
        Success(await Execute(executor, Custom()), "fixture recovered");

        object statements = New(TimeSpan.FromSeconds(2), 20, 64);
        var statementFailure = await Execute(statements, Custom("while (true) {}"));
        Failure(statementFailure, "StatementLimitExceeded", "[Error] Script execution failed:");
        Check(Property<string>(statementFailure, "ErrorMessage") == "Execution exceeded the 20 statement limit.", "exact statement-limit diagnostic");
        Success(await Execute(statements, Custom()), "fixture recovered");
        object recursion = New(TimeSpan.FromSeconds(2), 1000000, 5);
        var recursionFailure = await Execute(recursion, Custom("function recurse(){return recurse();} recurse();"));
        Failure(recursionFailure, "RecursionLimitExceeded", "[Error] Script execution failed:");
        Check(Property<string>(recursionFailure, "ErrorMessage") == "Execution exceeded the recursion depth limit of 5.", "exact recursion-limit diagnostic");
        Success(await Execute(recursion, Custom()), "fixture recovered");
        object timeout = New(TimeSpan.FromMilliseconds(30), int.MaxValue, 64);
        var timedOut = await Execute(timeout, Custom("while (true) {}"));
        Failure(timedOut, "TimedOut", "[Error] Script execution failed:");
        Check(Property<string>(timedOut, "ErrorMessage") == "Execution exceeded the 0.03-second time limit.", "invariant timeout diagnostic");
        Success(await Execute(timeout, Custom()), "fixture recovered");
        using (var cancel = new CancellationTokenSource())
        {
            cancel.Cancel(); Canceled(await Execute(executor, Custom(), "{}", cancel.Token), cancel.Token);
        }
        using (var cancel = new CancellationTokenSource())
        {
            object cancellable = New(TimeSpan.FromSeconds(2), int.MaxValue, 64);
            cancel.CancelAfter(30); Canceled(await Execute(cancellable, Custom("while (true) {}"), "{}", cancel.Token), cancel.Token);
        }
        Success(await Execute(executor, Custom()), "fixture recovered");
        var parallel = Custom("JSON.parse(ArgsJson).value");
        parallel.ParametersJson = "{\"type\":\"object\",\"properties\":{\"value\":{\"type\":\"string\"}},\"required\":[\"value\"]}";
        Task<object>[] tasks = Enumerable.Range(0, 24).Select(index => Execute(executor, parallel, new JObject { ["value"] = "fixture parallel " + index }.ToString())).ToArray();
        object[] results = await Task.WhenAll(tasks);
        for (int index = 0; index < results.Length; index++) Success(results[index], "fixture parallel " + index);

        var calculator = new ToolItem { Name = "CALCULATE_EXPRESSION", ParametersJson = "{\"type\":\"object\",\"properties\":{\"expression\":{\"type\":\"string\"}},\"required\":[\"expression\"]}" };
        Success(await Execute(executor, calculator, "{\"expression\":\"1+2*3\"}"), "7.0");
        Failure(await Execute(executor, calculator, "{\"expression\":7}"), "InvalidArguments", "[Error] Invalid tool arguments:");
        Failure(await Execute(executor, calculator, "{\"expression\":\"fixture-invalid\"}"), "ScriptError", "[Error] Script execution failed:");
        var workspace = new ToolItem { Name = "workspace_file", ParametersJson = "{\"type\":\"object\",\"properties\":{\"operation\":{\"type\":\"string\"},\"path\":{\"type\":\"string\"},\"content\":{\"type\":\"string\"}},\"required\":[\"operation\",\"path\"]}" };
        string workspacePath = Path.GetFullPath(Path.Combine(root, "ai_workspace", "executor-fixture.txt"));
        Check(workspacePath.StartsWith(root, StringComparison.OrdinalIgnoreCase), "built-in fixture destination stays in root");
        var written = await Execute(executor, workspace, "{\"operation\":\"write\",\"path\":\"executor-fixture.txt\",\"content\":\"fixture-only content\"}");
        Check(Property<bool>(written, "Succeeded") && (bool)JObject.Parse(Property<string>(written, "Output"))["ok"] && File.ReadAllText(workspacePath) == "fixture-only content", "real built-in routing writes only test-owned file");
        string sentinel = Path.Combine(root, "sentinel.txt"); File.WriteAllText(sentinel, "fixture sentinel");
        var rejected = await Execute(executor, workspace, "{\"operation\":\"write\",\"path\":\"../sentinel.txt\",\"content\":\"must not write\"}");
        Check(Property<bool>(rejected, "Succeeded") && !(bool)JObject.Parse(Property<string>(rejected, "Output"))["ok"] && File.ReadAllText(sentinel) == "fixture sentinel", "workspace operation errors stay visible inside successful dispatch output; no traversal side effect");
        using (var cancel = new CancellationTokenSource())
        {
            cancel.Cancel(); Canceled(await Execute(executor, workspace, "{\"operation\":\"write\",\"path\":\"canceled-fixture.txt\",\"content\":\"must not write\"}", cancel.Token), cancel.Token);
            Check(!File.Exists(Path.Combine(root, "ai_workspace", "canceled-fixture.txt")), "pre-canceled built-in does not write");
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
            Check(root.StartsWith(sandbox, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("tool-script-"), "test-owned root required");
            Check(string.Equals(root, AppDomain.CurrentDomain.BaseDirectory, StringComparison.OrdinalIgnoreCase), "isolated application base");
            Task.Run(() => Contracts(root)).GetAwaiter().GetResult();
            Console.WriteLine("Tool script executor passed: " + checks + " real validator/Jint/built-in checks; bounded computation and fixture-owned IO only.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
