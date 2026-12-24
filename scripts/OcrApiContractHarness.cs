using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using LMReplacer;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static class OcrApiContractHarness
{
    private static int checks;
    private static readonly JArray captures = new JArray();
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); checks++; }
    private static ServerSettings Settings()
    {
        var settings = (ServerSettings)Activator.CreateInstance(typeof(ServerSettings), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new object[] { false }, null);
        settings.OcrModelName = "fixture OCR model"; settings.OcrSystemPrompt = "fixture OCR prompt";
        settings.OcrApiKey = ""; settings.OcrApiUrl = "http://127.0.0.1:1/not-contacted";
        settings.ModelName = "google/gemma-4-26b"; settings.ServiceProvider = "vllm"; settings.UseSystemTools = true; settings.Temperature = 0.8;
        settings.PromptHubUrl = ""; settings.LogPayloads = false;
        return settings;
    }
    private static string Response(JToken content) => new JObject { ["choices"] = new JArray(new JObject { ["message"] = new JObject { ["content"] = content } }) }.ToString(Formatting.None);
    private static async Task Failure(Func<Task<string>> action, string message, bool inner)
    {
        try { await action(); throw new Exception("expected OCR request failure"); }
        catch (Exception ex)
        {
            if (ex.GetType().Name != "OcrRequestException") throw;
            Check(ex.Message == message && (ex.InnerException != null) == inner, "existing OCR failure message/wrapping: " + ex.Message);
        }
    }
    private static async Task Capture(string name, Bitmap bitmap, ServerSettings settings, string[] responses, int[] statuses, Func<OcrService, Task> action)
    {
        byte[] expectedPng;
        using (var buffer = new MemoryStream()) { bitmap.Save(buffer, ImageFormat.Png); expectedPng = buffer.ToArray(); }
        var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start();
        settings.OcrApiUrl = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/ocr/fixture";
        var server = Task.Run(async () => {
            for (int round = 0; round < responses.Length; round++)
            using (var socket = await listener.AcceptTcpClientAsync())
            using (var stream = socket.GetStream())
            {
                socket.ReceiveTimeout = 8000;
                var header = new List<byte>();
                while (true)
                {
                    int value = stream.ReadByte(); if (value < 0 || header.Count > 65536) throw new IOException("invalid fixture request headers");
                    header.Add((byte)value); int count = header.Count;
                    if (count >= 4 && header[count - 4] == 13 && header[count - 3] == 10 && header[count - 2] == 13 && header[count - 1] == 10) break;
                }
                string headers = Encoding.ASCII.GetString(header.ToArray());
                Check(headers.StartsWith("POST /ocr/fixture HTTP/1.1") && headers.IndexOf("application/json; charset=utf-8", StringComparison.OrdinalIgnoreCase) >= 0, "OCR route/content type preserved");
                string authorization = headers.Split(new[] { "\r\n" }, StringSplitOptions.None).SingleOrDefault(line => line.StartsWith("Authorization:", StringComparison.OrdinalIgnoreCase));
                Check(string.IsNullOrWhiteSpace(settings.OcrApiKey) ? authorization == null : authorization == "Authorization: Bearer " + settings.OcrApiKey.Trim(), "OCR bearer/header omission policy");
                int length = int.Parse(headers.Split(new[] { "\r\n" }, StringSplitOptions.None).Single(line => line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)).Split(':')[1]);
                byte[] bytes = new byte[length]; int read = 0;
                while (read < length) { int count = await stream.ReadAsync(bytes, read, length - read); if (count == 0) throw new IOException("short fixture request"); read += count; }
                string raw = Encoding.UTF8.GetString(bytes); var body = JObject.Parse(raw);
                Check(body.Properties().Select(property => property.Name).SequenceEqual(new[] { "model", "messages", "temperature" }) && (string)body["model"] == settings.OcrModelName && (double)body["temperature"] == 0.0, "OCR has exact envelope/order and no unrelated model options");
                Check(body["messages"].Count() == 1 && (string)body["messages"][0]["role"] == "user", "single OCR user message");
                var content = body["messages"][0]["content"];
                Check(content.Count() == 2 && (string)content[0]["type"] == "text" && content[0]["text"] != null && (string)content[0]["text"] == settings.OcrSystemPrompt, "OCR text entry preserves null/whitespace/Unicode");
                string imageUrl = (string)content[1]["image_url"]["url"];
                const string prefix = "data:image/png;base64,";
                Check((string)content[1]["type"] == "image_url" && imageUrl.StartsWith(prefix) && Convert.FromBase64String(imageUrl.Substring(prefix.Length)).SequenceEqual(expectedPng), "exact generated PNG bytes/data URL");
                captures.Add(new JObject { ["case"] = name + "-" + round, ["json"] = raw, ["authorization"] = authorization });
                byte[] output = Encoding.UTF8.GetBytes(responses[round]);
                byte[] responseHeader = Encoding.ASCII.GetBytes("HTTP/1.1 " + statuses[round] + " Fixture\r\nContent-Type: application/json\r\nContent-Length: " + output.Length + "\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(responseHeader, 0, responseHeader.Length); await stream.WriteAsync(output, 0, output.Length);
            }
        });
        try
        {
            Task operation = action(new OcrService(settings));
            Task timeout = Task.Delay(TimeSpan.FromSeconds(12));
            Task first = await Task.WhenAny(operation, server, timeout); if (first != timeout) await first;
            Task both = Task.WhenAll(operation, server);
            if (await Task.WhenAny(both, timeout) != both) throw new TimeoutException("bounded OCR fixture timed out: " + name);
            await both;
        }
        finally { listener.Stop(); }
    }
    private static async Task Cases(Bitmap bitmap)
    {
        foreach (string prompt in new string[] { null, "", " \r\n", "한글 \"quoted\"\\path\t\n끝" })
        foreach (string key in new string[] { null, "", " \t", " fixture-only-key " })
        {
            var settings = Settings(); settings.OcrSystemPrompt = prompt; settings.OcrApiKey = key;
            await Capture("prompt-key-" + captures.Count, bitmap, settings, new[] { Response("  fixture OCR \r\n ") }, new[] { 200 }, async service => Check(await service.RecognizeAsync(bitmap) == "fixture OCR", "OCR trims successful result"));
        }
        foreach (var content in new[] { JValue.CreateNull(), new JValue(""), new JValue(123) })
        {
            string expected = content.Type == JTokenType.Null ? null : content.ToString();
            await Capture("content-" + content.Type, bitmap, Settings(), new[] { Response(content) }, new[] { 200 }, async service => Check(await service.RecognizeAsync(bitmap) == expected, "current dynamic response coercion/null behavior"));
        }
        foreach (string malformed in new[] { "not JSON", "null", "{}", "{\"choices\":[]}", "{\"choices\":[null]}", Response(new JArray("unsupported content")) })
            await Capture("malformed-" + captures.Count, bitmap, Settings(), new[] { malformed, Response("recovered fixture") }, new[] { 200, 200 }, async service => {
                await Failure(() => service.RecognizeAsync(bitmap), "OCR API request failed.", true);
                Check(await service.RecognizeAsync(bitmap) == "recovered fixture", "same OCR service recovers after malformed response");
            });
        foreach (int status in new[] { 400, 500 })
        {
            string statusName = status == 400 ? "BadRequest" : "InternalServerError";
            await Capture("status-" + status, bitmap, Settings(), new[] { "fixture server failure", Response("HTTP recovery fixture") }, new[] { status, 200 }, async service => {
                await Failure(() => service.RecognizeAsync(bitmap), "OCR API request failed (Status: " + statusName + ")." + Environment.NewLine + "fixture server failure", false);
                Check(await service.RecognizeAsync(bitmap) == "HTTP recovery fixture", "same service recovers after HTTP failure without fallback");
            });
        }
        var unused = new OcrService(Settings());
        try { await unused.RecognizeAsync(null); throw new Exception("null bitmap accepted"); }
        catch (ArgumentNullException ex) { Check(ex.ParamName == "bmp", "null bitmap rejected before routing"); }
        using (var disposed = new Bitmap(1, 1))
        {
            disposed.Dispose(); await Failure(() => unused.RecognizeAsync(disposed), "OCR API request failed.", true);
        }
        var invalidKey = Settings(); invalidKey.OcrApiKey = "bad\r\nfixture-key";
        await Failure(() => new OcrService(invalidKey).RecognizeAsync(bitmap), "OCR API request failed.", true);
        var closed = new TcpListener(IPAddress.Loopback, 0); closed.Start(); int port = ((IPEndPoint)closed.LocalEndpoint).Port; closed.Stop();
        var unavailable = Settings(); unavailable.OcrApiUrl = "http://127.0.0.1:" + port + "/unavailable";
        await Failure(() => new OcrService(unavailable).RecognizeAsync(bitmap), "OCR API request failed.", true);
    }
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify();
            string root = Path.GetFullPath(args[0]).TrimEnd('\\') + "\\"; string sandbox = Path.GetFullPath(args[1]).TrimEnd('\\') + "\\";
            Check(root.StartsWith(sandbox, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("ocr-api-") && string.Equals(root, AppDomain.CurrentDomain.BaseDirectory, StringComparison.OrdinalIgnoreCase), "isolated OCR contract root");
            using (var bitmap = new Bitmap(2, 2, PixelFormat.Format32bppArgb))
            {
                bitmap.SetPixel(0, 0, Color.Red); bitmap.SetPixel(1, 0, Color.FromArgb(128, 0, 255, 0)); bitmap.SetPixel(0, 1, Color.Blue); bitmap.SetPixel(1, 1, Color.Transparent);
                Task.Run(() => Cases(bitmap)).GetAwaiter().GetResult();
            }
            using (var hash = SHA256.Create()) Console.WriteLine("OCR request capture SHA256=" + BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(captures.ToString(Formatting.None)))).Replace("-", "").ToLowerInvariant());
            Console.WriteLine("OCR API contracts passed: " + checks + " actual bitmap/HTTP checks, " + captures.Count + " request captures; no native OCR or real images/endpoints used.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
