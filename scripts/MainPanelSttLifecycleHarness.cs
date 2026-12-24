using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using LMReplacer;

internal static class MainPanelSttLifecycleHarness
{
    private static readonly Assembly App = typeof(MainPanelSettings).Assembly;
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static int checks;

    private static void Check(bool valid, string message)
    {
        if (!valid) throw new Exception(message);
        checks++;
    }

    private static object Call(object target, string method, params object[] args)
    {
        try { return target.GetType().GetMethod(method, All).Invoke(target, args); }
        catch (TargetInvocationException ex) { throw ex.InnerException; }
    }

    private static void Set(object target, string field, object value) => target.GetType().GetField(field, All).SetValue(target, value);
    private static object Field(object target, string field) => target.GetType().GetField(field, All).GetValue(target);
    private static object Property(object target, string property) => target.GetType().GetProperty(property, All).GetValue(target);
    private static object Value(string type, string value) => Enum.Parse(App.GetType("LMReplacer." + type), value);
    private static object New(string type, params object[] args) => Activator.CreateInstance(App.GetType("LMReplacer." + type), All, null, args, null);

    private static object Coordinator()
    {
        // Supply only the operation boundary: no forms, window APIs, microphone or socket are created.
        var coordinator = FormatterServices.GetUninitializedObject(App.GetType("LMReplacer.MainPanelCoordinator"));
        object sync = new object();
        Set(coordinator, "_userActionLock", sync);
        Set(coordinator, "_sttOperationController", New("MainPanelSttOperationController", sync));
        Set(coordinator, "_statusText", "Ready.");
        return coordinator;
    }

    private static object Reserve(object coordinator, string mode = "Assist", TaskCompletionSource<string> completion = null, bool allowDuringAction = false)
        => Call(coordinator, "TryReserveSttOperation", Value("MainPanelSttOperationMode", mode), completion, allowDuringAction);

    private static bool Transition(object coordinator, object operation, string state, string status, bool copyLog = false)
        => (bool)Call(coordinator, "TrySetSttOperationState", operation, Value("MainPanelState", state), status, copyLog);

    private static bool Complete(object coordinator, object operation, string status = "done", bool copyLog = false)
        => (bool)Call(coordinator, "CompleteSttOperation", operation, status, copyLog);

