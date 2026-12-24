using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using LMReplacer;

public static class ManagementHubFailureContractHarness
{
    private static readonly Guid PromptId =
        new Guid("22222222-3333-4444-5555-666666666666");

    public static int Main(string[] args)
    {
        ContractTestRuntime.Verify();
        string fixtureRoot=System.IO.Path.GetFullPath(args[0]).TrimEnd('\\')+"\\", sandbox=System.IO.Path.GetFullPath(args[1]).TrimEnd('\\')+"\\";
        if(!fixtureRoot.StartsWith(sandbox,StringComparison.OrdinalIgnoreCase) || !System.IO.Path.GetFileName(args[0]).StartsWith("hub-failure-") || !string.Equals(fixtureRoot,AppDomain.CurrentDomain.BaseDirectory,StringComparison.OrdinalIgnoreCase)) throw new Exception("Owned GUID fixture required.");
        string localPath=System.IO.Path.Combine(fixtureRoot,"default_settings.local.json");
        var defaults=Newtonsoft.Json.Linq.JObject.Parse(System.IO.File.ReadAllText(localPath)); defaults["bootstrap_webhub_url"]=""; defaults["server_settings"]["prompt_hub_url"]=""; System.IO.File.WriteAllText(localPath,defaults.ToString());
        SettingsService.Instance.SaveServerSettings(new ServerSettings { LogPayloads=true,PromptHubUrl="",ApiKey=null,OcrApiKey=null });
        LoggingService.StartLogger();
        try { RunAsync().GetAwaiter().GetResult(); } finally { LoggingService.StopLogger(); }
        Console.WriteLine("Management Hub failure contract checks passed.");
        return 0;
    }

    private static async Task RunAsync()
    {
        await AssertDisabledAndInvalidRequests();
        await AssertHttpStatusFailure();
        await AssertLastRunSuccess();
        await AssertTransportFailure();
        await AssertCompatibilityWrappersLogFailures();
    }

    private static async Task AssertDisabledAndInvalidRequests()
    {
        var disabled = new ManagementHubClient("");
        AssertKind(
            PromptHubFailureKind.Disabled,
            (await disabled.UpdateLastRunResultAsync(
                PromptId,
                "creator",
                "prompt",
                "system")).FailureKind,
            "disabled last-run");

        var hub = new ManagementHubClient("http://127.0.0.1:1");
        AssertKind(
            PromptHubFailureKind.InvalidRequest,
            (await hub.UpdateLastRunResultAsync(
                Guid.Empty,
                "creator",
                "prompt",
                "system")).FailureKind,
            "invalid last-run");
    }

    private static async Task AssertHttpStatusFailure()
    {
        using (var server = SingleResponseServer.Json(
            409,
            "{\"detail\":\"last-run conflict\"}"))
        {
            var hub = new ManagementHubClient(server.BaseUrl);
            PromptHubResult result =
                await hub.UpdateLastRunResultAsync(
                    PromptId,
                    "creator",
                    "prompt",
                    "system");
            AssertKind(
                PromptHubFailureKind.HttpStatus,
                result.FailureKind,
                "last-run HTTP status");
            if (!result.Message.Contains("last-run conflict"))
            {
                throw new Exception("HTTP detail was not preserved.");
            }
        }
    }

    private static async Task AssertLastRunSuccess()
    {
        using (var server = SingleResponseServer.Json(200, "{\"status\":\"success\"}"))
        {
            var hub = new ManagementHubClient(server.BaseUrl);
            PromptHubResult result =
                await hub.UpdateLastRunResultAsync(
                    PromptId,
                    "creator/value",
                    "prompt",
                    "system");
            if (!result.Success)
            {
                throw new Exception("Expected last-run success.");
            }

            RecordedRequest request = await server.GetRequestAsync();
            string expected = "/api/prompts/by-id/" + PromptId.ToString("D") +
                "/lastrun?creator_id=creator%2Fvalue";
            if (!request.RequestLine.StartsWith("PUT " + expected + " "))
            {
                throw new Exception("Unexpected last-run route: " + request.RequestLine);
            }
        }
    }

    private static async Task AssertTransportFailure()
    {
        int port;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        try
        {
            listener.Start();
            port = ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }

        var hub = new ManagementHubClient("http://127.0.0.1:" + port);
        PromptHubResult result =
            await hub.UpdateLastRunResultAsync(PromptId, "creator", "prompt", "system");
        AssertKind(
            PromptHubFailureKind.Transport,
            result.FailureKind,
            "last-run transport failure");
    }

    private static async Task AssertCompatibilityWrappersLogFailures()
    {
        string previousLog=ReadActualLog();
        var hub = new ManagementHubClient("http://127.0.0.1:1");

        bool updated = await hub.UpdateLastRunAsync(Guid.Empty, "creator", "prompt", "system");
        if (updated)
        {
            throw new Exception("Compatibility wrapper should return false.");
        }

        DateTime deadline=DateTime.UtcNow.AddSeconds(4);
        while(DateTime.UtcNow<deadline)
        {
            string log=ReadActualLog();
            if(log.Length>=previousLog.Length && log.Substring(previousLog.Length).Contains("InvalidRequest")) return;
            await Task.Delay(10);
        }
        throw new Exception("Compatibility wrapper did not write actual diagnostic.");
    }

