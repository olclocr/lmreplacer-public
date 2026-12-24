using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LMReplacer;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static class DefaultUpdateFallbackContractHarness
{
    private static readonly Assembly App = typeof(ServerSettings).Assembly;
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private static int checks;
    private static int buildSequence;
    private static string Root => SettingsService.AppFolderPath;
    private static string LocalPath => Path.Combine(Root, "default_settings.local.json");
    private static string CachePath => Path.Combine(Root, "default_settings.cache.json");
    private static readonly string LocalJson = JObject.Parse(@"{'schema_version':1,'server_settings':{'base_url':'http://127.0.0.1:1/chat','model_name':'local model','ocr_api_url':'http://127.0.0.1:1/ocr','ocr_model_name':'local OCR','prompt_hub_url':''}}").ToString(Formatting.None);

    private static void Check(bool valid, string label)
    {
        if (!valid) throw new Exception(label);
        checks++;
    }

    private static object New(string name, params object[] args)
    {
        try { return Activator.CreateInstance(App.GetType("LMReplacer." + name), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, args, null); }
        catch (TargetInvocationException ex) { throw ex.InnerException; }
    }

    private static object Property(object target, string name) => target.GetType().GetProperty(name, All).GetValue(target);
    private static string Text(object target, string name) => (string)Property(target, name);
    private static bool Flag(object target, string name) => (bool)Property(target, name);
    private static void Set(object target, string name, object value) => target.GetType().GetProperty(name, All).SetValue(target, value);

    private static async Task<object> InvokeAsync(object target, string method, params object[] args)
    {
        Task task;
        try { task = (Task)target.GetType().GetMethod(method, All, null, args.Select(arg => arg.GetType()).ToArray(), null).Invoke(target, args); }
        catch (TargetInvocationException ex) { throw ex.InnerException; }
        await task.ConfigureAwait(false);
        return task.GetType().GetProperty("Result").GetValue(task);
    }

    private static object Provider() => New("DefaultSettingsProvider", New("DefaultSettingsHubClient"));

    private static object Options(bool allowHub, bool useCache, string hub = null, int timeoutMs = 2000)
    {
        var options = New("DefaultSettingsLoadOptions");
        Set(options, "AllowWebHub", allowHub);
        Set(options, "UseCache", useCache);
        Set(options, "PreferredHubUrl", hub);
        Set(options, "Timeout", TimeSpan.FromMilliseconds(timeoutMs));
        return options;
    }

    private static object UpdateService(Action<ProcessStartInfo> launcher) => New("ApplicationUpdateService", launcher);
    private static Task<object> UpdateCheck(object service, string url, CancellationToken token = default(CancellationToken), int timeoutMs = 2000)
        => InvokeAsync(service, "CheckForUpdateAsync", url, TimeSpan.FromMilliseconds(timeoutMs), token);

    private static async Task Canceled(Task<object> task, string label)
    {
        try { await task; throw new Exception(label + " ignored cancellation"); }
        catch (OperationCanceledException) { checks++; }
    }

    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify();
            string root = Path.GetFullPath(args[0]).TrimEnd('\\') + "\\";
            string sandbox = Path.GetFullPath(args[1]).TrimEnd('\\') + "\\";
            Check(root.StartsWith(sandbox, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("default-update-"), "test-owned directory required");
            Check(string.Equals(root, AppDomain.CurrentDomain.BaseDirectory, StringComparison.OrdinalIgnoreCase), "production assembly base is isolated");
            foreach (string path in new[] { Root, SettingsService.ServerConfigFilePath, LocalPath, CachePath })
                Check(Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase), "refuse IO outside test directory");
            File.WriteAllText(LocalPath, LocalJson);
            SettingsService.Instance.SaveServerSettings(new ServerSettings { LogPayloads = true, PromptHubUrl = "" });
            string originalExeHash = Hash(File.ReadAllBytes(Path.Combine(Root, "LMReplacer.exe")));
            string originalConfigHash = Hash(File.ReadAllBytes(Path.Combine(Root, "LMReplacer.exe.config")));
            RunAsync().GetAwaiter().GetResult();
            Check(Hash(File.ReadAllBytes(Path.Combine(Root, "LMReplacer.exe"))) == originalExeHash, "no update applied to the isolated production executable");
            Check(Hash(File.ReadAllBytes(Path.Combine(Root, "LMReplacer.exe.config"))) == originalConfigHash, "no update applied to the isolated application config");
            Console.WriteLine("Default/update fallback contracts passed: " + checks + " production-assembly checks; no updater process launched.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static async Task RunAsync()
    {
        await DefaultsFailuresAndRecovery();
        await UpdateChecksAndCancellation();
        await UpdatePreparationIntegrity();
    }

    private static async Task DefaultsFailuresAndRecovery()
    {
        File.Delete(LocalPath);
        try { await InvokeAsync(Provider(), "LoadAsync", Options(false, false)); throw new Exception("mandatory missing local defaults accepted"); }
        catch (InvalidOperationException ex) { Check(ex.Message.Contains("Local default settings bundle is missing"), "missing mandatory local defaults are visible"); }
        File.WriteAllText(LocalPath, "{ invalid JSON");
        try { await InvokeAsync(Provider(), "LoadAsync", Options(false, false)); throw new Exception("mandatory malformed local defaults accepted"); }
        catch (InvalidOperationException ex) { Check(ex.Message.Contains("Local default settings bundle"), "mandatory local default failure is visible"); }
        File.WriteAllText(LocalPath, LocalJson);
        File.WriteAllText(CachePath, "{\"schema_version\":999}");
        var result = await InvokeAsync(Provider(), "LoadAsync", Options(false, true));
        Check(Text(result, "Source") == "local" && Text(result, "ErrorMessage").Contains("Cached default settings bundle"), "invalid cache falls back to local with diagnostics");

        foreach (string body in new[] { "{ invalid JSON", "null", "{\"schema_version\":999}" })
        using (var server = LocalServer.Json(200, body))
        {
            result = await InvokeAsync(Provider(), "LoadAsync", Options(true, false, server.BaseUrl));
            Check(Text(result, "Source") == "local" && !string.IsNullOrWhiteSpace(Text(result, "ErrorMessage")), "unusable Hub defaults retain local data and visible error");
            Check((await server.Request()).StartsWith("GET /api/defaults "), "canonical defaults route");
        }
        using (var server = LocalServer.Json(503, "{\"detail\":\"maintenance\"}"))
        {
            result = await InvokeAsync(Provider(), "LoadAsync", Options(true, false, server.BaseUrl));
            Check(Text(result, "Source") == "local" && Text(result, "ErrorMessage").Contains("503") && Text(result, "ErrorMessage").Contains("maintenance"), "Hub HTTP failure diagnostics survive local fallback");
        }
        using (var server = LocalServer.Hold())
        {
            var load = InvokeAsync(Provider(), "LoadAsync", Options(true, false, server.BaseUrl, 250));
            await server.Request();
            result = await load;
            Check(Text(result, "Source") == "local" && !string.IsNullOrWhiteSpace(Text(result, "ErrorMessage")), "Hub timeout falls back visibly");
        }
        result = await InvokeAsync(Provider(), "LoadAsync", Options(true, false, ClosedEndpoint()));
        Check(Text(result, "Source") == "local" && !string.IsNullOrWhiteSpace(Text(result, "ErrorMessage")), "Hub connection failure falls back visibly");
        string remote = LocalJson.Replace("local model", "remote model");
        using (var server = LocalServer.Json(200, remote))
        {
            result = await InvokeAsync(Provider(), "LoadAsync", Options(true, false, server.BaseUrl));
            Check(Text(result, "Source") == "webhub" && Text(result, "EffectiveHubUrl") == server.BaseUrl, "Hub recovery selects remote defaults");
            Check(File.Exists(CachePath) && JObject.Parse(File.ReadAllText(CachePath))["server_settings"]["model_name"].Value<string>() == "remote model", "successful Hub defaults are cached");
        }
        File.WriteAllText(LocalPath, "{ invalid JSON");
        result = await InvokeAsync(Provider(), "LoadAsync", Options(false, true));
        Check(Text(result, "Source") == "cache" && Text(result, "ErrorMessage").Contains("Local default settings bundle"), "valid cache preserves defaults while local bundle is malformed");
        File.WriteAllText(CachePath, "{ invalid JSON");
        try { await InvokeAsync(Provider(), "LoadAsync", Options(false, true)); throw new Exception("unavailable local/cache defaults accepted"); }
        catch (InvalidOperationException ex) { Check(ex.Message.Contains("Cached default settings bundle") && ex.Message.Contains("Local default settings bundle"), "combined default failures remain visible"); }
        File.WriteAllText(LocalPath, LocalJson);
        File.Delete(CachePath);
        result = await InvokeAsync(Provider(), "LoadAsync", Options(false, false));
        Check(Text(result, "Source") == "local", "defaults recover after local repair");
    }

    private static async Task UpdateChecksAndCancellation()
    {
        int launches = 0;
        var service = UpdateService(info => { launches++; });
        var disabled = await UpdateCheck(service, "");
        Check(Property(disabled, "FailureKind").ToString() == "Disabled" && !Flag(disabled, "IsUpdateAvailable"), "disabled update check is typed");
        var metadata = App.GetType("LMReplacer.EmbeddedBuildInfo").GetField("BuildTimestampUtc", All).GetValue(null).ToString();
        DateTimeOffset current = DateTimeOffset.Parse(metadata);
        Check(DateTimeOffset.Parse(Text(disabled, "CurrentBuildDate")) == current, "real embedded build timestamp used");
        var parse = App.GetType("LMReplacer.ApplicationVersionInfo").GetMethod("TryParseBuildTimestamp", All);
        foreach (string invalid in new[] { null, "", " ", "not a timestamp" })
            Check(!(bool)parse.Invoke(null, new object[] { invalid, DateTimeOffset.MinValue }), "invalid build timestamp rejected");
        foreach (string body in new[] { "{ invalid JSON", "null", "{}", "{\"build_date\":\"invalid\"}" })
        using (var server = LocalServer.Json(200, body))
        {
            var result = await UpdateCheck(service, server.BaseUrl);
            Check(Property(result, "FailureKind").ToString() == "InvalidPayload" && !Flag(result, "IsUpdateAvailable") && !string.IsNullOrWhiteSpace(Text(result, "Message")), "unusable update manifest is typed and visible");
        }
        using (var server = LocalServer.Json(503, "{\"detail\":\"offline\"}"))
        {
            var result = await UpdateCheck(service, server.BaseUrl);
            Check(Property(result, "FailureKind").ToString() == "HttpStatus" && (int)Property(result, "HttpStatusCode") == 503 && Text(result, "Message").Contains("offline"), "HTTP status and response detail retained");
        }
        using (var server = LocalServer.Hold())
        {
            var request = UpdateCheck(service, server.BaseUrl, timeoutMs: 250);
            await server.Request();
            Check(Property(await request, "FailureKind").ToString() == "Transport", "update timeout is a transport failure");
        }
        Check(Property(await UpdateCheck(service, ClosedEndpoint()), "FailureKind").ToString() == "Transport", "connection failure is a typed transport failure");
        using (var canceled = new CancellationTokenSource())
        {
            canceled.Cancel();
            await Canceled(UpdateCheck(service, "http://127.0.0.1:1", canceled.Token), "pre-canceled check");
        }
        using (var canceled = new CancellationTokenSource())
        using (var server = LocalServer.Hold())
        {
            var request = UpdateCheck(service, server.BaseUrl, canceled.Token);
            await server.Request();
            canceled.Cancel();
            await Canceled(request, "in-flight check");
        }
        foreach (int offset in new[] { -1, 0, 1 })
        using (var server = LocalServer.Json(200, new JObject { ["build_date"] = current.AddDays(offset).ToString("o"), ["required_files"] = new JArray(), ["files"] = new JArray() }.ToString()))
        {
            var result = await UpdateCheck(service, server.BaseUrl + "/");
            Check(Property(result, "FailureKind").ToString() == "None" && Flag(result, "IsUpdateAvailable") == (offset > 0), "update comparison and recovery use actual build date");
            Check((await server.Request()).StartsWith("GET /api/app-update "), "canonical update route with normalized Hub URL");
        }
        Check(launches == 0, "checking for updates never launches an updater");
    }

    private static string Hash(byte[] bytes)
    {
        using (var sha = SHA256.Create()) return string.Concat(sha.ComputeHash(bytes).Select(value => value.ToString("x2")));
    }

    private static string ClosedEndpoint()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        string url = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return url;
    }

    private static object Info(string firstUrl, string secondUrl, string firstHash, string secondHash)
    {
        var json = new JObject {
            ["latest_version"] = "9.0.0.0",
            ["build_date"] = new DateTimeOffset(2099, 1, 1, 0, 0, 0, TimeSpan.Zero).AddMinutes(++buildSequence).ToString("o"),
            ["required_files"] = new JArray("LMReplacer.exe", "LMReplacer.exe.config"),
            ["files"] = new JArray(
                new JObject { ["name"] = "lmreplacer.EXE", ["url"] = firstUrl, ["sha256"] = firstHash },
                new JObject { ["name"] = "LMReplacer.exe.config", ["url"] = secondUrl, ["sha256"] = secondHash })
        };
        return JsonConvert.DeserializeObject(json.ToString(), App.GetType("LMReplacer.ApplicationUpdateInfo"));
    }

    private static Task<object> Prepare(object service, object info)
    {
        // Method selection uses the declared type because null info is a valid failure case.
        var method = service.GetType().GetMethod("PrepareAndLaunchUpdaterAsync", All);
        return AwaitResult((Task)method.Invoke(service, new[] { info }));
    }

    private static async Task<object> AwaitResult(Task task)
    {
        await task.ConfigureAwait(false);
        return task.GetType().GetProperty("Result").GetValue(task);
    }

    private static async Task UpdatePreparationIntegrity()
    {
        var starts = new List<ProcessStartInfo>();
        var service = UpdateService(starts.Add);
        Check(!Flag(await Prepare(service, null), "Success"), "missing update info rejected");
        var empty = JsonConvert.DeserializeObject("{}", App.GetType("LMReplacer.ApplicationUpdateInfo"));
        Check(!Flag(await Prepare(service, empty), "Success"), "missing update files rejected");
        byte[] executable = Encoding.UTF8.GetBytes("TEST ONLY: never execute this payload");
        byte[] config = Encoding.UTF8.GetBytes("TEST ONLY CONFIG");
        foreach (string invalid in new[] { null, " ", "short", new string('g', 64), new string('0', 64) })
        using (var first = LocalServer.Bytes(200, executable))
        using (var second = LocalServer.Bytes(200, config))
        {
            var result = await Prepare(service, Info(first.BaseUrl + "/LMReplacer.exe", second.BaseUrl + "/LMReplacer.exe.config", invalid, Hash(config)));
            Check(!Flag(result, "Success") && Text(result, "Message").Contains("검증"), "missing/malformed/mismatched SHA-256 rejects update");
            Check((await first.Request()).StartsWith("GET /LMReplacer.exe ") && !second.HasRequest, "invalid executable stops before config download");
            Check(starts.Count == 0 && !Directory.GetFiles(Root, "apply_update.ps1", SearchOption.AllDirectories).Any(), "invalid hashes never reach script/process preparation");
        }
        using (var first = LocalServer.Bytes(200, executable))
        using (var second = LocalServer.Bytes(200, config))
        {
            var result = await Prepare(service, Info(first.BaseUrl + "/LMReplacer.exe", second.BaseUrl + "/LMReplacer.exe.config", " " + Hash(executable).ToUpperInvariant() + " ", new string('0', 64)));
            Check(!Flag(result, "Success") && Text(result, "Message").Contains("LMReplacer.exe.config"), "valid trimmed uppercase hash is accepted before invalid config hash fails");
            Check(second.HasRequest && starts.Count == 0, "config integrity failure cannot launch updater");
        }
        using (var first = LocalServer.Bytes(503, Encoding.UTF8.GetBytes("download unavailable")))
        {
            var result = await Prepare(service, Info(first.BaseUrl + "/LMReplacer.exe", "http://127.0.0.1:1/config", Hash(executable), Hash(config)));
            Check(!Flag(result, "Success") && Text(result, "Message").Contains("다운로드") && starts.Count == 0, "download HTTP failure is visible without a process launch");
        }
        using (var first = LocalServer.Bytes(200, executable))
        {
            var info = Info(first.BaseUrl + "/LMReplacer.exe", ClosedEndpoint() + "/config", Hash(executable), Hash(config));
            Set(info, "RequiredFiles", new List<string> { "LMReplacer.exe" });
            ((System.Collections.IList)Property(info, "Files")).RemoveAt(1);
            var result = await Prepare(service, info);
            Check(!Flag(result, "Success") && Text(result, "Message").Contains("LMReplacer.exe.config") && starts.Count == 0, "manifest cannot omit the canonical config requirement");
        }
        using (var first = LocalServer.Bytes(200, executable))
        using (var second = LocalServer.Bytes(200, config))
        {
            var info = Info(first.BaseUrl + "/LMReplacer.exe", second.BaseUrl + "/LMReplacer.exe.config", Hash(executable), Hash(config));
            var result = await Prepare(service, info);
            Check(Flag(result, "Success") && starts.Count == 1, "valid files recover and reach exactly one mocked process launch");
            var start = starts.Single();
            Check(start.FileName == "powershell.exe" && !start.UseShellExecute && start.CreateNoWindow && start.WindowStyle == ProcessWindowStyle.Hidden, "updater process launch options retain hidden behavior");
            Check(start.Arguments.Contains(Root.TrimEnd('\\')) && start.Arguments.Contains("-ProcessId " + Process.GetCurrentProcess().Id), "updater targets only the isolated test application");
            string script = Directory.GetFiles(Root, "apply_update.ps1", SearchOption.AllDirectories).Single();
            Check(new FileInfo(script).Length > 0, "embedded updater script is staged");
            Check(File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(script), "LMReplacer.exe")).SequenceEqual(executable) && File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(script), "LMReplacer.exe.config")).SequenceEqual(config), "both real staged file contents are verified");
        }
        bool launchDenied = true;
        var recoveringLauncher = UpdateService(start => {
            if (launchDenied) throw new Win32Exception("test launch denied");
            starts.Add(start);
        });
        foreach (bool shouldFail in new[] { true, false })
        using (var first = LocalServer.Bytes(200, executable))
        using (var second = LocalServer.Bytes(200, config))
        {
            launchDenied = shouldFail;
            var result = await Prepare(recoveringLauncher, Info(first.BaseUrl + "/LMReplacer.exe", second.BaseUrl + "/LMReplacer.exe.config", Hash(executable), Hash(config)));
            Check(Flag(result, "Success") == !shouldFail && (!shouldFail || Text(result, "Message").Contains("프로세스")), "OS launch failure is visible and the same service recovers");
        }
    }

    private sealed class LocalServer : IDisposable
    {
        private readonly TcpListener listener;
        private readonly CancellationTokenSource stopping = new CancellationTokenSource();
        private readonly TaskCompletionSource<string> request = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly Task server;
        private TcpClient client;
        public string BaseUrl { get; }
        public bool HasRequest => request.Task.Status == TaskStatus.RanToCompletion;

        private LocalServer(int status, byte[] body)
        {
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            BaseUrl = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port;
            server = Task.Run(async () => {
                try
                {
                    using (client = await listener.AcceptTcpClientAsync())
                    using (var stream = client.GetStream())
                    {
                        stream.ReadTimeout = 5000;
                        var header = new List<byte>();
                        while (true)
                        {
                            int value = stream.ReadByte();
                            if (value < 0 || header.Count > 65536) throw new IOException("Invalid test HTTP headers");
                            header.Add((byte)value);
                            int length = header.Count;
                            if (length >= 4 && header[length - 4] == 13 && header[length - 3] == 10 && header[length - 2] == 13 && header[length - 1] == 10) break;
                        }
                        request.TrySetResult(Encoding.ASCII.GetString(header.ToArray()).Split(new[] { "\r\n" }, StringSplitOptions.None)[0]);
                        if (body == null) { await Task.Delay(Timeout.Infinite, stopping.Token); return; }
                        byte[] prefix = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + " Test\r\nContent-Type: application/json\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n");
                        await stream.WriteAsync(prefix, 0, prefix.Length);
                        await stream.WriteAsync(body, 0, body.Length);
                    }
                }
                catch (Exception ex) when (stopping.IsCancellationRequested && (ex is OperationCanceledException || ex is SocketException || ex is ObjectDisposedException || ex is IOException)) { }
                catch (Exception ex) { request.TrySetException(ex); throw; }
            });
        }

        public static LocalServer Json(int status, string body) => new LocalServer(status, Encoding.UTF8.GetBytes(body));
        public static LocalServer Bytes(int status, byte[] body) => new LocalServer(status, body);
        public static LocalServer Hold() => new LocalServer(200, null);

        public async Task<string> Request()
        {
            if (await Task.WhenAny(request.Task, Task.Delay(5000)) != request.Task) throw new TimeoutException("Expected loopback HTTP request did not arrive");
            return await request.Task;
        }

        public void Dispose()
        {
            stopping.Cancel();
            listener.Stop();
            client?.Close();
            if (!server.Wait(5000)) throw new TimeoutException("Loopback HTTP fixture did not stop");
            stopping.Dispose();
        }
    }
}
