using System;
using System.Collections;
using System.Collections.Generic;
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

internal static class ResultChatSeedContractHarness
{
    private static int checks;
    private static string catalog;
    private static readonly Type Session = typeof(ServerSettings).Assembly.GetType("LMReplacer.ResultChatSession");
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const string Header = "The following information came from the popup result that opened this chat.";
    private static readonly string NL = Environment.NewLine;
    private static readonly JArray Captures = new JArray();
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }
    private static Message M(string role, string content) => new Message { Role=role,Content=content };
    private static JArray Messages(params Message[] messages) => JArray.FromObject(messages,JsonSerializer.Create(new JsonSerializerSettings { NullValueHandling=NullValueHandling.Ignore }));
    private static JObject Entry(string role,string content,string name=null) => new JObject { ["Role"]=role,["Name"]=name==null?JValue.CreateNull():new JValue(name),["Content"]=content };
    private static HistoryItem Fallback() => new HistoryItem { SystemPrompt="seed system",ExecutedPrompt_Title="title",SelectedText="selected",FullText="full",ExecutedPrompt_Content="executed",ExecutedPrompt_Template="unused template",ReplacementText="result" };
    private static string Context => (Header+"\n\n[Prompt Title]\ntitle\n\n[Selected Text]\nselected\n\n[Full Text]\nfull\n\n[Executed Prompt]\nexecuted\n\n[Result]\nresult\n").Replace("\n",NL);
    private static JArray FallbackMessages() => Messages(M("system","seed system"),M("system",Context),M("user","executed"),M("assistant","result"));
    private static JArray FallbackDisplay() => new JArray(Entry("System","seed system"),Entry("System",Context),Entry("User","executed"),Entry("Assistant","result"));
    private static string Transcript(string request,string response,string marker=">>> [HISTORY REQUEST] >>>") => marker+NL+request+NL+"<<< [RESPONSE] <<<"+NL+response;
    private static string Request(JArray messages,JArray tools=null)
    {
        var body=new JObject { ["messages"]=messages }; if(tools!=null) body["tools"]=tools; return body.ToString(Formatting.None);
    }
    private static string Reply(Message message) => new JObject { ["choices"]=new JArray(new JObject { ["message"]=message==null?JValue.CreateNull():JObject.FromObject(message) }) }.ToString(Formatting.None);
    private static ServerSettings Settings()
    {
        var settings=(ServerSettings)Activator.CreateInstance(typeof(ServerSettings),All,null,new object[]{false},null);
        settings.BaseUrl="http://127.0.0.1:1/not-contacted"; settings.ModelName="fixture-chat"; settings.ServiceProvider="openai";
        settings.BaseSystemPrompt="UNRELATED GLOBAL FIXTURE"; settings.UseSystemTools=true; settings.UseModelDefaultTemperature=false; settings.Temperature=0.25;
        settings.ApiKey="fixture-only-key"; settings.PromptHubUrl="";
        return settings;
    }
    private static object New(HistoryItem seed,ServerSettings settings)
    {
        Func<List<ToolItem>> loader=()=>JsonConvert.DeserializeObject<List<ToolItem>>(File.ReadAllText(catalog));
        try { return Activator.CreateInstance(Session,All,null,new object[]{seed,settings,loader},null); }
        catch(TargetInvocationException ex) { throw ex.InnerException; }
    }
    private static object Call(object session,string name,params object[] args)
    {
        try { return Session.GetMethod(name,All).Invoke(session,args); }
        catch(TargetInvocationException ex) { throw ex.InnerException; }
    }
    private static async Task<string> Serve(TcpListener listener)
    {
        using(var socket=await listener.AcceptTcpClientAsync())
        using(var stream=socket.GetStream())
        {
            socket.ReceiveTimeout=8000; var header=new List<byte>();
            while(true)
            {
                int value=stream.ReadByte(); if(value<0 || header.Count>65536) throw new IOException("invalid fixture request");
                header.Add((byte)value); int n=header.Count;
                if(n>=4 && header[n-4]==13 && header[n-3]==10 && header[n-2]==13 && header[n-1]==10) break;
            }
            string headers=Encoding.ASCII.GetString(header.ToArray());
            Check(headers.StartsWith("POST /result-seed/fixture HTTP/1.1") && headers.Contains("Authorization: Bearer fixture-only-key"),"actual request route and fixture authentication");
            if(headers.IndexOf("Expect: 100-continue",StringComparison.OrdinalIgnoreCase)>=0)
            { byte[] ready=Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n"); await stream.WriteAsync(ready,0,ready.Length); }
            int length=int.Parse(headers.Split(new[]{"\r\n"},StringSplitOptions.None).Single(line=>line.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase)).Split(':')[1]);
            byte[] bytes=new byte[length]; int read=0;
            while(read<length) { int count=await stream.ReadAsync(bytes,read,length-read); if(count==0) throw new IOException("short fixture request"); read+=count; }
            string raw=Encoding.UTF8.GetString(bytes);
            byte[] reply=Encoding.UTF8.GetBytes(Reply(M("assistant","fixture followup")));
            byte[] prefix=Encoding.ASCII.GetBytes("HTTP/1.1 200 Fixture\r\nContent-Type: application/json\r\nContent-Length: "+reply.Length+"\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(prefix,0,prefix.Length); await stream.WriteAsync(reply,0,reply.Length);
            return raw;
        }
    }
    private static async Task Case(string name,HistoryItem seed,JArray expectedMessages,JArray expectedDisplay,string[] expectedTools=null,bool useTools=true)
    {
        string beforeSeed=JsonConvert.SerializeObject(seed); var settings=Settings(); settings.UseSystemTools=useTools;
        var listener=new TcpListener(IPAddress.Loopback,0); listener.Start();
        settings.BaseUrl="http://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port+"/result-seed/fixture";
        try
        {
            DateTime before=DateTime.Now; object session=New(seed,settings); DateTime after=DateTime.Now;
            var display=JArray.FromObject(Session.GetProperty("DisplayEntries").GetValue(session));
            foreach(JObject entry in display)
            {
                DateTime timestamp=entry["Timestamp"].Value<DateTime>();
                Check(timestamp>=before && timestamp<=after,"display timestamps are actual creation time"); entry.Remove("Timestamp");
            }
            Check(JToken.DeepEquals(display,expectedDisplay),name+" exact initial display: "+display);
            const string question=" \nfollowup fixture\n ";
            object added=Call(session,"AddUserMessage",question);
            Check((string)added.GetType().GetProperty("Content").GetValue(added)==question,"followup input remains exact");
            var expected=(JArray)expectedMessages.DeepClone(); expected.Add(Messages(M("user",question))[0]);
            Task<string> server=Task.Run(()=>Serve(listener));
            var operation=(Task)Call(session,"ContinueAssistantAsync",false,CancellationToken.None);
            Task timeout=Task.Delay(TimeSpan.FromSeconds(10)); Task first=await Task.WhenAny(server,operation,timeout); if(first!=timeout) await first;
            Task both=Task.WhenAll(server,operation); if(await Task.WhenAny(both,timeout)!=both) throw new TimeoutException("seed fixture request timed out: "+name); await both;
            string raw=await server; var body=JObject.Parse(raw);
            Check(JToken.DeepEquals(body["messages"],expected),name+" exact reconstructed request messages: "+body["messages"]);
            Check(!raw.Contains("UNRELATED GLOBAL FIXTURE"),"seed reconstruction does not introduce global prompt");
            var toolNames=(body["tools"] as JArray ?? new JArray()).Select(tool=>(string)tool["function"]["name"]).ToArray();
            Check(toolNames.SequenceEqual(expectedTools ?? new string[0]),name+" captured tool policy preserved");
            Check(JsonConvert.SerializeObject(seed)==beforeSeed,"constructor/continuation leave source history unchanged");
            Captures.Add(new JObject { ["case"]=name,["display"]=display,["request"]=raw });
        }
        finally { listener.Stop(); }
    }
    private static async Task Cases()
    {
        await Case("null seed",null,new JArray(),new JArray());
        await Case("empty seed",new HistoryItem(),Messages(M("system",Header+NL)),new JArray(Entry("System",Header+NL)));
        await Case("full fallback",Fallback(),FallbackMessages(),FallbackDisplay());
        var whitespace=new HistoryItem { SystemPrompt=" \t",ExecutedPrompt_Title=" ",SelectedText="\n",FullText=null,ExecutedPrompt_Content=" ",ExecutedPrompt_Template="template fixture",ReplacementText="\t",RawJsonResponse="ignored raw JSON" };
        await Case("template and skipped whitespace",whitespace,Messages(M("system",Header+NL),M("user","template fixture")),new JArray(Entry("System",Header+NL),Entry("User","template fixture")));
        var records=Fallback(); records.ToolExecutionHistory.Add(new ToolExecutionRecord { ToolName="fixture_tool",Arguments="{\"x\":1}",Result="tool result" });
        string recordContext=Context+NL+"Tool Execution History:"+NL+"- fixture_tool"+NL+NL+"[Arguments]"+NL+"{\"x\":1}"+NL+NL+"[Result]"+NL+"tool result"+NL;
        await Case("fallback tool record",records,Messages(M("system","seed system"),M("system",recordContext),M("user","executed"),M("assistant","result")),new JArray(Entry("System","seed system"),Entry("System",recordContext),Entry("User","executed"),Entry("Assistant","result")));
        foreach(string marker in new[]{">>> [HISTORY REQUEST] >>>",">>> [REQUEST] >>>"})
        {
            var seed=Fallback(); seed.FullTranscript=Transcript(Request(Messages(M("SYSTEM","transcript system"),M("UsEr","transcript user"))),Reply(M("assistant"," transcript answer ")),marker);
            await Case(marker,seed,Messages(M("SYSTEM","transcript system"),M("UsEr","transcript user"),M("assistant"," transcript answer ")),new JArray(Entry("System","transcript system"),Entry("User","transcript user"),Entry("Assistant"," transcript answer ")));
        }
        var filtered=Fallback();
        filtered.FullTranscript=Transcript(Request(new JArray(JValue.CreateNull(),new JObject(),new JObject{["role"]=" "},JObject.FromObject(M("alien","not displayed")),JObject.FromObject(M("UsEr",null)))),Reply(M("assistant","")));
        await Case("request filtering and response placeholder",filtered,Messages(M("alien","not displayed"),M("UsEr",null),M("assistant","")),new JArray(Entry("User",""),Entry("Assistant","(응답 내용 없음)")));
        var finalOnly=Fallback(); finalOnly.FullTranscript=Transcript(Request(new JArray()),Reply(M("assistant","final only")));
        await Case("response only",finalOnly,Messages(M("assistant","final only")),new JArray(Entry("Assistant","final only")));
        var blankRole=Fallback(); blankRole.FullTranscript=Transcript(Request(new JArray()),Reply(M("","unfiltered final")));
        await Case("final role not filtered",blankRole,Messages(M("","unfiltered final")),new JArray());
        foreach(string response in new[]{"null","[]","not JSON","{}","{\"choices\":[]}","{\"choices\":[{}]}"})
        {
            var seed=Fallback(); seed.FullTranscript=Transcript(Request(Messages(M("user","valid request"))),response);
            await Case("absent final "+response,seed,Messages(M("user","valid request")),new JArray(Entry("User","valid request")));
        }
        foreach(string transcript in new[]{"missing markers",">>> [HISTORY REQUEST] >>> no braces <<< [RESPONSE] <<<",Transcript("{ malformed",Reply(M("assistant","ignored"))),Transcript("{\"messages\":{}}",Reply(M("assistant","ignored"))),Transcript("{}",Reply(M("assistant","ignored"))),Transcript(Request(new JArray()),"null"),Transcript(Request(Messages(M("user","must be cleared"))),"{\"choices\":[null]}"),Transcript(Request(Messages(M("user","must be cleared"))),"{ malformed response")})
        {
            var seed=Fallback(); seed.FullTranscript=transcript;
            await Case("fallback malformed "+Captures.Count,seed,FallbackMessages(),FallbackDisplay());
        }
        var toolAssistant=M("assistant"," calling "); toolAssistant.ToolCalls=new List<ToolCall>{new ToolCall{Id="call_fixture",Type="function",Function=new FunctionCall{Name="fixture_tool",Arguments="{\"x\":1}"}}};
        var toolReply=M("tool","tool output"); toolReply.ToolCallId="CALL_FIXTURE";
        var native=Fallback(); native.FullTranscript=Transcript(Request(Messages(toolAssistant,toolReply)),Reply(M("assistant","native final"))); native.ExecutedPrompt_ToolPolicyCaptured=true; native.ExecutedPrompt_AllowedTools=new List<string>{"fixture_tool"};
        await Case("native tool history and captured policy",native,Messages(toolAssistant,toolReply,M("assistant","native final")),new JArray(Entry("Assistant","calling"+NL+NL+"툴 호출:"+NL+"- fixture_tool"+NL+"{\"x\":1}"),Entry("Tool","tool output","fixture_tool"),Entry("Assistant","native final")),new[]{"fixture_tool"});
        var restored=Fallback(); restored.FullTranscript=Transcript(Request(Messages(M("user","policy user")),new JArray(new JObject{["type"]="function",["function"]=new JObject{["name"]="fixture_tool"}})),Reply(M("assistant","policy answer")));
        var policyMessages=Messages(M("user","policy user"),M("assistant","policy answer")); var policyDisplay=new JArray(Entry("User","policy user"),Entry("Assistant","policy answer"));
        await Case("policy restored from transcript",restored,policyMessages,policyDisplay,new[]{"fixture_tool"});
        await Case("global off retains restored policy restriction",restored,policyMessages,policyDisplay,null,false);
        restored.ExecutedPrompt_ToolPolicyCaptured=true; restored.ExecutedPrompt_AllowedTools.Clear();
        await Case("explicit empty policy overrides transcript",restored,policyMessages,policyDisplay);
        foreach(var seed in new[]{new HistoryItem { ToolExecutionHistory=new List<ToolExecutionRecord>{null} },new HistoryItem { FullTranscript=Transcript(Request(new JArray()),"{\"choices\":[{\"message\":{\"role\":\"assistant\",\"tool_calls\":[null]}}]}") }})
        {
            try { New(seed,Settings()); throw new Exception("invalid seed unexpectedly hidden"); }
            catch(NullReferenceException) { checks++; }
        }
    }
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify(); string root=Path.GetFullPath(args[0]).TrimEnd('\\')+"\\",sandbox=Path.GetFullPath(args[1]).TrimEnd('\\')+"\\";
            Check(root.StartsWith(sandbox,StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("result-seed-") && string.Equals(root,AppDomain.CurrentDomain.BaseDirectory,StringComparison.OrdinalIgnoreCase),"GUID-owned seed fixture root");
            catalog=Path.Combine(root,"fixture-tools.json"); File.WriteAllText(catalog,JsonConvert.SerializeObject(new[]{new ToolItem{Name="fixture_tool",Description="fixture",ScriptBody="'must never execute'",ParametersJson="{\"type\":\"object\",\"properties\":{\"x\":{\"type\":\"number\"}},\"required\":[\"x\"]}",IsActive=true}}));
            var path=Path.Combine(root,"default_settings.local.json"); var defaults=JObject.Parse(File.ReadAllText(path)); defaults["bootstrap_webhub_url"]=""; defaults["server_settings"]["prompt_hub_url"]=""; File.WriteAllText(path,defaults.ToString());
            SettingsService.Instance.SaveServerSettings(new ServerSettings{LogPayloads=true,PromptHubUrl="",ApiKey=null,OcrApiKey=null});
            LoggingService.StartLogger();
            try
            {
                Task.Run(Cases).GetAwaiter().GetResult();
                DateTime deadline=DateTime.UtcNow.AddSeconds(4); bool observed=false;
                while(DateTime.UtcNow<deadline)
                {
                    if(File.Exists(SettingsService.LogFilePath))
                    using(var file=new FileStream(SettingsService.LogFilePath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                    using(var reader=new StreamReader(file)) observed=reader.ReadToEnd().Contains("Result Chat Transcript Parse Error");
                    if(observed) break; Thread.Sleep(10);
                }
                Check(observed,"malformed transcript keeps actual diagnostic visibility");
            }
            finally { LoggingService.StopLogger(); }
            using(var hash=SHA256.Create()) Console.WriteLine("Result chat seed captures SHA256="+BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(Captures.ToString(Formatting.None)))).Replace("-", "").ToLowerInvariant());
            Console.WriteLine("Result chat seeds passed: "+checks+" actual display/HTTP/source-preservation checks; "+Captures.Count+" canonical captures; no UI/real endpoints/scripts.");
            return 0;
        }
        catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