    private static void View(object coordinator, string button, bool canRun)
    {
        Check((string)Call(coordinator, "GetRecordButtonText") == button, "record button text: " + button);
        Check((bool)Property(coordinator, "CanRunMainPanelAction") == canRun, "action availability: " + canRun);
    }

    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify();
            string root = Path.GetFullPath(args[0]).TrimEnd('\\') + "\\";
            string sandbox = Path.GetFullPath(args[1]).TrimEnd('\\') + "\\";
            Check(root.StartsWith(sandbox, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("stt-lifecycle-"), "test-owned directory required");
            Check(string.Equals(root, AppDomain.CurrentDomain.BaseDirectory, StringComparison.OrdinalIgnoreCase), "assembly base directory is isolated");
            Check(Path.GetFullPath(SettingsService.AppFolderPath).StartsWith(root, StringComparison.OrdinalIgnoreCase), "settings/log writes stay isolated");
            EndpointPolicy();
            ActionResultPolicy();
            TransitionsAndCleanup();
            DeniedReservations();
            SpeechAndCancellation();
            StaleOperations();
            ConcurrentReservations();
            Console.WriteLine("Main Panel STT lifecycle passed: " + checks + " production-assembly checks.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static object ActionResult(string kind, params object[] arguments)
    {
        var owner = App.GetType("LMReplacer.MainPanelSttActionResult");
        try { return owner.GetMethod("Create" + kind, BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, arguments); }
        catch (TargetInvocationException ex) { throw ex.InnerException; }
    }

    private static void ResultFields(object result, bool attempted, bool succeeded, string prompt, string output, string notes, string status)
    {
        Check((bool)Property(result, "Attempted") == attempted, "STT result attempted flag");
        Check((bool)Property(result, "Succeeded") == succeeded, "STT result success flag");
        Check((string)Property(result, "PromptName") == prompt, "STT result prompt label");
        Check((string)Property(result, "OutputText") == output, "STT result exact output");
        Check((string)Property(result, "Notes") == notes, "STT result exact notes");
        Check((string)Property(result, "StatusText") == status, "STT result exact status");
    }

    private static void ActionResultPolicy()
    {
        object initial = ActionResult("Default");
        ResultFields(initial, false, true, "none", "", "", "");
        Check(!ReferenceEquals(initial, ActionResult("Default")), "default factory returns a fresh result");
        var transcripts = new[] {
            new string[] { null, "", "false" }, new[] { "", "", "false" },
            new[] { " \t", " \t", "false" }, new[] { "\r", "\r\n", "false" },
            new[] { "\n", "\r\n", "false" }, new[] { "\r\n", "\r\n", "false" },
            new[] { "\u00a0\u2028", "\u00a0\u2028", "false" },
            new[] { "\u200b", "\u200b", "true" }, new[] { "한글 🔑", "한글 🔑", "true" },
            new[] { " first\nsecond\rthird\r\nfourth ", " first\r\nsecond\r\nthird\r\nfourth ", "true" },
            new[] { "one\r\r\ntwo", "one\r\n\r\ntwo", "true" },
            new[] { "\0surrogate\ud800", "\0surrogate\ud800", "true" },
            new[] { new string('가', 10000), new string('가', 10000), "true" }
        };
        foreach (string[] transcript in transcripts)
        for (int round = 0; round < 2; round++)
        {
            bool hasTranscript = bool.Parse(transcript[2]);
            string message = hasTranscript ? "Speech transcript captured for prompt parameter." : "There was no speech transcript to process.";
            object result = ActionResult("SpeechParameter", transcript[0]);
            ResultFields(result, true, hasTranscript, "{speech}", transcript[1], message, message);
            Check(!ReferenceEquals(result, ActionResult("SpeechParameter", transcript[0])), "speech result is never reused across calls");
        }
        const string canceled = "Transcript postprocessing was canceled.";
        const string closed = "Transcript postprocessing was canceled because the main panel was closed.";
        ResultFields(ActionResult("Canceled", new object[] { null }), false, false, "none", "", closed, canceled);
        foreach (string reason in new[] { "None", "Superseded", "PopupClosed", "ApplicationShutdown", "MainPanelClosed" })
        {
            object operation = New("PromptExecutionSession");
            if (reason != "None") Call(operation, "Cancel", Value("PromptExecutionCancellationReason", reason));
            object stateBefore = Property(operation, "State");
            string note = reason == "ApplicationShutdown" ? "Transcript postprocessing was canceled because the application is shutting down." : closed;
            for (int round = 0; round < 2; round++)
            {
                object result = ActionResult("Canceled", operation);
                ResultFields(result, false, false, "none", "", note, canceled);
                Check(!ReferenceEquals(result, ActionResult("Canceled", operation)), "canceled result is fresh");
                Check(Property(operation, "State").Equals(stateBefore) && Property(operation, "CancellationReason").ToString() == reason, "result construction does not mutate operation lifecycle");
            }
        }
    }

    private static void EndpointPolicy()
    {
        var coordinator = Coordinator();
        var main = (Form1)FormatterServices.GetUninitializedObject(typeof(Form1));
        Set(coordinator, "_mainForm", main);
        string[][] cases = {
            new string[] { null, null, "ws://127.0.0.1:8011/ws/stt" },
            new[] { "", "https://api.example/v1", "wss://api.example:8011/ws/stt" },
            new[] { "http://hub.example:5000/path?q=x#fragment", "https://api.example/v1", "ws://hub.example:8011/ws/stt" },
            new[] { " https://hub.example/subpath ", "http://api.example/v1", "wss://hub.example:8011/ws/stt" },
            new[] { "not an absolute URL", "http://api.example:9000/v1", "ws://api.example:8011/ws/stt" },
            new[] { "https://", "bad URL", "ws://127.0.0.1:8011/ws/stt" },
            new[] { "ftp://files.example/data", "https://api.example", "ws://files.example:8011/ws/stt" },
            new[] { "wss://secure.example/path", "https://api.example", "ws://secure.example:8011/ws/stt" },
            new[] { "file:///c:/fixture", "https://api.example", "ws://:8011/ws/stt" },
            new[] { "https://fixture-user:fixture-token@hub.example:9443/path?query=1", "", "wss://hub.example:8011/ws/stt" },
            new[] { "http://127.0.0.1:5000", "", "ws://127.0.0.1:8011/ws/stt" },
            new[] { "https://[::1]:5000/path", "", "wss://[::1]:8011/ws/stt" },
            new[] { "HTTPS://HUB.EXAMPLE:5000", "", "wss://hub.example:8011/ws/stt" }
        };
        var originalCulture = Thread.CurrentThread.CurrentCulture;
        try
        {
            foreach (string culture in new[] { "en-US", "fr-FR", "tr-TR" })
            {
                Thread.CurrentThread.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo(culture);
                foreach (var fixture in cases)
                {
                    var server = new ServerSettings { PromptHubUrl = fixture[0], BaseUrl = fixture[1] };
                    Set(main, "_currentServerSettings", server);
                    foreach (string configured in new string[] { null, "", " \t" })
                    {
                        var stt = new SttSettings { WebSocketUrl = configured };
                        Set(coordinator, "_sttSettings", stt);
                        for (int round = 0; round < 2; round++)
                        {
                            string actual = (string)Call(coordinator, "ResolveEffectiveWebSocketUrl");
                            Check(actual == fixture[2], "STT endpoint automatic mapping: " + culture + "/" + fixture[0] + "; actual=" + actual);
                        }
                        Check(stt.WebSocketUrl == configured && server.PromptHubUrl == fixture[0] && server.BaseUrl == fixture[1], "endpoint resolution does not mutate settings");
                    }
                    foreach (string configured in new[] { " wss://explicit.example:9876/custom?q=x ", " malformed URL " })
                    {
                        Set(coordinator, "_sttSettings", new SttSettings { WebSocketUrl = configured });
                        Check((string)Call(coordinator, "ResolveEffectiveWebSocketUrl") == configured.Trim(), "explicit endpoint override is trimmed but not revalidated");
                    }
                }
            }
        }
        finally { Thread.CurrentThread.CurrentCulture = originalCulture; }
        Set(main, "_currentServerSettings", null); Set(coordinator, "_sttSettings", null);
        Check((string)Call(coordinator, "ResolveEffectiveWebSocketUrl") == "ws://127.0.0.1:8011/ws/stt", "missing server and STT settings preserve local fallback");
        Set(coordinator, "_sttSettings", Newtonsoft.Json.JsonConvert.DeserializeObject<SttSettings>("{}"));
        Check((string)Call(coordinator, "ResolveEffectiveWebSocketUrl") == "ws://127.0.0.1:8011/ws/stt", "old settings missing endpoint preserve automatic behavior");
        Set(coordinator, "_mainForm", null); Set(coordinator, "_sttSettings", new SttSettings { WebSocketUrl = " explicit " });
        Check((string)Call(coordinator, "ResolveEffectiveWebSocketUrl") == "explicit", "explicit override does not dereference absent host");
        Set(coordinator, "_sttSettings", null);
        try { Call(coordinator, "ResolveEffectiveWebSocketUrl"); throw new Exception("missing host was silently accepted"); }
        catch (NullReferenceException) { checks++; }
        Set(coordinator, "_mainForm", main);
        Check((string)Call(coordinator, "ResolveEffectiveWebSocketUrl") == "ws://127.0.0.1:8011/ws/stt", "endpoint resolution recovers when host restored");
    }

    private static void TransitionsAndCleanup()
    {
        var coordinator = Coordinator();
        View(coordinator, "Start STT", true);
        var operation = Reserve(coordinator);
        Check(operation != null && ReferenceEquals(Call(coordinator, "GetCurrentSttOperation"), operation), "reservation becomes current");
        View(coordinator, "...", false);
        Check(Reserve(coordinator) == null, "duplicate reservation rejected");
        Check(Transition(coordinator, operation, "Recording", "recording"), "current operation enters recording");
        View(coordinator, "Stop", false);
        Check((string)Field(coordinator, "_statusText") == "recording", "transition updates displayed status");
        Check((bool)Call(coordinator, "TryBeginSttFailure", operation), "first failure begins handling");
        Check(!(bool)Call(coordinator, "TryBeginSttFailure", operation), "repeated failure does not begin another handler");
        View(coordinator, "Wait", false);
        Check(Transition(coordinator, operation, "PostProcessing", "final", true), "current operation enters post processing");
        View(coordinator, "Wait", false);
        Check((bool)Field(coordinator, "_statusCopiesSessionLog"), "post-processing status retains log-copy policy");
        Set(coordinator, "_currentSessionId", "session");
        Set(coordinator, "_recordingStartedAt", new DateTime(2026, 1, 2));
        Set(coordinator, "_assistSessionContext", New("MainPanelExternalTargetContext", IntPtr.Zero, IntPtr.Zero));
        Set(coordinator, "_transcriptText", "retained transcript");
        Check(Complete(coordinator, operation, "finished"), "current completion accepted");
        View(coordinator, "Start STT", true);
        Check(Property(operation, "State").ToString() == "Completed", "operation session is completed");
        Check(Field(coordinator, "_currentSessionId") == null && Field(coordinator, "_recordingStartedAt") == null && Field(coordinator, "_assistSessionContext") == null, "session metadata cleared on completion");
        Check((string)Field(coordinator, "_transcriptText") == "retained transcript" && (string)Field(coordinator, "_statusText") == "finished", "completion retains transcript and shows final status");
        Check(!(bool)Field(coordinator, "_statusCopiesSessionLog"), "completion clears previous log-copy policy");
        Check(!Complete(coordinator, operation) && !Complete(coordinator, null), "repeated/null completion rejected");
        View(coordinator, "Start STT", true);
    }

    private static void DeniedReservations()
    {
        foreach (string flag in new[] { "_isClosing", "_isDisposed", "_isUserActionRunning" })
        {
            var coordinator = Coordinator();
            Set(coordinator, flag, true);
            Check(Reserve(coordinator) == null && Call(coordinator, "GetCurrentSttOperation") == null, "reservation denied while " + flag);
            Set(coordinator, flag, false);
            Check(Reserve(coordinator) != null, "reservation recovers after " + flag);
        }
        var duringAction = Coordinator();
        Set(duringAction, "_isUserActionRunning", true);
        Check(Reserve(duringAction, "SpeechParameter", new TaskCompletionSource<string>(), true) != null, "explicit speech capture during action is allowed");
    }

    private static void SpeechAndCancellation()
    {
        var coordinator = Coordinator();
        var completion = new TaskCompletionSource<string>();
        var operation = Reserve(coordinator, "SpeechParameter", completion);
        Check((bool)Call(coordinator, "IsSpeechParameterCaptureOperation", operation), "speech mode retained");
        Call(coordinator, "CompleteSpeechCapture", operation, "first\nsecond");
        Check(completion.Task.IsCompleted && completion.Task.Result == "first\r\nsecond", "speech completion normalizes line endings");
        Check(Complete(coordinator, operation), "speech operation completion accepted");
        Check(completion.Task.Result == "first\r\nsecond", "completion does not overwrite delivered speech");
        completion = new TaskCompletionSource<string>();
        operation = Reserve(coordinator, "SpeechParameter", completion);
        Check((bool)Call(operation, "Cancel", Value("PromptExecutionCancellationReason", "Superseded")), "operation cancellation accepted");
        Check(((CancellationToken)Property(operation, "CancellationToken")).IsCancellationRequested, "operation cancellation token is signaled");
        Check(Reserve(coordinator) == null, "canceled operation holds reservation until cleanup");
        Check(Complete(coordinator, operation, "canceled"), "canceled operation cleanup accepted");
        Check(completion.Task.IsCompleted && completion.Task.Result == "" && Property(operation, "State").ToString() == "Canceled", "canceled speech completes empty and keeps cancellation state");
        View(coordinator, "Start STT", true);
        var assist = Reserve(coordinator);
        Check(!(bool)Call(coordinator, "IsSpeechParameterCaptureOperation", assist), "new assist operation does not inherit speech mode");
        Check((bool)Call(coordinator, "TryBeginSttFailure", assist), "failure gate resets for a new operation");
        Check(Complete(coordinator, assist), "recovery operation completes");
    }

    private static void StaleOperations()
    {
        var coordinator = Coordinator();
        var old = Reserve(coordinator);
        Complete(coordinator, old);
        var current = Reserve(coordinator);
        Check(!Transition(coordinator, old, "Recording", "stale") && !Transition(coordinator, null, "Recording", "null"), "stale/null transition rejected");
        Check(!(bool)Call(coordinator, "TryBeginSttFailure", old), "stale failure rejected");
        Check(!Complete(coordinator, old, "stale done"), "stale completion rejected");
        Check(ReferenceEquals(Call(coordinator, "GetCurrentSttOperation"), current) && (string)Field(coordinator, "_statusText") == "done", "stale callbacks preserve current identity and status");
        View(coordinator, "...", false);
        Check(Complete(coordinator, current, "current done"), "current operation still completes after stale callbacks");
        View(coordinator, "Start STT", true);
    }

    private static void ConcurrentReservations()
    {
        for (int iteration = 0; iteration < 12; iteration++)
        {
            var coordinator = Coordinator();
            var accepted = new ConcurrentBag<object>();
            var attempts = Task.Run(() => Parallel.For(0, 32, index => {
                object operation = Reserve(coordinator);
                if (operation != null) accepted.Add(operation);
            }));
            Check(attempts.Wait(10000), "concurrent reservation attempts complete without deadlock");
            Check(accepted.Count == 1, "exactly one concurrent reservation accepted");
            var operation = accepted.Single();
            Check(ReferenceEquals(Call(coordinator, "GetCurrentSttOperation"), operation), "concurrent winner remains current");
            View(coordinator, "...", false);
            int failures = 0;
            Parallel.For(0, 32, index => {
                if ((bool)Call(coordinator, "TryBeginSttFailure", operation)) Interlocked.Increment(ref failures);
            });
            Check(failures == 1, "exactly one concurrent failure handler accepted");
            View(coordinator, "Wait", false);
            Check(Complete(coordinator, operation), "concurrent winner completes");
            View(coordinator, "Start STT", true);
        }
    }
}
