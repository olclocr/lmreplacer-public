using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using LMReplacer;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static class OptimizationLoopContractHarness
{
    private const BindingFlags All=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    private static readonly Type FormType=typeof(ServerSettings).Assembly.GetType("LMReplacer.OptimizeLoopForm");
    private static readonly JArray Captures=new JArray();
    private static string root;
    private static int checks;
    private static void Check(bool value,string message) { if(!value) throw new Exception(message); Interlocked.Increment(ref checks); }
    private sealed class FixtureContext : SynchronizationContext,IDisposable
    {
        private readonly BlockingCollection<Action> queue=new BlockingCollection<Action>();
        public override void Post(SendOrPostCallback callback,object state) => queue.Add(()=>callback(state));
        public override SynchronizationContext CreateCopy() => this;
        internal void Run(Func<Task> action)
        {
            var previous=Current; SetSynchronizationContext(this);
            try
            {
                Task operation=action(); DateTime deadline=DateTime.UtcNow.AddMinutes(2);
                while(!operation.IsCompleted)
                {
                    Action callback; if(queue.TryTake(out callback,1000)) callback();
                    if(DateTime.UtcNow>deadline) throw new TimeoutException("fixture context exceeded global bound");
                }
                operation.GetAwaiter().GetResult();
            }
            finally { SetSynchronizationContext(previous); }
        }
        public void Dispose() => queue.Dispose();
    }
    private sealed class DataForm : IDisposable
    {
        internal readonly object Value=FormatterServices.GetUninitializedObject(FormType);
        internal readonly Dictionary<string,Control> Controls=new Dictionary<string,Control>();
        internal readonly PromptItem Prompt;
        internal readonly ServerSettings Settings;
        internal DataForm(string endpoint,int trials,string mode)
        {
            foreach(string name in new[]{"txtApiServer","txtApiKey","textModelName","txtOriginalPrompt","txtInputText","txtIdealAnswer","txtRecommendedPrompt","txtRecommendationResult","txtRecommendationReport"}) Bind(name,new TextBox { Multiline=true });
            foreach(string name in new[]{"numLoopCount","numBranchCount","numValidateCount","numStepDelay"}) Bind(name,new NumericUpDown { Minimum=0,Maximum=1000 });
            Bind("btnApply",new Button { Enabled=false }); Bind("btnViewReport",new Button { Enabled=false });
            Number("numLoopCount").Value=1; Number("numBranchCount").Value=2; Number("numValidateCount").Value=trials;
            Text("txtApiServer").Text=endpoint+"optimizer"; Text("txtApiKey").Text="fixture-opt-key"; Text("textModelName").Text="fixture-optimizer";
            Text("txtOriginalPrompt").Text="original {text} 한글"; Text("txtInputText").Text="input A\nfixture"; Text("txtIdealAnswer").Text="ideal A";
            Settings=(ServerSettings)Activator.CreateInstance(typeof(ServerSettings),BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,new object[]{false},null);
            Settings.BaseUrl=endpoint+"exec"; Settings.ApiKey="fixture-exec-key"; Settings.ModelName="fixture-execution"; Settings.ServiceProvider="openai"; Settings.PromptHubUrl=""; Settings.BaseSystemPrompt="fixture global"; Settings.SystemPrompts=new List<SystemPromptPreset>(); Settings.ExtractionRegex="(?s)<fixture>(.*?)</fixture>"; Settings.UseSystemTools=false; Settings.UseModelDefaultTemperature=false; Settings.Temperature=0.45;
            Prompt=new PromptItem { Id=Guid.Parse("11111111-2222-3333-4444-555555555555"),Title="fixture",Prompt="unmodified saved prompt",SystemPrompt="fixture system",EnableThinking=false,ToolNone=true,Arguments=mode=="nulls"?null:mode=="empty"?new List<string>():new List<string>{" arg-one ","arg-two"},Tools=mode=="nulls"?null:mode=="empty"?new List<string>():new List<string>{" raw tool ","second"},CreatedDate=new DateTime(2020,1,1) };
            Field("_settings").SetValue(Value,Settings); Field("_prompt").SetValue(Value,Prompt); Field("_allLogs").SetValue(Value,new List<string>());
            Check(Controls.Values.All(control=>!control.IsHandleCreated),"explicit actual controls start without handles");
        }
        private static FieldInfo Field(string name) => FormType.GetField(name,All);
        private void Bind(string name,Control control) { Field(name).SetValue(Value,control); Controls.Add(name,control); }
        internal TextBox Text(string name) => (TextBox)Controls[name];
        internal NumericUpDown Number(string name) => (NumericUpDown)Controls[name];
        internal object Get(string name) => Field(name).GetValue(Value);
        internal Task Run(CancellationToken token)
        {
            try { return (Task)FormType.GetMethod("RunOptimizationLoopAsync",All).Invoke(Value,new object[]{token}); } catch(TargetInvocationException ex) { throw ex.InnerException; }
        }
        public void Dispose() { foreach(var control in Controls.Values) control.Dispose(); }
    }
    private sealed class Gate
    {
        internal readonly TaskCompletionSource<bool> Arrived=new TaskCompletionSource<bool>();
        internal readonly TaskCompletionSource<bool> Continue=new TaskCompletionSource<bool>();
    }
    private sealed class Reply
    {
        internal readonly string Path,Content;
        internal readonly int Status;
        internal Reply(string path,string content,int status=200) { Path=path;Content=content;Status=status; }
    }
    private sealed class Server : IDisposable
    {
        private readonly TcpListener listener=new TcpListener(IPAddress.Loopback,0);
        internal readonly JArray Requests=new JArray();
        internal readonly Dictionary<int,Gate> Gates=new Dictionary<int,Gate>();
        internal string Endpoint { get { return "http://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port+"/"; } }
        internal Server() { listener.Start(); }
        internal async Task Serve(List<Reply> replies,DataForm form)
        {
            for(int index=0;index<replies.Count;index++)
            using(var socket=await listener.AcceptTcpClientAsync())
            using(var stream=socket.GetStream())
            {
                socket.ReceiveTimeout=5000; var headers=new List<byte>();
                while(true)
                {
                    int next=stream.ReadByte(); if(next<0 || headers.Count>65536) throw new IOException("invalid fixture headers"); headers.Add((byte)next); int n=headers.Count;
                    if(n>=4 && headers[n-4]==13 && headers[n-3]==10 && headers[n-2]==13 && headers[n-1]==10) break;
                }
                string header=Encoding.ASCII.GetString(headers.ToArray());
                if(header.IndexOf("Expect: 100-continue",StringComparison.OrdinalIgnoreCase)>=0) { byte[] ready=Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n"); await stream.WriteAsync(ready,0,ready.Length); }
                int length=int.Parse(header.Split(new[]{"\r\n"},StringSplitOptions.None).Single(line=>line.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase)).Split(':')[1]);
                byte[] bytes=new byte[length]; int read=0;
                while(read<length) { int count=await stream.ReadAsync(bytes,read,length-read); if(count==0) throw new IOException("short fixture body"); read+=count; }
                string path=header.Split(' ')[1],raw=Encoding.UTF8.GetString(bytes);
                Check(path=="/"+replies[index].Path && header.Contains("Authorization: Bearer "+(path=="/exec"?"fixture-exec-key":"fixture-opt-key")),"actual execution/optimizer route and fixture credentials");
                Requests.Add(new JObject { ["path"]=path,["body"]=raw,["status"]=form.Text("txtRecommendedPrompt").Text });
                Gate gate; if(Gates.TryGetValue(index,out gate)) { gate.Arrived.TrySetResult(true); await gate.Continue.Task; }
                string json=replies[index].Status==200?new JObject { ["choices"]=new JArray(new JObject { ["message"]=new JObject { ["role"]="assistant",["content"]=replies[index].Content } }) }.ToString(Formatting.None):replies[index].Content;
                byte[] response=Encoding.UTF8.GetBytes(json),prefix=Encoding.ASCII.GetBytes("HTTP/1.1 "+replies[index].Status+" Fixture\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: "+Encoding.UTF8.GetByteCount(json)+"\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(prefix,0,prefix.Length); await stream.WriteAsync(response,0,response.Length);
            }
        }
        public void Dispose() => listener.Stop();
    }
    private static async Task Bounded(Task operation,int milliseconds=12000)
    {
        if(await Task.WhenAny(operation,Task.Delay(milliseconds))!=operation) throw new TimeoutException("optimizer fixture exceeded bound"); await operation;
    }
    private static string User(JToken record) => JObject.Parse((string)record["body"])["messages"].Last(message=>(string)message["role"]=="user")["content"].Value<string>();
    private static List<Reply> Replies(string mode,int trials)
    {
        var replies=new List<Reply>{new Reply("exec","baseline output")};
        string candidates=mode=="malformed"?"not-json candidate":mode=="zero"?"{\"prompts\":{}}":"{\"prompts\":[\"candidate-1 {text}\",\"candidate-2\"]}";
        replies.Add(new Reply("optimizer",mode=="http-error"?"fixture API error":candidates,mode=="http-error"?400:200));
        int count=mode=="zero"?0:mode=="malformed" || mode=="http-error"?1:2;
        for(int candidate=0;candidate<count;candidate++) for(int trial=0;trial<trials;trial++) replies.Add(new Reply("exec","candidate "+(candidate+1)+" trial "+(trial+1)));
        string selection=mode=="malformed" || mode=="zero"?"not-json selection":mode=="null-best"?"{\"best_prompt\":null,\"reasoning\":null}":"{\"best_prompt\":\"selected {text}\",\"reasoning\":\"fixture reason\"}";
        replies.Add(new Reply("optimizer",selection));
        if(mode!="zero") for(int trial=0;trial<trials;trial++) replies.Add(new Reply("exec","final trial "+(trial+1)));
        return replies;
    }
    private static async Task Case(string mode,string culture,int trials)
    {
        WindowsFormsSynchronizationContext.AutoInstall=false;
        CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo(culture);
        foreach(string file in Directory.GetFiles(root,"OptimizationReport_*.md")) File.Delete(file);
        using(var server=new Server())
        using(var form=new DataForm(server.Endpoint,trials,mode))
        using(var cancellation=new CancellationTokenSource())
        {
            Check(SynchronizationContext.Current is FixtureContext,"actual controls run on explicitly pumped fixture context");
            bool canceled=mode.StartsWith("cancel",StringComparison.Ordinal); var replies=canceled?new List<Reply>():Replies(mode,trials);
            if(mode=="cancel-flight") replies.Add(new Reply("exec","baseline output"));
            if(mode=="live" || mode=="cancel-flight") server.Gates.Add(0,new Gate()); if(mode=="live") server.Gates.Add(2,new Gate());
            var reportFixtures=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool reportFailure=mode=="report-failure",reportOverwrite=mode=="report-overwrite";
            if(reportFailure || reportOverwrite) server.Gates.Add(replies.Count-1,new Gate());
            if(mode=="cancel-pre") cancellation.Cancel(); if(mode=="cancel-delay") form.Number("numStepDelay").Value=500;
            string promptBefore=JsonConvert.SerializeObject(form.Prompt),settingsBefore=JsonConvert.SerializeObject(form.Settings); DateTime began=DateTime.Now;
            Task transport=server.Serve(replies,form),operation=form.Run(cancellation.Token);
            if(mode=="live")
            {
                await Bounded(server.Gates[0].Arrived.Task); form.Text("txtOriginalPrompt").Text="original B {text}"; form.Text("txtInputText").Text="input B"; form.Text("txtIdealAnswer").Text="ideal B"; server.Gates[0].Continue.SetResult(true);
                await Bounded(server.Gates[2].Arrived.Task); form.Text("txtInputText").Text="input C"; form.Text("txtIdealAnswer").Text="ideal C"; server.Gates[2].Continue.SetResult(true);
            }
            if(mode=="cancel-delay") { await Task.Delay(60); Check(!operation.IsCompleted,"configured step delay does not execute immediately"); cancellation.Cancel(); }
            if(mode=="cancel-flight") { await Bounded(server.Gates[0].Arrived.Task); cancellation.Cancel(); await Task.Delay(60); Check(!operation.IsCompleted,"legacy loop token does not cancel in-flight API call"); server.Gates[0].Continue.SetResult(true); }
            if(reportFailure || reportOverwrite)
            {
                Gate gate=server.Gates[replies.Count-1]; await Bounded(gate.Arrived.Task); DateTime clock=DateTime.Now;
                for(int second=0;second<=30;second++)
                {
                    string path=Path.GetFullPath(Path.Combine(root,"OptimizationReport_"+clock.AddSeconds(second).ToString("yyyyMMdd_HHmmss")+".md"));
                    Check(path.StartsWith(root,StringComparison.OrdinalIgnoreCase),"report collision fixtures stay under owned root");
                    if(reportFixtures.Add(path)) { if(reportFailure) Directory.CreateDirectory(path); else File.WriteAllText(path,"fixture pre-existing report sentinel"); }
                }
                gate.Continue.SetResult(true);
            }
            Exception failure=null; try { await Bounded(operation); } catch(Exception ex) { failure=ex; }
            await Bounded(transport);
            Check(server.Requests.Count==replies.Count,"exact baseline/candidate/validation/selection/final request count");
            Check(promptBefore==JsonConvert.SerializeObject(form.Prompt) && settingsBefore==JsonConvert.SerializeObject(form.Settings),"loop leaves source prompt/settings unchanged");
            Check(form.Controls.Values.All(control=>!control.IsHandleCreated),"no control creates a native handle");
            string report=null,final=(string)form.Get("_finalRecommendedPrompt"),feedback=form.Text("txtRecommendationReport").Text;
            if(reportFailure)
            {
                Check(failure is UnauthorizedAccessException,"directory collision preserves actual report write failure");
                string path=Path.GetFullPath((string)form.Get("_reportFilePath"));
                Check(reportFixtures.Contains(path) && Directory.Exists(path) && !File.Exists(path),"report path is assigned before failed write and no report file exists");
                Check(final=="selected {text}" && form.Text("txtRecommendedPrompt").Text==final && form.Text("txtRecommendationResult").Text.Contains("final trial 1"),"final recommendation/result fields precede write failure");
                Check(form.Controls["btnApply"].Enabled && form.Controls["btnViewReport"].Enabled,"legacy apply/view state remains enabled before write refusal");
            }
            else if(canceled || mode=="zero")
            {
                Check(canceled?failure is OperationCanceledException:failure is ArgumentOutOfRangeException,"legacy cancellation/empty-candidate failure stays visible");
                if(canceled) Check(((OperationCanceledException)failure).CancellationToken==cancellation.Token,"loop cancellation preserves original token");
                Check(form.Get("_reportFilePath")==null && Directory.GetFiles(root,"OptimizationReport_*.md").Length==0 && !form.Controls["btnApply"].Enabled,"failed/canceled core writes no success report or apply state");
            }
            else
            {
                if(failure!=null) throw failure;
                string selected=mode=="malformed"?"not-json candidate":mode=="null-best"?"":"selected {text}";
                Check(final==selected && form.Text("txtRecommendedPrompt").Text==selected,"final recommendation and actual text control match");
                Check(form.Controls["btnApply"].Enabled && form.Controls["btnViewReport"].Enabled,"success enables both existing actions");
                Check(form.Text("txtRecommendationResult").Text==(string)form.Get("_finalRecommendationResult") && form.Text("txtRecommendationResult").Text.Contains("final trial 1"),"final validation output drives actual result field");
                string path=Path.GetFullPath((string)form.Get("_reportFilePath")); Check(path.StartsWith(root,StringComparison.OrdinalIgnoreCase) && Regex.IsMatch(Path.GetFileName(path),@"^OptimizationReport_[0-9]{8}_[0-9]{6}\.md$"),"report path stays in GUID fixture with legacy filename format");
                Check(Path.GetFileName(path).StartsWith("OptimizationReport_"+began.ToString("yyyyMMdd_"),StringComparison.Ordinal) || Path.GetFileName(path).StartsWith("OptimizationReport_"+DateTime.Now.ToString("yyyyMMdd_"),StringComparison.Ordinal),"filename date preserves current culture/calendar");
                byte[] bytes=File.ReadAllBytes(path); Check(bytes.Take(3).SequenceEqual(new byte[]{239,187,191}),"automatic report preserves UTF8 BOM"); report=File.ReadAllText(path);
                if(reportOverwrite)
                {
                    Check(reportFixtures.Contains(path) && !report.Contains("fixture pre-existing report sentinel"),"legacy report filename overwrites existing file");
                    Check(reportFixtures.Where(other=>other!=path).All(other=>File.ReadAllText(other)=="fixture pre-existing report sentinel"),"other report collision files remain unchanged");
                }
                var timestamp=Regex.Match(report,@"(?m)^실행 일시: ([^\r\n]+)"); DateTime generated;
                Check(timestamp.Success && DateTime.TryParse(timestamp.Groups[1].Value,out generated) && generated>=began.AddSeconds(-2) && generated<=DateTime.Now.AddSeconds(2),"actual report clock is verified before normalization");
                report=Regex.Replace(report,@"(?m)^실행 일시: [^\r\n]+","실행 일시: <clock>");
                Check(report.Contains("[전체 메시지 송수신 기록]") && report.Contains("--- [Optimizer Request Loop 1] ---") && report.Contains(selected),"automatic report contains actual request logs and final selection");
                Check(feedback==(mode=="malformed"?"파싱 실패로 인한 폴백 후보 선정.":mode=="null-best"?"이전 루프의 AI 평가 피드백: ":"이전 루프의 AI 평가 피드백: fixture reason"),"legacy selection/fallback feedback exact");
            }
            if(!canceled && mode!="zero")
            {
                Check(User(server.Requests[0])=="original {text} 한글\n\n[사용자 입력 텍스트]:\ninput A\nfixture","baseline preserves literal placeholder and separate raw input");
                var candidate=JObject.Parse((string)server.Requests[1]["body"]); Check(candidate["temperature"].Value<double>()==0.7 && candidate["tools"]==null,"candidate request temperature/tools unchanged");
                string expectedArguments=mode=="nulls"?"없음":mode=="empty"?"":" arg-one , arg-two";
                if(mode!="http-error") Check(User(server.Requests[1]).Contains("부가 매개변수("+expectedArguments+")"),"nullable/raw argument policy preserved");
            }
            if(mode=="live")
            {
                Check(User(server.Requests[1]).Contains("original B {text}") && User(server.Requests[1]).Contains("ideal B"),"candidate context reads live fields after baseline response");
                Check(User(server.Requests[2]).EndsWith("input B") && User(server.Requests[3]).EndsWith("input B") && User(server.Requests[4]).EndsWith("input C"),"input is fixed per validation call and reread for next candidate");
                Check(User(server.Requests[6]).Contains("ideal C") && User(server.Requests[7]).EndsWith("input C"),"selection/final validation reread latest fields");
            }
            var capture=new JObject { ["case"]=mode,["culture"]=culture,["requests"]=server.Requests,["final"]=final==null?JValue.CreateNull():new JValue(final),["result"]=form.Text("txtRecommendationResult").Text,["feedback"]=feedback,["report"]=report==null?JValue.CreateNull():new JValue(report),["failure"]=failure==null?JValue.CreateNull():new JValue(failure.GetType().Name) };
            if(reportFailure || reportOverwrite) { capture["path_assigned"]=form.Get("_reportFilePath")!=null; capture["file_exists"]=File.Exists((string)form.Get("_reportFilePath")); capture["apply_enabled"]=form.Controls["btnApply"].Enabled; capture["view_enabled"]=form.Controls["btnViewReport"].Enabled; }
            Captures.Add(capture);
            foreach(string path in reportFixtures) { if(Directory.Exists(path)) Directory.Delete(path,false); else if(File.Exists(path)) File.Delete(path); }
        }
    }
    private static async Task<string> DrainLog()
    {
        string sentinel="optimizer-fixture-barrier-"+Guid.NewGuid().ToString("N");
        LoggingService.AppendToLog(sentinel);
        DateTime deadline=DateTime.UtcNow.AddSeconds(5);
        while(DateTime.UtcNow<deadline)
        {
            try
            {
                using(var stream=new FileStream(SettingsService.LogFilePath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))
                using(var reader=new StreamReader(stream)) { string text=reader.ReadToEnd(); if(text.Contains(sentinel)) return text; }
            }
            catch(IOException) { }
            await Task.Delay(10);
        }
        throw new TimeoutException("actual logger did not reach fixture FIFO barrier");
    }
    private static int Titles(string log,string title) => Regex.Matches(log,Regex.Escape("[ "+title+" ]")).Count;
    private static async Task ResponseCase(string name,string culture,string content,string[] candidates,string selection,string expectedPrompt,string expectedFeedback,int candidateErrors,int selectionErrors,bool emptyFailure=false)
    {
        CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo(culture);
        string beforeLog=await DrainLog();
        using(var server=new Server())
        using(var form=new DataForm(server.Endpoint,1,"response"))
        {
            var replies=new List<Reply>{new Reply("exec","baseline output"),new Reply("optimizer",content)};
            foreach(string candidate in candidates) replies.Add(new Reply("exec","candidate response"));
            replies.Add(new Reply("optimizer",selection));
            if(!emptyFailure) replies.Add(new Reply("exec","final response"));
            string promptBefore=JsonConvert.SerializeObject(form.Prompt),settingsBefore=JsonConvert.SerializeObject(form.Settings);
            Task transport=server.Serve(replies,form),operation=form.Run(CancellationToken.None);
            Exception failure=null; try { await Bounded(operation); } catch(Exception ex) { failure=ex; }
            await Bounded(transport);
            Check(server.Requests.Count==replies.Count,"response case exact request count: "+name);
            for(int index=0;index<candidates.Length;index++)
                Check(User(server.Requests[index+2])==(candidates[index]??"")+"\n\n[사용자 입력 텍스트]:\ninput A\nfixture","raw candidate conversion reaches actual validation HTTP: "+name+"/"+index);
            Check(User(server.Requests[candidates.Length+2]).Contains("다음은 "+candidates.Length+"개의 프롬프트 후보"),"selection receives exact interpreted candidate count: "+name);
            string report=null;
            if(emptyFailure)
            {
                Check(failure is ArgumentOutOfRangeException,"empty fallback retains visible indexing failure: "+name);
                Check(form.Get("_reportFilePath")==null && !form.Controls["btnApply"].Enabled,"empty failure has no report/apply success: "+name);
            }
            else
            {
                if(failure!=null) throw new Exception("response case "+name,failure);
                Check((string)form.Get("_finalRecommendedPrompt")==expectedPrompt && form.Text("txtRecommendedPrompt").Text==(expectedPrompt??""),"selected raw value and TextBox null handling: "+name);
                Check(form.Text("txtRecommendationReport").Text==expectedFeedback,"selected reasoning/fallback feedback: "+name+"; actual="+form.Text("txtRecommendationReport").Text);
                Check(User(server.Requests.Last())==(expectedPrompt??"")+"\n\n[사용자 입력 텍스트]:\ninput A\nfixture","final validation uses interpreted selection: "+name);
                Check(form.Controls["btnApply"].Enabled && form.Controls["btnViewReport"].Enabled && form.Text("txtRecommendationResult").Text.Contains("final response"),"response success exposes final actual controls: "+name);
                string path=(string)form.Get("_reportFilePath"); byte[] bytes=File.ReadAllBytes(path);
                Check(bytes.Take(3).SequenceEqual(new byte[]{239,187,191}),"response report retains BOM: "+name);
                report=File.ReadAllText(path); var timestamp=Regex.Match(report,@"(?m)^실행 일시: ([^\r\n]+)"); DateTime generated;
                Check(timestamp.Success && DateTime.TryParse(timestamp.Groups[1].Value,out generated) && Math.Abs((DateTime.Now-generated).TotalSeconds)<10,"response report clock checked before normalization: "+name);
                Check(report.Contains(expectedFeedback) && report.Contains("선정된 프롬프트:\n"+expectedPrompt),"actual report retains interpreted selection/feedback: "+name);
                report=Regex.Replace(report,@"(?m)^실행 일시: [^\r\n]+","실행 일시: <clock>");
                File.Delete(path);
            }
            Check(promptBefore==JsonConvert.SerializeObject(form.Prompt) && settingsBefore==JsonConvert.SerializeObject(form.Settings),"response source settings/prompt immutable: "+name);
            Check(form.Controls.Values.All(control=>!control.IsHandleCreated),"response fixture creates no native handles: "+name);
            string afterLog=await DrainLog();
            Check(Titles(afterLog,"Optimizer Parse Error")-Titles(beforeLog,"Optimizer Parse Error")==candidateErrors,"actual candidate parse diagnostic count: "+name);
            Check(Titles(afterLog,"Best Prompt Parse Error")-Titles(beforeLog,"Best Prompt Parse Error")==selectionErrors,"actual selection parse diagnostic count: "+name);
            Captures.Add(new JObject { ["case"]="response-"+name,["culture"]=culture,["requests"]=server.Requests,["final"]=expectedPrompt==null?JValue.CreateNull():new JValue((string)form.Get("_finalRecommendedPrompt")),["feedback"]=form.Text("txtRecommendationReport").Text,["report"]=report==null?JValue.CreateNull():new JValue(report),["failure"]=failure==null?JValue.CreateNull():new JValue(failure.GetType().Name),["candidate_errors"]=candidateErrors,["selection_errors"]=selectionErrors });
        }
    }
    private static async Task CarryOverCase(bool firstMalformed)
    {
        CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo("en-US");
        using(var server=new Server())
        using(var form=new DataForm(server.Endpoint,1,"response"))
        {
            form.Number("numLoopCount").Value=3;
            var replies=new List<Reply>{new Reply("exec","baseline output")};
            for(int loop=1;loop<=3;loop++)
            {
                replies.Add(new Reply("optimizer","{\"prompts\":[\"candidate-"+loop+"\"]}"));
                replies.Add(new Reply("exec","candidate output "+loop));
                replies.Add(new Reply("optimizer",loop==(firstMalformed?1:2)?"not-json selection":"{\"best_prompt\":\"selected-"+loop+"\",\"reasoning\":\"reason-"+loop+"\"}"));
            }
            replies.Add(new Reply("exec","final output"));
            string promptBefore=JsonConvert.SerializeObject(form.Prompt),settingsBefore=JsonConvert.SerializeObject(form.Settings);
            Task transport=server.Serve(replies,form); await Bounded(form.Run(CancellationToken.None)); await Bounded(transport);
            string marker="선택된 프롬프트입니다. 이전 후보군 중 평가 결과에 기반합니다.";
            Check(User(server.Requests[1]).Contains("baseline output") && !User(server.Requests[1]).Contains(marker),"first candidate uses baseline result");
            if(firstMalformed)
            {
                Check(User(server.Requests[4]).Contains("candidate-1") && User(server.Requests[4]).Contains("baseline output") && !User(server.Requests[4]).Contains(marker) && User(server.Requests[4]).Contains("파싱 실패로 인한 폴백 후보 선정."),"first malformed selection preserves baseline result into next loop");
                Check(User(server.Requests[7]).Contains("selected-2") && User(server.Requests[7]).Contains(marker) && User(server.Requests[7]).Contains("이전 루프의 AI 평가 피드백: reason-2"),"valid second selection recovers state after initial fallback");
            }
            else
            {
                Check(User(server.Requests[4]).Contains("selected-1") && User(server.Requests[4]).Contains(marker) && User(server.Requests[4]).Contains("이전 루프의 AI 평가 피드백: reason-1"),"second candidate sees successful selection state");
                Check(User(server.Requests[7]).Contains("candidate-2") && User(server.Requests[7]).Contains(marker) && User(server.Requests[7]).Contains("파싱 실패로 인한 폴백 후보 선정."),"malformed selection retains previous result but replaces prompt/feedback before next loop");
            }
            Check((string)form.Get("_finalRecommendedPrompt")=="selected-3" && form.Text("txtRecommendationReport").Text=="이전 루프의 AI 평가 피드백: reason-3","next valid selection recovers after malformed selection");
            Check(form.Controls.Values.All(control=>!control.IsHandleCreated),"carry-over creates no native handles");
            Check(promptBefore==JsonConvert.SerializeObject(form.Prompt) && settingsBefore==JsonConvert.SerializeObject(form.Settings),"carry-over source settings/prompt immutable");
            string path=(string)form.Get("_reportFilePath"),report=File.ReadAllText(path); var timestamp=Regex.Match(report,@"(?m)^실행 일시: ([^\r\n]+)"); DateTime generated;
            Check(timestamp.Success && DateTime.TryParse(timestamp.Groups[1].Value,out generated) && Math.Abs((DateTime.Now-generated).TotalSeconds)<10,"carry-over report clock checked before normalization");
            report=Regex.Replace(report,@"(?m)^실행 일시: [^\r\n]+","실행 일시: <clock>"); File.Delete(path);
            Captures.Add(new JObject { ["case"]="response-carry-over-"+firstMalformed,["requests"]=server.Requests,["final"]=(string)form.Get("_finalRecommendedPrompt"),["feedback"]=form.Text("txtRecommendationReport").Text,["report"]=report });
        }
    }
    private static async Task Cases()
    {
        await Case("success","en-US",2); await Case("success","fr-FR",2); await Case("live","en-US",2);
        foreach(string mode in new[]{"nulls","empty","malformed","http-error","null-best","zero","cancel-pre","cancel-delay","cancel-flight"}) await Case(mode,"en-US",1);
        await Case("success","en-US",2);
        using(var hash=SHA256.Create()) Console.WriteLine("Original 13-case optimization SHA256="+BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(Captures.ToString(Formatting.None)))).Replace("-","").ToLowerInvariant());
        await Case("report-failure","en-US",1); await Case("report-overwrite","en-US",1); await Case("success","th-TH",1);
        using(var hash=SHA256.Create()) Console.WriteLine("Original 16-case optimization SHA256="+BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(Captures.ToString(Formatting.None)))).Replace("-","").ToLowerInvariant());
        string feedback="이전 루프의 AI 평가 피드백: ",fallback="파싱 실패로 인한 폴백 후보 선정.";
        await ResponseCase("mixed","en-US","{\"prompts\":[null,17,true,1.25,{\"x\":1},[\"x\"],\"  raw {text} \\r\\n\"]}",new[]{"","17","True","1.25","{\r\n  \"x\": 1\r\n}","[\r\n  \"x\"\r\n]","  raw {text} \r\n"},"{}","",feedback,0,0);
        await ResponseCase("missing-prompts","en-US","{}",new string[0],"{\"best_prompt\":\"external\"}","external",feedback,0,0);
        await ResponseCase("null-prompts","en-US","{\"prompts\":null}",new string[0],"{\"best_prompt\":null}","",feedback,0,0);
        await ResponseCase("scalar-prompts","en-US","{\"prompts\":17}",new string[0],"{\"best_prompt\":\"external\"}","external",feedback,0,0);
        await ResponseCase("array-root","en-US","[]",new[]{"[]"},"[]","[]",fallback,1,1);
        await ResponseCase("null-root","en-US","null",new[]{"null"},"null","null",fallback,1,1);
        await ResponseCase("null-content","en-US",null,new string[]{null},"{}",null,feedback,1,0);
        await ResponseCase("empty-content","en-US","",new[]{""},null,"",fallback,1,1);
        await ResponseCase("missing-best","en-US","{\"prompts\":[\"first\",\"second\"]}",new[]{"first","second"},"{\"reasoning\":\"fallback reason\"}","first",feedback+"fallback reason",0,0);
        await ResponseCase("structured-best","en-US","{\"prompts\":[\"candidate\"]}",new[]{"candidate"},"{\"best_prompt\":{\"x\":1},\"reasoning\":[\"why\"]}","{\r\n  \"x\": 1\r\n}",feedback+"[\r\n  \"why\"\r\n]",0,0);
        await ResponseCase("numeric-best","fr-FR","{\"prompts\":[\"candidate\"]}",new[]{"candidate"},"{\"best_prompt\":17,\"reasoning\":true}","17",feedback+"True",0,0);
        foreach(string culture in new[]{"en-US","fr-FR"})
        {
            string date=culture=="en-US"?"1/2/2024 3:04:05 AM":"02/01/2024 03:04:05";
            await ResponseCase("date",culture,"{\"prompts\":[\"2024-01-02T03:04:05\"]}",new[]{date},"{\"best_prompt\":\"2024-01-02T03:04:05\",\"reasoning\":\"2024-01-02T03:04:05\"}",date,feedback+date,0,0);
        }
        await ResponseCase("empty-missing-best","en-US","{\"prompts\":[]}",new string[0],"{}",null,"",0,1,true);
        await CarryOverCase(false); await CarryOverCase(true);
    }
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify(); root=Path.GetFullPath(args[0]).TrimEnd('\\')+"\\"; string sandbox=Path.GetFullPath(args[1]).TrimEnd('\\')+"\\";
            Check(root.StartsWith(sandbox,StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("optimization-loop-") && string.Equals(root,AppDomain.CurrentDomain.BaseDirectory,StringComparison.OrdinalIgnoreCase),"all reports, settings and guides stay in verified GUID root");
            string path=Path.Combine(root,"default_settings.local.json"); var defaults=JObject.Parse(File.ReadAllText(path)); defaults["bootstrap_webhub_url"]=""; defaults["server_settings"]["prompt_hub_url"]=""; File.WriteAllText(path,defaults.ToString());
            SettingsService.Instance.SaveServerSettings(new ServerSettings { LogPayloads=true,PromptHubUrl="",ApiKey=null,OcrApiKey=null }); SettingsService.Instance.SaveTools(new List<ToolItem>());
            File.WriteAllText(Path.Combine(root,"PromptGuide.md"),"# fixture guide\nmanual"); File.WriteAllText(Path.Combine(root,"ToolGuide.md"),"fixture tools");
            WindowsFormsSynchronizationContext.AutoInstall=false;
            LoggingService.StartLogger(); try { using(var context=new FixtureContext()) context.Run(Cases); } finally { LoggingService.StopLogger(); }
            using(var hash=SHA256.Create()) Console.WriteLine("Optimization loop SHA256="+BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(Captures.ToString(Formatting.None)))).Replace("-","").ToLowerInvariant());
            Console.WriteLine("Optimization loop passed: "+checks+" actual HTTP/control/report/cancellation checks; "+Captures.Count+" cases; fixture-only reports/data, no real model/scripts/window/clipboard or constructor.");
            return 0;
        }
        catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
