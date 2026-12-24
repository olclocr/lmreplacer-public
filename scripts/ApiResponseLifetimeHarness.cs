using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LMReplacer;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static class ApiResponseLifetimeHarness
{
    private const int ExpectedDisposals=1;
    private const bool ExpectedRequestDisposed=true;
    private static int checks;
    private static readonly JArray Captures=new JArray();
    private const string Success="{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\" fixture response \"}}]}";
    private static void Check(bool value,string message) { if(!value) throw new Exception(message); checks++; }
    private sealed class Content : HttpContent
    {
        private readonly byte[] bytes;
        internal int Disposals;
        internal Content(string value,bool badCharset) { bytes=Encoding.UTF8.GetBytes(value); Headers.ContentType=new MediaTypeHeaderValue("application/json") { CharSet=badCharset?"fixture-unsupported-charset":"utf-8" }; }
        protected override Task SerializeToStreamAsync(Stream stream,TransportContext context) => stream.WriteAsync(bytes,0,bytes.Length);
        protected override bool TryComputeLength(out long length) { length=bytes.Length; return true; }
        protected override void Dispose(bool disposing) { if(disposing) Disposals++; base.Dispose(disposing); }
    }
    private sealed class Response : HttpResponseMessage
    {
        internal int Disposals;
        internal readonly Content Payload;
        internal Response(HttpStatusCode status,string body,bool badCharset=false) : base(status) { Payload=new Content(body,badCharset); Content=Payload; }
        protected override void Dispose(bool disposing) { if(disposing) Disposals++; base.Dispose(disposing); }
    }
    private sealed class Handler : HttpMessageHandler
    {
        internal string Mode="success";
        internal bool Disposed;
        internal readonly List<HttpRequestMessage> Requests=new List<HttpRequestMessage>();
        internal readonly List<string> Bodies=new List<string>();
        internal readonly List<Response> Responses=new List<Response>();
        internal readonly TaskCompletionSource<bool> Started=new TaskCompletionSource<bool>();
        internal readonly TaskCompletionSource<bool> Gate=new TaskCompletionSource<bool>();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Requests.Add(request); Bodies.Add(await request.Content.ReadAsStringAsync().ConfigureAwait(false));
            Check(request.RequestUri.AbsoluteUri=="http://fixture.invalid/api" && request.Headers.Authorization.ToString()=="Bearer fixture-key" && request.Headers.Accept.Any(value=>value.MediaType=="application/json"),"actual request route/auth/accept unchanged");
            Started.TrySetResult(true);
            if(Mode=="wait") await Task.Delay(Timeout.Infinite,token).ConfigureAwait(false);
            if(Mode=="transport") throw new HttpRequestException("fixture transport failure");
            if(Mode=="gate") await Gate.Task.ConfigureAwait(false);
            int attempt=Responses.Count;
            bool retry=Mode=="exhausted" || Mode=="retrycancel" || (attempt==0 && Mode.StartsWith("retry",StringComparison.Ordinal));
            var status=Mode=="status"?HttpStatusCode.BadRequest:retry && Mode!="retrybody"?(Mode=="retry429"?(HttpStatusCode)429:HttpStatusCode.ServiceUnavailable):HttpStatusCode.OK;
            string body=retry?(Mode=="retrybody"?"Unknown channel: None":Mode=="retry429"?"try again in 0.1s":"fixture retry failure"):Mode=="status"?"fixture status failure":Mode=="malformed"?"not fixture JSON":Mode=="null"?"null":Success;
            var response=new Response(status,body,Mode=="charset"); if(Mode=="retry429") response.Headers.RetryAfter=new RetryConditionHeaderValue(TimeSpan.Zero);
            Responses.Add(response); return response;
        }
        protected override void Dispose(bool disposing) { Disposed=true; base.Dispose(disposing); }
        internal void Cleanup() { foreach(var response in Responses) if(response.Disposals==0) response.Dispose(); foreach(var request in Requests) request.Dispose(); }
    }
    private sealed class QueuedContext : SynchronizationContext,IDisposable
    {
        private readonly BlockingCollection<Action> queue=new BlockingCollection<Action>();
        public override void Post(SendOrPostCallback action,object state) => queue.Add(()=>action(state));
        internal Action Take() { Action action; if(!queue.TryTake(out action,4000)) throw new TimeoutException("fixture synchronization continuation not posted"); return action; }
        internal void Pump(Task operation) { while(!operation.IsCompleted) Take()(); }
        public void Dispose() => queue.Dispose();
    }
    private static OpenAiApiService Service(HttpClient client)
    {
        var settings=(ServerSettings)Activator.CreateInstance(typeof(ServerSettings),BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,new object[]{false},null);
        settings.BaseUrl="http://fixture.invalid/api"; settings.ApiKey=" fixture-key "; settings.ModelName="fixture-model"; settings.ServiceProvider="openai"; settings.BaseSystemPrompt="GLOBAL FIXTURE"; settings.UseSystemTools=false;
        Func<List<ToolItem>> catalog=()=>new List<ToolItem>();
        return (OpenAiApiService)Activator.CreateInstance(typeof(OpenAiApiService),BindingFlags.Instance|BindingFlags.NonPublic,null,new object[]{settings,catalog,client},null);
    }
    private static async Task<OpenAiApiResponse> Invoke(OpenAiApiService service,string path,CancellationToken token)
    {
        if(path=="ordinary") return await service.GetCompletionAsync("fixture prompt","fixture system",false,false,0.25,true,null,token);
        if(path=="forced") return await service.GetCompletionWithSingleToolChoiceAsync("fixture prompt",new { type="function",function=new { name="fixture_tool",description="fixture",parameters=new { type="object",properties=new {} } } },"fixture_tool","fixture system",false,0.25,token);
        var history=new List<Message>{new Message { Role="user",Content="history fixture" }}; string before=JsonConvert.SerializeObject(history);
        var result=await service.GetCompletionWithHistoryAsync(history,"fixture system",false,0.25,null,true,token);
        Check(before==JsonConvert.SerializeObject(history),"history request leaves caller messages unchanged"); return result;
    }
    private static void Ownership(Handler handler)
    {
        Check(!handler.Disposed,"service never disposes injected/shared client handler");
        foreach(var response in handler.Responses) Check(response.Disposals==ExpectedDisposals && response.Payload.Disposals==ExpectedDisposals,"response/content ownership counts: "+response.Disposals+"/"+response.Payload.Disposals);
        foreach(var request in handler.Requests)
        {
            bool disposed=false;
            try { request.Content=request.Content; } catch(ObjectDisposedException) { disposed=true; }
            Check(disposed==ExpectedRequestDisposed,"request message disposal state: "+disposed);
        }
    }
    private static void Capture(string name,Handler handler,OpenAiApiResponse result)
    {
        Captures.Add(new JObject { ["case"]=name,["requests"]=JArray.FromObject(handler.Bodies),["response"]=result==null?JValue.CreateNull():JObject.FromObject(result) });
    }
    private static async Task<OpenAiApiResponse> Bounded(Task<OpenAiApiResponse> operation)
    {
        if(await Task.WhenAny(operation,Task.Delay(30000))!=operation) throw new TimeoutException("API fixture exceeded bound"); return await operation;
    }
    private static async Task Cases()
    {
        foreach(string path in new[]{"ordinary","forced","history"})
        foreach(string mode in new[]{"success","status","malformed","null","charset","transport"})
        using(var handler=new Handler { Mode=mode })
        using(var client=new HttpClient(handler))
        {
            try
            {
                var service=Service(client); var result=await Bounded(Invoke(service,path,CancellationToken.None));
                Check(result.Choices[0].FinishReason==(mode=="success"?null:"error"),"success/error result shape for "+path+"/"+mode);
                if(mode=="success") Check(result.Choices[0].Message.Content==" fixture response " && result.RawJson==Success,"successful text/raw response unchanged");
                Ownership(handler); Capture(path+"/"+mode,handler,result); handler.Mode="success";
                Check((await Bounded(Invoke(service,path,CancellationToken.None))).Choices[0].Message.Content==" fixture response ","same service/client recovers after "+mode); Ownership(handler);
            }
            finally { handler.Cleanup(); }
        }
        foreach(string mode in new[]{"retry500","retry429","retrybody","exhausted"})
        using(var handler=new Handler { Mode=mode })
        using(var client=new HttpClient(handler))
        {
            try
            {
                var service=Service(client); var result=await Bounded(Invoke(service,"ordinary",CancellationToken.None));
                Check(handler.Responses.Count==(mode=="exhausted"?4:2),"actual Polly retry count for "+mode);
                Check(result.Choices[0].FinishReason==(mode=="exhausted"?"error":null),"retry result shape");
                Check(handler.Bodies.All(body=>body==handler.Bodies[0]),"retry sends identical payload bytes"); Ownership(handler); Capture(mode,handler,result);
                handler.Mode="success"; Check((await Bounded(Invoke(service,"ordinary",CancellationToken.None))).Choices[0].Message.Content==" fixture response ","retry failure/success recovery"); Ownership(handler);
            }
            finally { handler.Cleanup(); }
        }
        using(var handler=new Handler { Mode="wait" })
        using(var client=new HttpClient(handler) { Timeout=TimeSpan.FromMilliseconds(50) })
        {
            try
            {
                var service=Service(client);
                try { await Bounded(Invoke(service,"ordinary",CancellationToken.None)); throw new Exception("timeout not propagated"); }
                catch(OperationCanceledException) { Check(handler.Responses.Count==0,"client timeout gets no response"); }
                Ownership(handler); handler.Mode="success"; Check((await Invoke(service,"ordinary",CancellationToken.None)).Choices[0].Message.Content==" fixture response ","timeout recovery keeps client alive"); Ownership(handler);
            }
            finally { handler.Cleanup(); }
        }
        using(var handler=new Handler { Mode="gate" })
        using(var client=new HttpClient(handler))
        using(var cancellation=new CancellationTokenSource())
        using(var context=new QueuedContext())
        {
            var previous=SynchronizationContext.Current;
            try
            {
                var service=Service(client); SynchronizationContext.SetSynchronizationContext(context);
                Task<OpenAiApiResponse> operation=Invoke(service,"ordinary",cancellation.Token);
                Check(handler.Started.Task.Wait(2000),"external handler starts before gated response"); handler.Gate.SetResult(true);
                Action continuation=context.Take(); Check(handler.Responses.Count==1,"response arrived before UI continuation resumes"); cancellation.Cancel(); continuation(); context.Pump(operation);
                try { operation.GetAwaiter().GetResult(); throw new Exception("post-response cancellation not propagated"); }
                catch(OperationCanceledException ex) { Check(ex.CancellationToken==cancellation.Token,"post-response/read cancellation preserves original token"); }
                Ownership(handler); Capture("canceled after response before continuation",handler,null);
            }
            finally { SynchronizationContext.SetSynchronizationContext(previous); handler.Cleanup(); }
        }
        using(var handler=new Handler { Mode="wait" })
        using(var client=new HttpClient(handler))
        using(var cancellation=new CancellationTokenSource())
        {
            try
            {
                var service=Service(client); Task<OpenAiApiResponse> operation=Invoke(service,"history",cancellation.Token); await handler.Started.Task; cancellation.Cancel();
                try { await Bounded(operation); throw new Exception("send cancellation ignored"); } catch(OperationCanceledException) { Check(handler.Responses.Count==0,"send cancellation gets no response"); }
                Ownership(handler); handler.Mode="success"; Check((await Invoke(service,"ordinary",CancellationToken.None)).Choices[0].Message.Content==" fixture response ","send cancellation recovery"); Ownership(handler);
            }
            finally { handler.Cleanup(); }
        }
        using(var handler=new Handler { Mode="retrycancel" })
        using(var client=new HttpClient(handler))
        using(var cancellation=new CancellationTokenSource())
        {
            try
            {
                var service=Service(client); int prior=RetryLogs(); var operation=Invoke(service,"ordinary",cancellation.Token); DateTime deadline=DateTime.UtcNow.AddSeconds(2);
                while(RetryLogs()==prior && DateTime.UtcNow<deadline) await Task.Delay(10);
                Check(RetryLogs()>prior,"actual retry callback/log reached before cancellation"); cancellation.Cancel();
                try { await Bounded(operation); throw new Exception("retry cancellation ignored"); } catch(OperationCanceledException ex) { Check(ex.CancellationToken==cancellation.Token,"retry delay cancellation keeps original token"); }
                Check(handler.Responses.Count==1,"retry delay cancellation prevents a second attempt"); Ownership(handler); Capture("retry delay canceled",handler,null);
                handler.Mode="success"; Check((await Invoke(service,"ordinary",CancellationToken.None)).Choices[0].Message.Content==" fixture response ","retry-delay cancellation recovery"); Ownership(handler);
            }
            finally { handler.Cleanup(); }
        }
    }
    private static int RetryLogs()
    {
        if(!File.Exists(SettingsService.LogFilePath)) return 0;
        using(var file=new FileStream(SettingsService.LogFilePath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
        using(var reader=new StreamReader(file)) return reader.ReadToEnd().Split(new[]{"API Retry"},StringSplitOptions.None).Length-1;
    }
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify(); string root=Path.GetFullPath(args[0]).TrimEnd('\\')+"\\",sandbox=Path.GetFullPath(args[1]).TrimEnd('\\')+"\\";
            Check(root.StartsWith(sandbox,StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("api-lifetime-") && string.Equals(root,AppDomain.CurrentDomain.BaseDirectory,StringComparison.OrdinalIgnoreCase),"isolated GUID API fixture");
            string path=Path.Combine(root,"default_settings.local.json"); var defaults=JObject.Parse(File.ReadAllText(path)); defaults["bootstrap_webhub_url"]=""; defaults["server_settings"]["prompt_hub_url"]=""; File.WriteAllText(path,defaults.ToString());
            SettingsService.Instance.SaveServerSettings(new ServerSettings { LogPayloads=true,PromptHubUrl="",ApiKey=null,OcrApiKey=null });
            LoggingService.StartLogger(); try { Task.Run(Cases).GetAwaiter().GetResult(); } finally { LoggingService.StopLogger(); }
            using(var hash=SHA256.Create()) Console.WriteLine("API lifetime captures SHA256="+BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(Captures.ToString(Formatting.None)))).Replace("-","").ToLowerInvariant());
            Console.WriteLine("API lifetime passed: "+checks+" actual HTTP/Polly/resource checks; "+Captures.Count+" captures; expected response disposals="+ExpectedDisposals+", request disposed="+ExpectedRequestDisposed+"; no real network/scripts/UI.");
            return 0;
        }
        catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
