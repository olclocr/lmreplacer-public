using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using LMReplacer;
using Newtonsoft.Json.Linq;

internal static class PromptExecutionSessionHarness
{
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Assembly App = typeof(ServerSettings).Assembly;
    private static int checks;
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }
    private static object New(string type) => Activator.CreateInstance(App.GetType("LMReplacer." + type), true);
    private static object Reason(string name) => Enum.Parse(App.GetType("LMReplacer.PromptExecutionCancellationReason"), name);
    private static object Call(object target, string method, params object[] args)
    {
        try { return target.GetType().GetMethod(method, All).Invoke(target, args); }
        catch (TargetInvocationException ex) { throw ex.InnerException; }
    }
    private static object Property(object target, string name) => target.GetType().GetProperty(name, All).GetValue(target);
    private static CancellationToken Token(object session) => (CancellationToken)Property(session, "CancellationToken");
    private static void State(object session, string state, string reason)
    {
        Check(Property(session,"State").ToString() == state && Property(session,"CancellationReason").ToString() == reason, "session state/reason: " + state + "/" + reason);
        Check((bool)Property(session,"IsActive") == (state == "Active") && (bool)Property(session,"IsCanceled") == (state == "Canceled"), "session flags match state");
        Check(Token(session).CanBeCanceled && Token(session).IsCancellationRequested == (state == "Canceled"), "session token state");
        try { Call(session,"ThrowIfCancellationRequested"); Check(state != "Canceled", "canceled session must throw"); }
        catch (OperationCanceledException ex) { Check(state == "Canceled" && ex.CancellationToken == Token(session), "session throws with original cancellation token"); }
    }
    private static void Bounded(Action action)
    {
        var task = Task.Run(action);
        if (!task.Wait(TimeSpan.FromSeconds(4))) throw new TimeoutException("session/reentrant fixture exceeded bound");
        task.GetAwaiter().GetResult(); checks++;
    }
    private static string Log()
    {
        if (!File.Exists(SettingsService.LogFilePath)) return "";
        using (var file = new FileStream(SettingsService.LogFilePath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(file)) return reader.ReadToEnd();
    }
    private static void Matrix()
    {
        string[] states = { "Active", "Committing", "Completed", "Canceled" };
        foreach (string initial in states)
        foreach (string operation in new[] { "BeginCommit", "Cancel", "ForceCancel", "Complete" })
        {
            object session = New("PromptExecutionSession");
            if (initial == "Committing") Call(session,"BeginCommit");
            else if (initial == "Completed") Call(session,"Complete");
            else if (initial == "Canceled") Call(session,"Cancel",Reason("Superseded"));
            string expected = initial;
            string reason = initial == "Canceled" ? "Superseded" : "None";
            bool accepted = initial == "Active" || initial == "Committing" && operation != "Cancel";
            object result = operation == "Cancel" || operation == "ForceCancel" ? Call(session,operation,Reason("PopupClosed")) : Call(session,operation);
            if (operation == "BeginCommit") { Check((bool)result == accepted, "commit transition/idempotence"); if (accepted) expected = "Committing"; }
            else if (operation == "Complete") { if (initial == "Active" || initial == "Committing") expected = "Completed"; }
            else { Check((bool)result == accepted, "cancel/force transition gate"); if (accepted) { expected = "Canceled"; reason = "PopupClosed"; } }
            State(session,expected,reason);
        }
        foreach (string reason in new[] { "None","Superseded","PopupClosed","ApplicationShutdown","MainPanelClosed" })
        {
            object session=New("PromptExecutionSession"); Check((bool)Call(session,"Cancel",Reason(reason)), "declared cancellation reason accepted");
            State(session,"Canceled",reason);
            Check(!(bool)Call(session,"ForceCancel",Reason("ApplicationShutdown")), "repeat force cancel preserves first reason");
            State(session,"Canceled",reason);
        }
        object first=New("PromptExecutionSession"), second=New("PromptExecutionSession");
        Check((Guid)Property(first,"Id") != Guid.Empty && !Property(first,"Id").Equals(Property(second,"Id")), "fresh nonempty session IDs");
    }
    private static void CallbackFailure()
    {
        object session=New("PromptExecutionSession"); int callbacks=0; bool observed=false;
        string marker="fixture callback error "+Guid.NewGuid().ToString("N");
        using (Token(session).Register(() => { callbacks++; observed=Property(session,"State").ToString()=="Canceled" && Property(session,"CancellationReason").ToString()=="PopupClosed" && Token(session).IsCancellationRequested; }))
        using (Token(session).Register(() => { callbacks++; throw new InvalidOperationException(marker); }))
        {
            Check((bool)Call(session,"Cancel",Reason("PopupClosed")), "callback exception does not escape cancellation boundary");
            Check(callbacks==2 && observed, "all callbacks run with finalized reason/state/token");
            Check(!(bool)Call(session,"Cancel",Reason("Superseded")) && callbacks==2, "repeat cancel never invokes callbacks twice");
            DateTime deadline=DateTime.UtcNow.AddSeconds(4);
            while (!(Log().Contains(marker) && Log().Contains("Prompt Execution Cancellation Callback Error")))
            { if (DateTime.UtcNow>=deadline) throw new TimeoutException("actual callback failure log not observed"); Thread.Sleep(10); }
            checks++;
        }
    }
    private static void Managers()
    {
        object manager=New("PromptExecutionSessionManager");
        Check(!(bool)Call(manager,"IsCurrent",new object[] { null }), "null session is not current"); Call(manager,"Complete",new object[] { null });
        object first=Call(manager,"Begin"), next=Call(manager,"Begin");
        State(first,"Canceled","Superseded"); State(next,"Active","None");
        Call(manager,"Complete",first); Check((bool)Call(manager,"IsCurrent",next), "stale completion preserves newer current session");
        object foreign=New("PromptExecutionSession"); Call(manager,"Complete",foreign); State(foreign,"Completed","None");
        Check((bool)Call(manager,"IsCurrent",next), "completion of unregistered session preserves current identity");
        Call(manager,"Begin"); State(next,"Canceled","Superseded");
        first=Call(manager,"Begin"); Call(first,"BeginCommit"); next=Call(manager,"Begin");
        State(first,"Committing","None"); Check((bool)Call(manager,"IsCurrent",next), "supersession does not cancel committing predecessor");
        Call(manager,"ForceCancelAll",Reason("ApplicationShutdown"));
        State(first,"Canceled","ApplicationShutdown"); State(next,"Canceled","ApplicationShutdown");
        Check(!(bool)Call(manager,"IsCurrent",next), "shutdown clears current identity");
        object after=Call(manager,"Begin"); State(after,"Canceled","ApplicationShutdown");
        Check(!(bool)Call(manager,"IsCurrent",after), "post-shutdown begin returns canceled unregistered session");
        Call(manager,"ForceCancelAll",Reason("MainPanelClosed")); after=Call(manager,"Begin"); State(after,"Canceled","MainPanelClosed");
    }
    private static void ReentrancyAndRaces()
    {
        Bounded(() => {
            object manager=New("PromptExecutionSessionManager"), first=Call(manager,"Begin"), reentered=null;
            bool completedInsideCallback=false;
            using (Token(first).Register(() => {
                var other=Task.Run(()=>Call(manager,"Begin"));
                completedInsideCallback=other.Wait(TimeSpan.FromSeconds(1));
                if(completedInsideCallback) reentered=other.GetAwaiter().GetResult();
            }))
            {
                object second=Call(manager,"Begin");
                Check(completedInsideCallback && reentered!=null && (bool)Call(manager,"IsCurrent",reentered), "callback can cross-thread reenter Begin before callback returns");
                State(second,"Canceled","Superseded"); State(reentered,"Active","None");
            }
            Call(manager,"ForceCancelAll",Reason("ApplicationShutdown"));
        });
        Bounded(() => {
            object manager=New("PromptExecutionSessionManager"), first=Call(manager,"Begin"), reentered=null;
            bool completedInsideCallback=false;
            using(Token(first).Register(()=>{
                var other=Task.Run(()=>Call(manager,"Begin"));
                completedInsideCallback=other.Wait(TimeSpan.FromSeconds(1));
                if(completedInsideCallback) reentered=other.GetAwaiter().GetResult();
            })) Call(manager,"ForceCancelAll",Reason("ApplicationShutdown"));
            Check(completedInsideCallback && reentered!=null, "shutdown callbacks do not hold manager lock across external callback work");
            State(reentered,"Canceled","ApplicationShutdown");
            Check(!(bool)Call(manager,"IsCurrent",reentered), "reentrant shutdown begin remains unregistered");
        });
        for(int round=0;round<6;round++)
        {
            object manager=New("PromptExecutionSessionManager"); var sessions=new ConcurrentBag<object>();
            Bounded(() => Parallel.For(0,24,index => sessions.Add(Call(manager,"Begin"))));
            Check(sessions.Select(session => (Guid)Property(session,"Id")).Distinct().Count()==24, "concurrent begins have distinct identities");
            object current=sessions.Single(session => (bool)Call(manager,"IsCurrent",session));
            State(current,"Active","None");
            Check(sessions.Where(session=>!ReferenceEquals(session,current)).All(session=>Property(session,"State").ToString()=="Canceled" && Property(session,"CancellationReason").ToString()=="Superseded" && Token(session).IsCancellationRequested), "all superseded concurrent sessions canceled");
            Call(manager,"ForceCancelAll",Reason("ApplicationShutdown")); State(current,"Canceled","ApplicationShutdown");
        }
        for(int round=0;round<32;round++)
        {
            object session=New("PromptExecutionSession"); bool commit=false,cancel=false;
            Bounded(() => Parallel.Invoke(()=>commit=(bool)Call(session,"BeginCommit"),()=>cancel=(bool)Call(session,"Cancel",Reason("Superseded"))));
            Check(commit!=cancel, "commit versus ordinary cancellation has one winner");
            State(session,commit?"Committing":"Canceled",commit?"None":"Superseded");
        }
    }
    private static void FormGate()
    {
        // This method reads only the actual session; no form constructor/window/native state is used.
        var form=(Form1)FormatterServices.GetUninitializedObject(typeof(Form1));
        Call(form,"BeginPromptExecutionCommitOrThrow",new object[]{null}); checks++;
        object session=New("PromptExecutionSession"); Call(form,"BeginPromptExecutionCommitOrThrow",session); State(session,"Committing","None");
        Call(form,"BeginPromptExecutionCommitOrThrow",session); State(session,"Committing","None");
        Call(session,"ForceCancel",Reason("ApplicationShutdown"));
        try { Call(form,"BeginPromptExecutionCommitOrThrow",session); throw new Exception("canceled commit accepted"); }
        catch(OperationCanceledException ex) { Check(ex.CancellationToken==Token(session), "form gate preserves canceled token"); }
        session=New("PromptExecutionSession"); Call(session,"Complete");
        try { Call(form,"BeginPromptExecutionCommitOrThrow",session); throw new Exception("completed commit accepted"); }
        catch(OperationCanceledException ex) { Check(ex.Message=="Prompt execution session "+Property(session,"Id")+" is no longer active." && ex.CancellationToken==CancellationToken.None, "completed form gate retains exact legacy exception"); }
    }
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify();
            string root=Path.GetFullPath(args[0]).TrimEnd('\\')+"\\", sandbox=Path.GetFullPath(args[1]).TrimEnd('\\')+"\\";
            Check(root.StartsWith(sandbox,StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("prompt-session-") && string.Equals(root,AppDomain.CurrentDomain.BaseDirectory,StringComparison.OrdinalIgnoreCase), "GUID-owned session fixture root");
            var path=Path.Combine(root,"default_settings.local.json"); var defaults=JObject.Parse(File.ReadAllText(path)); defaults["bootstrap_webhub_url"]=""; defaults["server_settings"]["prompt_hub_url"]=""; File.WriteAllText(path,defaults.ToString());
            Check(Path.GetFullPath(SettingsService.LogFilePath).StartsWith(root,StringComparison.OrdinalIgnoreCase), "actual logger stays fixture-owned");
            SettingsService.Instance.SaveServerSettings(new ServerSettings { LogPayloads=true,PromptHubUrl="",ApiKey=null,OcrApiKey=null });
            LoggingService.StartLogger();
            try { Matrix(); CallbackFailure(); Managers(); ReentrancyAndRaces(); FormGate(); }
            finally { LoggingService.StopLogger(); }
            Console.WriteLine("Prompt execution sessions passed: "+checks+" actual state/token/concurrency/logger/form-gate checks; no windows, clipboard or internal state mocks.");
            return 0;
        }
        catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
