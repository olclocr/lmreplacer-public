using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LMReplacer;

internal static class OcrResponseLifetimeHarness
{
    private const int ExpectedDisposals = 1;
    private static int checks;
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); checks++; }
    private sealed class Content : HttpContent
    {
        private readonly byte[] bytes;
        internal int Disposals;
        internal Content(string body, bool badCharset)
        {
            bytes = Encoding.UTF8.GetBytes(body);
            Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = badCharset ? "fixture-unsupported-charset" : "utf-8" };
        }
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext context) => stream.WriteAsync(bytes, 0, bytes.Length);
        protected override bool TryComputeLength(out long length) { length = bytes.Length; return true; }
        protected override void Dispose(bool disposing) { if (disposing) Disposals++; base.Dispose(disposing); }
    }
    private sealed class Response : HttpResponseMessage
    {
        internal int Disposals;
        internal readonly Content Payload;
        internal Response(HttpStatusCode status, string body, bool badCharset) : base(status) { Payload = new Content(body, badCharset); Content = Payload; }
        protected override void Dispose(bool disposing) { if (disposing) Disposals++; base.Dispose(disposing); }
    }
    private sealed class Handler : HttpMessageHandler
    {
        internal string Mode = "success";
        internal bool Disposed;
        internal HttpRequestMessage Request;
        internal readonly List<Response> Responses = new List<Response>();
        internal TaskCompletionSource<bool> Started = new TaskCompletionSource<bool>();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            Started.TrySetResult(true);
            if (Mode == "wait") await Task.Delay(Timeout.Infinite, cancellationToken);
            if (Mode == "throw") throw new HttpRequestException("fixture network failure");
            var response = new Response(Mode == "status" ? HttpStatusCode.InternalServerError : HttpStatusCode.OK,
                Mode == "status" ? "fixture status failure" : Mode == "malformed" ? "not fixture JSON" : "{\"choices\":[{\"message\":{\"content\":\" fixture result \"}}]}", Mode == "charset");
            Responses.Add(response);
            return response;
        }
        protected override void Dispose(bool disposing) { Disposed = true; base.Dispose(disposing); }
        internal void CleanupResponses() { foreach (var response in Responses) if (response.Disposals == 0) response.Dispose(); }
    }
    private static OcrService Service(HttpClient client)
    {
        var settings = (ServerSettings)Activator.CreateInstance(typeof(ServerSettings), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new object[] { false }, null);
        settings.OcrApiUrl = "http://127.0.0.1/fixture-handler-only"; settings.OcrModelName = "fixture OCR"; settings.OcrSystemPrompt = "fixture prompt";
        return (OcrService)Activator.CreateInstance(typeof(OcrService), BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { settings, client }, null);
    }
    private static async Task<Exception> Failure(Func<Task<string>> action, bool status = false)
    {
        try { await action(); throw new Exception("expected OCR failure"); }
        catch (Exception ex)
        {
            if (ex.GetType().Name != "OcrRequestException") throw;
            Check(status ? ex.Message == "OCR API request failed (Status: InternalServerError)." + Environment.NewLine + "fixture status failure" && ex.InnerException == null : ex.Message == "OCR API request failed." && ex.InnerException != null, "OCR error wording/wrapping unchanged");
            return ex;
        }
    }
    private static async Task RequestDisposed(Handler handler)
    {
        try { await handler.Request.Content.ReadAsStringAsync(); throw new Exception("request content still open"); }
        catch (ObjectDisposedException) { checks++; }
    }
    private static void ResponseOwnership(Handler handler, Bitmap bitmap)
    {
        var response = handler.Responses[handler.Responses.Count - 1];
        Check(response.Disposals == ExpectedDisposals && response.Payload.Disposals == ExpectedDisposals, "response/content disposal count: " + response.Disposals + "/" + response.Payload.Disposals);
        Check(!handler.Disposed && bitmap.Width == 2, "caller client and bitmap remain usable");
    }
    private static async Task Cases(Bitmap bitmap)
    {
        foreach (string mode in new[] { "success", "status", "malformed", "charset" })
        using (var handler = new Handler { Mode = mode })
        using (var client = new HttpClient(handler))
        {
            try
            {
                var service = Service(client);
                if (mode == "success") Check(await service.RecognizeAsync(bitmap) == "fixture result", "successful OCR output");
                else await Failure(() => service.RecognizeAsync(bitmap), mode == "status");
                ResponseOwnership(handler, bitmap); await RequestDisposed(handler);
                handler.Mode = "success";
                Check(await service.RecognizeAsync(bitmap) == "fixture result", "same service/client recovers after " + mode);
                ResponseOwnership(handler, bitmap); await RequestDisposed(handler);
            }
            finally { handler.CleanupResponses(); }
        }
        using (var handler = new Handler { Mode = "throw" })
        using (var client = new HttpClient(handler))
        {
            var service = Service(client); await Failure(() => service.RecognizeAsync(bitmap));
            Check(handler.Responses.Count == 0 && !handler.Disposed, "transport failure obtains no response and preserves client"); await RequestDisposed(handler);
            handler.Mode = "success";
            try { Check(await service.RecognizeAsync(bitmap) == "fixture result", "transport failure recovery"); ResponseOwnership(handler, bitmap); }
            finally { handler.CleanupResponses(); }
        }
        using (var handler = new Handler { Mode = "wait" })
        using (var client = new HttpClient(handler) { Timeout = TimeSpan.FromMilliseconds(50) })
        {
            var service = Service(client);
            Exception error = await Failure(() => service.RecognizeAsync(bitmap));
            Check(error.InnerException is OperationCanceledException && handler.Responses.Count == 0 && !handler.Disposed, "injected timeout remains visible without disposing caller client"); await RequestDisposed(handler);
            handler.Mode = "success";
            try { Check(await service.RecognizeAsync(bitmap) == "fixture result", "timeout recovery on same service/client"); ResponseOwnership(handler, bitmap); }
            finally { handler.CleanupResponses(); }
        }
        using (var handler = new Handler { Mode = "wait" })
        using (var client = new HttpClient(handler))
        {
            var service = Service(client); Task<string> operation = service.RecognizeAsync(bitmap);
            if (await Task.WhenAny(handler.Started.Task, Task.Delay(3000)) != handler.Started.Task) throw new TimeoutException("fixture network boundary did not start");
            client.CancelPendingRequests(); Exception error = await Failure(() => operation);
            Check(error.InnerException is OperationCanceledException && handler.Responses.Count == 0, "external client cancellation remains visible"); await RequestDisposed(handler);
            handler.Mode = "success";
            try { Check(await service.RecognizeAsync(bitmap) == "fixture result", "cancellation recovery on same service/client"); ResponseOwnership(handler, bitmap); }
            finally { handler.CleanupResponses(); }
        }
    }
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify();
            string root = Path.GetFullPath(args[0]).TrimEnd('\\') + "\\"; string sandbox = Path.GetFullPath(args[1]).TrimEnd('\\') + "\\";
            Check(root.StartsWith(sandbox, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("ocr-lifetime-") && string.Equals(root, AppDomain.CurrentDomain.BaseDirectory, StringComparison.OrdinalIgnoreCase), "fixture-only application root");
            try { Service(null); throw new Exception("null injected HTTP client accepted"); }
            catch (TargetInvocationException ex) { Check(ex.InnerException is ArgumentNullException, "null injected client is explicit constructor error"); }
            using (var bitmap = new Bitmap(2, 2)) Task.Run(() => Cases(bitmap)).GetAwaiter().GetResult();
            Console.WriteLine("OCR response lifetime checks: " + checks + "; expected response/content disposal=" + ExpectedDisposals + "; actual external HTTP boundary only, no network/native OCR.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
