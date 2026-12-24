using System;
using System.Collections;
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

internal static class HubDefaultsDesktopContractHarness
{
    private static int checks;
    private static readonly JArray Captures=new JArray();
    private const BindingFlags All=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    private static void Check(bool value,string message) { if(!value) throw new Exception(message); checks++; }
    private static object Call(object target,string name,params object[] args)
    {
        try { return target.GetType().GetMethod(name,All).Invoke(target,args); } catch(TargetInvocationException ex) { throw ex.InnerException; }
    }
    private static async Task Serve(TcpListener listener,string body)
    {
        using(var socket=await listener.AcceptTcpClientAsync())
        using(var stream=socket.GetStream())
        {
            socket.ReceiveTimeout=5000; var header=new StringBuilder();
            while(!header.ToString().EndsWith("\r\n\r\n",StringComparison.Ordinal)) { int next=stream.ReadByte(); if(next<0 || header.Length>65536) throw new IOException("invalid fixture request"); header.Append((char)next); }
            Check(header.ToString().StartsWith("GET /api/defaults HTTP/1.1",StringComparison.Ordinal),"real desktop client requests actual defaults route");
            byte[] bytes=Encoding.UTF8.GetBytes(body),prefix=Encoding.ASCII.GetBytes("HTTP/1.1 200 Fixture\r\nContent-Type: application/json\r\nContent-Length: "+Encoding.UTF8.GetByteCount(body)+"\r\nConnection: close\r\n\r\n");
            await stream.WriteAsync(prefix,0,prefix.Length); await stream.WriteAsync(bytes,0,bytes.Length);
        }
    }
    private static async Task Cases(JArray fixtures,JObject local)
    {
        var app=typeof(ServerSettings).Assembly;
        object client=Activator.CreateInstance(app.GetType("LMReplacer.DefaultSettingsHubClient"),true);
        object provider=app.GetType("LMReplacer.DefaultSettingsProvider").GetProperty("Instance").GetValue(null);
        foreach(JObject fixture in fixtures)
        {
            var listener=new TcpListener(IPAddress.Loopback,0); listener.Start(); object bundle;
            try
            {
                Task server=Task.Run(()=>Serve(listener,(string)fixture["raw_json"]));
                var operation=(Task)Call(client,"FetchDefaultsAsync","http://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port,TimeSpan.FromSeconds(4));
                Task both=Task.WhenAll(server,operation); if(await Task.WhenAny(both,Task.Delay(6000))!=both) throw new TimeoutException("Hub defaults desktop loopback timed out"); await both;
                bundle=operation.GetType().GetProperty("Result").GetValue(operation);
            }
            finally { listener.Stop(); }
            string before=JsonConvert.SerializeObject(bundle); var body=(JObject)fixture["body"]; var expected=(JObject)body["server_settings"];
            Check((int)bundle.GetType().GetProperty("SchemaVersion").GetValue(bundle)==1,"actual bundle schema deserialization");
            object limit=Call(bundle,"GetKnownMaxTokens"); long? maximum=fixture["expected_max_tokens"].Type==JTokenType.Null?(long?)null:fixture["expected_max_tokens"].Value<long>();
            Check((limit==null?(long?)null:(long)limit)==maximum,"actual desktop token metadata interpretation for "+fixture["case"]);
            var preserved=(ServerSettings)Activator.CreateInstance(typeof(ServerSettings),All,null,new object[]{false},null); preserved.ApiKey="PRESERVED FIXTURE"; preserved.OcrApiKey="PRESERVED OCR FIXTURE";
            var settings=(ServerSettings)Call(provider,"CreateServerSettings",bundle,preserved,null);
            Check(settings.BaseUrl==(string)expected["base_url"] && settings.PromptHubUrl==(string)body["bootstrap_webhub_url"],"actual server settings preserve origin/mount URLs");
            Check(settings.ModelName==(string)expected["model_name"] && settings.OcrModelName==(string)expected["ocr_model_name"] && settings.OcrApiUrl==(string)expected["ocr_api_url"],"actual chat/OCR model defaults");
            Check(settings.OcrSystemPrompt==(string)expected["ocr_system_prompt"] && settings.ExtractionRegex==(string)expected["extraction_regex"],"OCR instructions and extraction regex exact");
            Check(settings.UseSystemTools && settings.UseModelDefaultTemperature && settings.LogPayloads && settings.Temperature==0.7 && settings.OcrActionType.ToString()=="AppendNewline","actual boolean/numeric/action defaults");
            Check(settings.ApiKey=="PRESERVED FIXTURE" && settings.OcrApiKey=="PRESERVED OCR FIXTURE","default construction preserves explicit local credentials without persistence");
            var stt=(SttSettings)Call(provider,"CreateSttSettings",bundle,null); var expectedStt=(JObject)body["stt_settings"];
            Check(stt.Mode==SttInteractionMode.Assist && stt.WebSocketUrl=="" && stt.ChunkMilliseconds==100 && stt.AlwaysOnTop && !stt.AutorunPrompt && stt.AutorunPromptId=="none","actual STT defaults and disabled autorun");
            Check(stt.TranscriptionOptionsText==(string)expectedStt["transcription_options_text"],"STT options exact text");
            var panel=(MainPanelSettings)Call(provider,"CreateMainPanelSettings",bundle,null);
            Check(panel.ManualPromptId==(string)expectedStt["manual_prompt_id"],"legacy manual selection projects into current main-panel owner");
            int tools=((ICollection)Call(provider,"CreateTools",bundle)).Count,prompts=((ICollection)Call(provider,"CreatePrompts",bundle)).Count;
            Check(tools==((JArray)local["tools"]).Count && prompts==((JArray)local["prompts"]).Count,"empty/omitted Hub catalogs preserve local fallback counts");
            Check(before==JsonConvert.SerializeObject(bundle),"actual factories leave wire bundle unchanged");
            Captures.Add(new JObject { ["case"]=fixture["case"],["base_url"]=settings.BaseUrl,["model"]=settings.ModelName,["known_max_tokens"]=maximum.HasValue?new JValue(maximum.Value):JValue.CreateNull(),["stt_mode"]=stt.Mode.ToString(),["manual_id"]=panel.ManualPromptId,["tools"]=tools,["prompts"]=prompts });
        }
    }
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify(); string root=Path.GetFullPath(args[0]).TrimEnd('\\')+"\\",sandbox=Path.GetFullPath(args[1]).TrimEnd('\\')+"\\",fixturePath=Path.GetFullPath(args[2]);
            Check(root.StartsWith(sandbox,StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("hub-defaults-") && string.Equals(root,AppDomain.CurrentDomain.BaseDirectory,StringComparison.OrdinalIgnoreCase) && fixturePath.StartsWith(root,StringComparison.OrdinalIgnoreCase),"all actual defaults fixtures stay in owned GUID root");
            string path=Path.Combine(root,"default_settings.local.json"); var local=JObject.Parse(File.ReadAllText(path)); local["bootstrap_webhub_url"]=""; local["server_settings"]["prompt_hub_url"]=""; File.WriteAllText(path,local.ToString());
            byte[] source=File.ReadAllBytes(path),wire=File.ReadAllBytes(fixturePath); var fixtures=JArray.Parse(Encoding.UTF8.GetString(wire));
            Task.Run(()=>Cases(fixtures,local)).GetAwaiter().GetResult();
            Check(source.SequenceEqual(File.ReadAllBytes(path)) && wire.SequenceEqual(File.ReadAllBytes(fixturePath)),"local defaults and actual Hub response fixture bytes unchanged");
            using(var hash=SHA256.Create()) Console.WriteLine("Hub/desktop defaults SHA256="+BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(Captures.ToString(Formatting.None)))).Replace("-","").ToLowerInvariant());
            Console.WriteLine("Hub/desktop defaults passed: "+checks+" actual HTTP/bundle/factory checks; "+Captures.Count+" actual Hub bodies; no real Hub/model, credential persistence, audio or UI.");
            return 0;
        }
        catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
