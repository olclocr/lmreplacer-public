using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using LMReplacer;
using Newtonsoft.Json.Linq;

internal static class WorkspaceFileIoContractHarness
{
    private static int checks;
    private static string root;
    private static string workspace;
    private static readonly Encoding Utf8 = new UTF8Encoding(false);
    private static void Check(bool value, string message)
    {
        if (!value) throw new Exception(message);
        checks++;
    }
    private static string FixturePath(string relative)
    {
        string path = Path.GetFullPath(Path.Combine(root, relative));
        if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new Exception("Refuse fixture IO/move outside test root");
        return path;
    }
    private static JObject Request(string operation, string path = null, string content = null)
    {
        var request = new JObject { ["operation"] = operation };
        if (path != null) request["path"] = path;
        if (content != null) request["content"] = content;
        return request;
    }
    private static JObject Run(JObject request) => JObject.Parse(WorkspaceFileIoService.Execute(request.ToString()));
    private static JObject Success(JObject request)
    {
        var response = Run(request); Check((bool)response["ok"], "workspace command succeeds: " + request["operation"] + "; " + response["error"]); return response;
    }
    private static void Error(JObject request, string message = null)
    {
        var response = Run(request);
        Check((bool)response["ok"] == false && response.Properties().Count() == 2 && !string.IsNullOrEmpty((string)response["error"]), "workspace failure shape");
        if (message != null) Check((string)response["error"] == message, "workspace failure message: " + message + "; actual=" + response["error"]);
    }
    private static void MoveDirectory(string source, string destination)
    {
        Check(Path.GetFullPath(source).StartsWith(root, StringComparison.OrdinalIgnoreCase) && Path.GetFullPath(destination).StartsWith(root, StringComparison.OrdinalIgnoreCase), "directory move stays in test-owned root");
        Directory.Move(source, destination);
    }
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify();
            root = Path.GetFullPath(args[0]).TrimEnd('\\') + "\\";
            string sandbox = Path.GetFullPath(args[1]).TrimEnd('\\') + "\\";
            Check(root.StartsWith(sandbox, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("workspace-path-"), "test-owned directory");
            Check(string.Equals(root, AppDomain.CurrentDomain.BaseDirectory, StringComparison.OrdinalIgnoreCase), "isolated executable base");
            workspace = (string)typeof(WorkspaceFileIoService).GetProperty("WorkspaceRoot", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            Check(workspace == FixturePath("ai_workspace"), "actual service root is fixture-owned");
            Check((File.GetAttributes(FixturePath("ai_workspace\\linked")) & FileAttributes.ReparsePoint) != 0 && (File.GetAttributes(FixturePath("root-junction")) & FileAttributes.ReparsePoint) != 0, "real junction fixtures required");
            Operations();
            InvalidPaths();
            LimitsAndRecovery();
            Junctions();
            Check(File.ReadAllText(FixturePath("outside-fixture\\sentinel.txt")) == "OUTSIDE SENTINEL", "all rejected commands preserve sibling sentinel");
            Console.WriteLine("Workspace file IO passed: " + checks + " production-assembly filesystem/JSON checks; all paths and junction targets are fixture-owned.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    private static void Operations()
    {
        const string text = "한글\nA";
        var created = Success(Request(" new ", " a//b.TXT ", text));
        Check((string)created["operation"] == "create" && (string)created["path"] == "a\\b.TXT" && (string)created["extension"] == ".TXT", "operation aliases and path/extension normalization");
        Check((int)created["chars"] == text.Length && (int)created["bytes"] == Utf8.GetByteCount(text) && File.ReadAllBytes(FixturePath("ai_workspace\\a\\b.TXT")).SequenceEqual(Utf8.GetBytes(text)), "UTF-8 without BOM and counts");
        Error(Request("create", "a/b.TXT", "replacement"), "File already exists: a\\b.TXT");
        var read = Success(Request("get", "a\\b.TXT"));
        Check((string)read["operation"] == "read" && (string)read["content"] == text && (long)read["bytes"] == Utf8.GetByteCount(text), "read alias/output/content");
        var append = Request("add", "a/b.TXT", "tail"); append["prepend_newline"] = true;
        var appended = Success(append);
        Check((string)appended["operation"] == "append" && (int)appended["chars"] == 4 && (int)appended["bytes"] == Utf8.GetByteCount(Environment.NewLine + "tail"), "append counts include only actual appended bytes");
        Check(File.ReadAllText(FixturePath("ai_workspace\\a\\b.TXT")) == text + Environment.NewLine + "tail", "append newline side effect");
        foreach (string operation in new[] { "overwrite", "replace", "update", "write" })
        {
            var written = Success(Request(operation, "a/b.TXT", operation));
            Check((string)written["operation"] == "write" && File.ReadAllText(FixturePath("ai_workspace\\a\\b.TXT")) == operation, "write aliases preserve response/side effect");
        }
        var fields = new JObject { ["action"] = "create", ["folder"] = "folder/sub", ["file_name"] = "name.csv", ["text"] = "a,b\n1,2" };
        var csv = Success(fields); Check((string)csv["path"] == "folder\\sub\\name.csv", "folder/file_name/text aliases");
        fields = new JObject { ["operation"] = "write", ["path"] = "preferred.txt", ["folder"] = "ignored", ["filename"] = "ignored.csv" };
        Success(fields); Check(File.Exists(FixturePath("ai_workspace\\preferred.txt")) && !Directory.Exists(FixturePath("ai_workspace\\ignored")), "explicit path wins and missing content stays empty");
        File.WriteAllText(FixturePath("ai_workspace\\hidden.bin"), "not listed");
        var listed = Success(Request("ls"));
        Check((string)listed["operation"] == "list" && (string)listed["path"] == "" && !listed["files"].Any(file => (string)file["name"] == "hidden.bin"), "root listing omits unsupported extensions");
        var folder = new JObject { ["operation"] = "list", ["folder"] = "folder/sub" };
        Check((string)Success(folder)["files"].Single()["name"] == "name.csv", "folder listing alias");
        var deleted = Success(Request("trash", "folder/sub/name.csv"));
        string moved = (string)deleted["moved_to"];
        Check((string)deleted["operation"] == "delete" && moved.StartsWith("휴지통\\folder_sub_name_") && moved.EndsWith(".csv"), "trash alias/flattened destination shape");
        string trashPath = FixturePath("ai_workspace\\" + moved);
        Check(!File.Exists(FixturePath("ai_workspace\\folder\\sub\\name.csv")) && File.ReadAllText(trashPath) == "a,b\n1,2", "delete moves data into workspace trash");
        Error(Request("delete", "folder/sub/name.csv"), "File not found: folder\\sub\\name.csv");
        Check(!Success(Request("list"))["directories"].Values<string>().Contains("휴지통"), "trash hidden from root directory listing");
        for (int round = 0; round < 3; round++) Check((string)Success(Request("read", "a/b.TXT"))["content"] == "write", "repeat reads preserve content");
    }
    private static void InvalidPaths()
    {
        string nativeInvalidPathMessage;
        try { Path.IsPathRooted("a|b.txt"); nativeInvalidPathMessage = "Path contains invalid characters."; }
        catch (ArgumentException ex) { nativeInvalidPathMessage = ex.Message; }
        foreach (string operation in new[] { "read", "create", "append", "delete", "list" })
        {
            foreach (string path in new[] { "../outside-fixture/sentinel.txt", "a/../sentinel.txt", "a/./sentinel.txt" })
                Error(Request(operation, path, "must not write"), "Path traversal segments are not allowed.");
            foreach (string path in new[] { FixturePath("outside-fixture\\sentinel.txt"), "file.txt:stream.txt" })
                Error(Request(operation, path, "must not write"), "Absolute paths and drive-qualified paths are not allowed.");
            foreach (string path in new[] { "a*/file.txt", "a?/file.txt" })
                Error(Request(operation, path, "must not write"), "Path contains invalid characters.");
            Error(Request(operation, "a|b.txt", "must not write"), nativeInvalidPathMessage);
        }
        foreach (string operation in new[] { "read", "create", "append", "delete" })
        {
            Error(Request(operation), "path or filename is required.");
            Error(Request(operation, "not-allowed.exe", "unchanged"), "Only .txt and .csv files are allowed.");
            Error(Request(operation, "linked/not-allowed.exe", "unchanged"), "Only .txt and .csv files are allowed.");
        }
        Error(Request(null), "operation is required.");
        Error(Request("unknown"), "Unsupported operation: unknown");
        var malformed = JObject.Parse(WorkspaceFileIoService.Execute("not JSON"));
        Check((bool)malformed["ok"] == false && !string.IsNullOrEmpty((string)malformed["error"]), "invalid JSON remains visible");
        Check(File.ReadAllText(FixturePath("outside-fixture\\sentinel.txt")) == "OUTSIDE SENTINEL", "invalid paths do not touch sibling file");
    }
    private static void LimitsAndRecovery()
    {
        Success(Request("write", "limit.txt", new string('a', 1_000_000)));
        Error(Request("write", "limit.txt", new string('한', 333_334)), "File exceeds size limit (1000000 bytes): limit.txt");
        Error(Request("append", "limit.txt", "b"), "File exceeds size limit (1000000 bytes): limit.txt");
        Check(new FileInfo(FixturePath("ai_workspace\\limit.txt")).Length == 1_000_000, "size failure preserves prior data");
        File.WriteAllText(FixturePath("ai_workspace\\oversized.txt"), new string('x', 1_000_001), Utf8);
        Error(Request("read", "oversized.txt"), "File exceeds read limit (1000000 bytes): oversized.txt");
        string lockedPath = FixturePath("ai_workspace\\a\\b.TXT");
        using (var locked = new FileStream(lockedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            foreach (string operation in new[] { "read", "write", "append", "delete" }) Error(Request(operation, "a/b.TXT", "must not change"));
        }
        Check(File.ReadAllText(lockedPath) == "write", "locked failures do not mutate existing file");
        Check((string)Success(Request("read", "a/b.TXT"))["content"] == "write", "recovery after file lock released");
        Success(Request("write", "limit.txt", "recovered"));
        Check((string)Success(Request("read", "limit.txt"))["content"] == "recovered", "recovery after size failure");
    }
    private static void Junctions()
    {
        foreach (string operation in new[] { "read", "create", "append", "delete", "list" })
            Error(Request(operation, "linked/sentinel.txt", "must not write"), "Symbolic links and junctions are not allowed inside ai_workspace.");
        string saved = FixturePath("saved-ai_workspace");
        string rootLink = FixturePath("root-junction");
        MoveDirectory(workspace, saved);
        try
        {
            MoveDirectory(rootLink, workspace);
            try
            {
                foreach (string operation in new[] { "read", "create", "append", "delete", "list" })
                    Error(Request(operation, "sentinel.txt", "must not write"), "ai_workspace must not be a symbolic link or junction.");
            }
            finally { MoveDirectory(workspace, rootLink); }
        }
        finally { MoveDirectory(saved, workspace); }
        Check((string)Success(Request("read", "a/b.TXT"))["content"] == "write", "normal workspace recovers after root junction fixture");
    }
}