    private static string ReadActualLog()
    {
        if(!File.Exists(SettingsService.LogFilePath)) return "";
        using(var file=new FileStream(SettingsService.LogFilePath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
        using(var reader=new StreamReader(file,Encoding.UTF8)) return reader.ReadToEnd();
    }

    private static void AssertKind(
        PromptHubFailureKind expected,
        PromptHubFailureKind actual,
        string label)
    {
        if (expected != actual)
        {
            throw new Exception(label + " expected " + expected + " but got " + actual);
        }
    }
}

public sealed class SingleResponseServer : IDisposable
{
    private readonly TcpListener listener;
    private readonly Task<RecordedRequest> requestTask;
    private readonly int statusCode;
    private readonly string body;

    private SingleResponseServer(int statusCode, string body)
    {
        this.statusCode = statusCode;
        this.body = body ?? "";
        listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        BaseUrl = "http://127.0.0.1:" +
            ((IPEndPoint)listener.LocalEndpoint).Port;
        requestTask = Task.Run((Func<Task<RecordedRequest>>)HandleAsync);
    }

    public string BaseUrl { get; private set; }

    public static SingleResponseServer Json(int statusCode, string body)
    {
        return new SingleResponseServer(statusCode, body);
    }

    public async Task<RecordedRequest> GetRequestAsync()
    {
        Task completed = await Task.WhenAny(
            requestTask,
            Task.Delay(TimeSpan.FromSeconds(5)));
        if (!object.ReferenceEquals(completed, requestTask))
        {
            throw new TimeoutException("The HTTP test server did not receive a request.");
        }

        return await requestTask;
    }

    public void Dispose()
    {
        listener.Stop();
    }

    private async Task<RecordedRequest> HandleAsync()
    {
        using (TcpClient client = await listener.AcceptTcpClientAsync())
        using (NetworkStream stream = client.GetStream())
        {
            byte[] buffer = new byte[65536];
            int total = 0;
            int headerEnd = -1;
            while (headerEnd < 0)
            {
                int read = await stream.ReadAsync(buffer, total, buffer.Length - total);
                if (read <= 0)
                {
                    break;
                }

                total += read;
                headerEnd = FindHeaderEnd(buffer, total);
            }

            string header = Encoding.ASCII.GetString(buffer, 0, headerEnd + 4);
            int contentLength = ReadContentLength(header);
            while (total < headerEnd + 4 + contentLength)
            {
                int read = await stream.ReadAsync(buffer, total, buffer.Length - total);
                if (read <= 0)
                {
                    break;
                }

                total += read;
            }

            string text = Encoding.UTF8.GetString(buffer, 0, total);
            string requestLine = header.Split(new[] { "\r\n" }, StringSplitOptions.None)[0];
            string requestBody = contentLength == 0
                ? string.Empty
                : Encoding.UTF8.GetString(buffer, headerEnd + 4, contentLength);

            byte[] bodyBytes = Encoding.UTF8.GetBytes(body);
            string responseHeader =
                "HTTP/1.1 " + statusCode + " " + ReasonPhrase(statusCode) + "\r\n" +
                "Content-Type: application/json\r\n" +
                "Content-Length: " + bodyBytes.Length + "\r\n" +
                "Connection: close\r\n\r\n";
            byte[] responseHeaderBytes = Encoding.ASCII.GetBytes(responseHeader);
            await stream.WriteAsync(responseHeaderBytes, 0, responseHeaderBytes.Length);
            await stream.WriteAsync(bodyBytes, 0, bodyBytes.Length);

            return new RecordedRequest(requestLine, requestBody, text);
        }
    }

    private static int FindHeaderEnd(byte[] buffer, int length)
    {
        for (int i = 3; i < length; i++)
        {
            if (buffer[i - 3] == '\r' &&
                buffer[i - 2] == '\n' &&
                buffer[i - 1] == '\r' &&
                buffer[i] == '\n')
            {
                return i - 3;
            }
        }

        return -1;
    }

    private static int ReadContentLength(string header)
    {
        foreach (string line in header.Split(new[] { "\r\n" }, StringSplitOptions.None))
        {
            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
            {
                return int.Parse(line.Substring("Content-Length:".Length).Trim());
            }
        }

        return 0;
    }

    private static string ReasonPhrase(int statusCode)
    {
        return statusCode == 200 ? "OK" :
            statusCode == 409 ? "Conflict" :
            "Status";
    }
}

public sealed class RecordedRequest
{
    public RecordedRequest(string requestLine, string body, string raw)
    {
        RequestLine = requestLine;
        Body = body;
        Raw = raw;
    }

    public string RequestLine { get; private set; }
    public string Body { get; private set; }
    public string Raw { get; private set; }
}
