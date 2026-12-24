using System;
using System.Collections.Generic;
using System.Collections;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using LMReplacer;
using Newtonsoft.Json;

internal static class PinnedControlTextHarness
{
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Assembly App = typeof(PromptItem).Assembly;
    private static int checks;
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr w, IntPtr l);

    [DllImport("user32.dll")] private static extern IntPtr SetParent(IntPtr child, IntPtr parent);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr window, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    private static object Call(object target, string name, params object[] arguments)
    {
        try { return target.GetType().GetMethod(name, All).Invoke(target, arguments); }
        catch (TargetInvocationException ex) { throw ex.InnerException; }
    }
    private static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, All).GetValue(target);
    private static void Check(bool success, string message)
    {
        if (!success) throw new Exception(message);
        checks++;
    }
    private static object Await(Task task)
    {
        var timer = Stopwatch.StartNew();
        while (!task.IsCompleted)
        {
            if (timer.ElapsedMilliseconds > 15000) throw new TimeoutException("Harness operation exceeded its limit.");
            Application.DoEvents();
            Thread.Sleep(5);
        }
        task.GetAwaiter().GetResult();
        return task.GetType().GetProperty("Result")?.GetValue(task);
    }
    private static object Service(string method, params object[] args)
    {
        var type = App.GetType("LMReplacer.PinnedControlTextService");
        try { return Await((Task)type.GetMethod(method, All).Invoke(null, args)); }
        catch (TargetInvocationException ex) { throw ex.InnerException; }
    }
    private static object Capture(IntPtr root, Point point)
    {
        object result = Service("CaptureAsync", root, point, CancellationToken.None);
        return result.GetType().GetProperty("Target").GetValue(result);
    }
    private static string Read(object target, CancellationToken cancellationToken = default(CancellationToken))
        => (string)Service("ReadAsync", target, cancellationToken);
    private static object Property(object target, string name) => target.GetType().GetProperty(name, All).GetValue(target);
    private static void SetProperty(object target, string name, object value) => target.GetType().GetProperty(name, All).SetValue(target, value);
    private static object Clone(object target) => JsonConvert.DeserializeObject(JsonConvert.SerializeObject(target), target.GetType());
    private static object Restore(object target) => Service("RestoreAsync", target, CancellationToken.None);
    private static object WithoutPoint(object target)
    {
        object copy = Clone(target);
        SetProperty(copy, "WindowOffsetX", null);
        SetProperty(copy, "WindowOffsetY", null);
        return copy;
    }

    private static void PinClick(object coordinator, Point point)
    {
        // Inject only the OS hook boundary; selection, window resolution, capture and save run in production code.
        object selection = Field<object>(coordinator, "_pinnedTargetSelectionService");
        IntPtr data = Marshal.AllocHGlobal(48);
        try
        {
            for (int i = 0; i < 48; i++) Marshal.WriteByte(data, i, 0);
            Marshal.WriteInt32(data, 0, point.X);
            Marshal.WriteInt32(data, 4, point.Y);
            Call(selection, "HookCallback", 0, new IntPtr(0x0201), data);
        }
        finally { Marshal.FreeHGlobal(data); }
    }

    private static void PublishTargetInfo(string path, IEnumerable<string> values)
    {
        string pending = path + ".ready";
        File.WriteAllLines(pending, values);
        File.Move(pending, path);
    }

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--target") return Target(args[1]);
        if (args.Length == 3 && args[0] == "--embedded-target")
            return EmbeddedTarget(args[1], new IntPtr(long.Parse(args[2])));
        try
        {
            ContractTestRuntime.Verify();
            Application.EnableVisualStyles();
            if (args.Length == 2 && args[1] == "--coordinates-only")
            {
                CoordinateRecovery(args[0]);
                Console.WriteLine("Coordinate pin recovery passed: " + checks + " checks.");
                return 0;
            }
            if (args.Length == 2 && args[0] == "--restore-client")
            {
                WithCoordinator(coordinator =>
                {
                    PumpUntil(() => Field<object>(coordinator, "_pinnedControlReference") != null, 8000);
                    string text = (string)Await((Task)Call(coordinator, "ReadPinnedControlTextAsync", CancellationToken.None));
                    File.WriteAllText(args[1], text);
                });
                return 0;
            }
            if (args.Length == 2 && args[1] == "--popup-only")
            {
                NativeText(args[0], true);
                Console.WriteLine("Popup result presentation passed: " + checks + " checks.");
                return 0;
            }
            Presets();
            PresetExecutionModes();
            if (args.Length == 2 && args[1] == "--presets-only")
            {
                Console.WriteLine("Preset editing and selection passed: " + checks + " checks.");
                return 0;
            }
            NativeText(args[0]);
            RestartedTarget(args[0]);
            CoordinateRecovery(args[0]);
            Console.WriteLine("Pinned text and preset persistence passed: " + checks + " checks.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static void Presets()
    {
        SettingsService.Instance.SaveServerSettings(new ServerSettings { PromptHubUrl = "", ApiKey = null, OcrApiKey = null });
        var preset = new FollowingActionPreset { Name = "old", ActionType = PromptActionType.Replace };
        var prompt = new PromptItem { Title = "preset fixture", Prompt = "input {text}",
            FollowingActionPresets = new List<FollowingActionPreset> { preset }, SelectedFollowingActionPresetId = preset.Id };
        SettingsService.Instance.SavePrompts(new List<PromptItem> { prompt });
        using (var form = new SettingForm())
        {
            Call(form, "SettingForm_Load", form, EventArgs.Empty);
            Field<TextBox>(form, "textBox5").Text = "edited via prompt save";
            Field<TextBox>(form, "textBox6").Text = "new criteria";
            Field<CheckBox>(form, "checkBoxPopupSkip").Checked = true;
            Field<ComboBox>(form, "cmbActionType").SelectedValue = PromptActionType.AppendNewline;
            Field<NumericUpDown>(form, "numericUpDown1").Value = 1.5m;
            Check((bool)Call(form, "SaveCurrentPrompt", false, false), "Normal prompt Save succeeds");
            var saved = JsonConvert.DeserializeObject<List<PromptItem>>(File.ReadAllText(SettingsService.PromptsFilePath)).Single();
            var savedPreset = saved.FollowingActionPresets.Single();
            Check(savedPreset.Id == preset.Id && savedPreset.Name == "edited via prompt save"
                && savedPreset.Description == "new criteria" && savedPreset.ActionType == PromptActionType.AppendNewline
                && savedPreset.PostActionDelaySeconds == 1.5m && savedPreset.PopupSkip, "Prompt Save persists every edited preset field under its stable ID");

            Field<TextBox>(form, "textBox5").Text = "edited via preset save";
            Call(form, "btnSaveFollowingActionPreset_Click", form, EventArgs.Empty);
            saved = JsonConvert.DeserializeObject<List<PromptItem>>(File.ReadAllText(SettingsService.PromptsFilePath)).Single();
            Check(saved.FollowingActionPresets.Single().Name == "edited via preset save", "Dedicated preset Save persists edits");
            Check(saved.SelectedFollowingActionPresetId == preset.Id && !saved.UseAiFollowingAction, "Saved manual selection remains linked");

            Call(form, "btnNew_Click", form, EventArgs.Empty);
            Field<TextBox>(form, "txtTitle").Text = "new prompt with preset";
            Field<TextBox>(form, "txtPrompt").Text = "{text}";
            Call(form, "btnNewFollowingActionPreset_Click", form, EventArgs.Empty);
            Field<TextBox>(form, "textBox5").Text = "new preset";
            Call(form, "btnSaveFollowingActionPreset_Click", form, EventArgs.Empty);
            var all = JsonConvert.DeserializeObject<List<PromptItem>>(File.ReadAllText(SettingsService.PromptsFilePath));
            Check(all.Count == 2 && all.Single(item => item.Title == "new prompt with preset").FollowingActionPresets.Single().Name == "new preset",
                "Saving a preset on a new prompt also persists its parent prompt");
        }
    }

    private static void SelectFollowingAction(SettingForm form, string label)
    {
        var combo = Field<ComboBox>(form, "comboBox2");
        combo.SelectedItem = combo.Items.Cast<object>().Single(item => item.ToString() == label);
    }

    private static void PresetExecutionModes()
    {
        var noTypo = new FollowingActionPreset { Name = "no_typo", Description = "No confirmed typo", PopupSkip = true, ActionType = PromptActionType.None };
        var presentTypo = new FollowingActionPreset { Name = "present_typo", Description = "Confirmed typo exists", PopupSkip = false, ActionType = PromptActionType.Clipboard };
        var prompt = new PromptItem { Title = "conditional popup fixture", Prompt = "Review {text}", UseAiFollowingAction = true,
            FollowingActionPresets = new List<FollowingActionPreset> { noTypo, presentTypo } };
        SettingsService.Instance.SavePrompts(new List<PromptItem> { prompt });
        Func<PromptItem> saved = () => JsonConvert.DeserializeObject<List<PromptItem>>(File.ReadAllText(SettingsService.PromptsFilePath)).Single();
        using (var form = new SettingForm())
        {
            Call(form, "SettingForm_Load", form, EventArgs.Empty);
            foreach (var candidate in new[] { noTypo, presentTypo, presentTypo, noTypo })
            {
                SelectFollowingAction(form, candidate.Name);
                Field<CheckBox>(form, "checkBoxPopupSkip").Checked = candidate.PopupSkip;
                Call(form, "btnSaveFollowingActionPreset_Click", form, EventArgs.Empty);
                var current = saved();
                Check(current.UseAiFollowingAction && current.SelectedFollowingActionPresetId == null,
                    "Saving " + candidate.Name + " preserves AI execution selection in either edit order");
                Check(current.FollowingActionPresets.Single(item => item.Id == noTypo.Id).PopupSkip &&
                    !current.FollowingActionPresets.Single(item => item.Id == presentTypo.Id).PopupSkip,
                    "Each candidate retains its own popup policy");
                Check(Field<ComboBox>(form, "comboBox2").SelectedItem.ToString() == "AI 선택",
                    "Candidate Save returns the selector to the saved AI execution choice");
            }
            Check((bool)Call(form, "SaveCurrentPrompt", false, false) && saved().UseAiFollowingAction,
                "A later prompt Save cannot accidentally fix the last edited candidate");
            Call(form, "btnNewFollowingActionPreset_Click", form, EventArgs.Empty);
            Field<TextBox>(form, "textBox5").Text = "third candidate";
            Call(form, "btnSaveFollowingActionPreset_Click", form, EventArgs.Empty);
            Check(saved().UseAiFollowingAction && saved().FollowingActionPresets.Count == 3,
                "Creating a candidate also preserves AI execution selection");
            SelectFollowingAction(form, presentTypo.Name);
            Check((bool)Call(form, "SaveCurrentPrompt", false, false) && !saved().UseAiFollowingAction &&
                saved().SelectedFollowingActionPresetId == presentTypo.Id,
                "Explicit prompt Save still selects a fixed manual preset");
            SelectFollowingAction(form, noTypo.Name);
            Call(form, "btnSaveFollowingActionPreset_Click", form, EventArgs.Empty);
            Check(!saved().UseAiFollowingAction && saved().SelectedFollowingActionPresetId == presentTypo.Id,
                "Editing another candidate preserves the saved manual preset");
            SelectFollowingAction(form, "none");
            Check((bool)Call(form, "SaveCurrentPrompt", false, false) && saved().ActionType == PromptActionType.None,
                "Explicit None choice is saved");
            SelectFollowingAction(form, noTypo.Name);
            Call(form, "btnSaveFollowingActionPreset_Click", form, EventArgs.Empty);
            Check(!saved().UseAiFollowingAction && saved().SelectedFollowingActionPresetId == null && saved().ActionType == PromptActionType.None,
                "Candidate Save preserves true None execution");
            SelectFollowingAction(form, "clipboard");
            Check((bool)Call(form, "SaveCurrentPrompt", false, false) && saved().ActionType == PromptActionType.Clipboard,
                "Explicit built-in choice is saved");
            SelectFollowingAction(form, noTypo.Name);
            Call(form, "btnSaveFollowingActionPreset_Click", form, EventArgs.Empty);
            Check(!saved().UseAiFollowingAction && saved().SelectedFollowingActionPresetId == null && saved().ActionType == PromptActionType.Clipboard,
                "Candidate Save preserves built-in execution");
        }
    }

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    private static void CheckFocusedSelection(IntPtr root, IntPtr input, IntPtr password)
    {
        // Let the target finish handling its initial activation before restoring child focus.
        var startup = Stopwatch.StartNew();
        PumpUntil(() => startup.ElapsedMilliseconds >= 750, 2000);
        uint foreground = WindowManager.GetWindowThreadProcessId(WindowManager.GetForegroundWindow(), out _);
        uint current = WindowManager.GetCurrentThreadId();
        bool attached = WindowManager.AttachThreadInput(current, foreground, true);
        try { WindowManager.TryRestoreForegroundWindow(root, input); }
        finally { if (attached) WindowManager.AttachThreadInput(current, foreground, false); }
        PumpUntil(() => WindowManager.IsPasteTargetActive(root, input), 2000);
        uint before = GetClipboardSequenceNumber();
        SendMessage(input, 0x00B1, new IntPtr(6), new IntPtr(10));
        for (int attempt = 0; attempt < 2; attempt++)
            Check((string)Service("ReadSelectionAsync", input, CancellationToken.None) == "line", "Only the focused selection is returned");
        SendMessage(input, 0x00B1, IntPtr.Zero, IntPtr.Zero);
        Check((string)Service("ReadSelectionAsync", input, CancellationToken.None) == "", "Empty selection stays empty");
        bool canceled = false;
        try { Service("ReadSelectionAsync", input, new CancellationToken(true)); }
        catch (OperationCanceledException) { canceled = true; }
        Check(canceled, "Canceled selection is rejected");
        WindowManager.TryRestoreForegroundWindow(root, password);
        PumpUntil(() => WindowManager.IsPasteTargetActive(root, password), 2000);
        foreach (IntPtr target in new[] { input, password })
        {
            bool rejected = false;
            try { Service("ReadSelectionAsync", target, CancellationToken.None); }
            catch (InvalidOperationException ex) when (target == input) { rejected = !ex.Message.Contains("fixture secret"); }
            catch (UnauthorizedAccessException ex) when (target == password) { rejected = !ex.Message.Contains("fixture secret"); }
            Check(rejected, "Reject changed focus and password controls");
        }
        WindowManager.TryRestoreForegroundWindow(root, input);
        PumpUntil(() => WindowManager.IsPasteTargetActive(root, input), 2000);
        SendMessage(input, 0x00B1, IntPtr.Zero, new IntPtr(5));
        Check((string)Service("ReadSelectionAsync", input, CancellationToken.None) == "first", "Selection recovers after focus returns");
        SendMessage(root, 0x8003, IntPtr.Zero, IntPtr.Zero);
        bool timedOut = false;
        try { Service("ReadSelectionAsync", input, CancellationToken.None); }
        catch (TimeoutException) { timedOut = true; }
        Check(timedOut, "Unresponsive selection provider is bounded by the worker timeout");
        SendMessage(input, 0x00B1, IntPtr.Zero, new IntPtr(5));
        Check((string)Service("ReadSelectionAsync", input, CancellationToken.None) == "first", "Selection recovers after timeout");
        Check(before == GetClipboardSequenceNumber(), "Direct selection leaves clipboard untouched");
    }

    private static void NativeText(string directory, bool popupOnly = false)
    {
        IntPtr originalForeground = WindowManager.GetForegroundWindow();
        IntPtr originalFocus = WindowManager.GetFocusedControlHandle();
        string ready = Path.Combine(directory, "pin-target.txt");
        using (var process = Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--target \"" + ready + "\"") { UseShellExecute = false }))
        {
            try
            {
                var timer = Stopwatch.StartNew();
                while (!File.Exists(ready))
                {
                    if (timer.ElapsedMilliseconds > 10000 || process.HasExited) throw new Exception("Target did not start.");
                    Application.DoEvents(); Thread.Sleep(10);
                }
                long[] handles = File.ReadAllLines(ready).Select(long.Parse).ToArray();
                IntPtr root = new IntPtr(handles[0]);
                WindowManager.SetTopmost(root, true);
                CheckFocusedSelection(root, new IntPtr(handles[1]), new IntPtr(handles[2]));
                if (popupOnly)
                {
                    PopupPresentation(root, new IntPtr(handles[1]));
                    return;
                }
                Point textPoint = new Point((int)handles[5], (int)handles[6]);
                Point passwordPoint = new Point((int)handles[7], (int)handles[8]);
                Point buttonPoint = new Point((int)handles[9], (int)handles[10]);
                bool captureFailed = false;
                try { Capture(root, new Point(-100, -100)); }
                catch (InvalidOperationException ex)
                {
                    captureFailed = ex.Message.Contains("[capture,") && !ex.Message.Contains("fixture secret");
                }
                Check(captureFailed, "Capture errors retain their classified operation without control content");
                object reference = Capture(root, textPoint);
                Check(reference != null, "Pin captures the clicked external textbox");
                WindowManager.TryRestoreForegroundWindow(root, new IntPtr(handles[1]));
                timer.Restart();
                while (timer.ElapsedMilliseconds < 250) { Application.DoEvents(); Thread.Sleep(5); }
                IntPtr expectedForeground = WindowManager.GetForegroundWindow();
                IntPtr expectedFocus = WindowManager.GetFocusedControlHandle();
                Check(Read(reference) == "first line\r\nsecond line", "Multiline textbox returns the entire value");
                Check(WindowManager.IsPasteTargetActive(expectedForeground, expectedFocus), "Reading pin leaves foreground and child focus intact");
                PopupPresentation(root, new IntPtr(handles[1]));
                OverlayCapture(root, textPoint);
                SendMessage(root, 0x8001, IntPtr.Zero, IntPtr.Zero);
                Check(Read(reference) == "edited after pin", "Pin reads fresh content after the textbox changes");
                SendMessage(root, 0x8002, IntPtr.Zero, IntPtr.Zero);
                Check(Read(reference) == "", "Empty textbox is a valid empty value");

                // Exercise exact runtime-ID lookup for elements without a native HWND.
                reference.GetType().GetProperty("NativeHandle").SetValue(reference, 0);
                Check(Read(reference) == "", "Runtime-ID lookup resolves the same control");
                SendMessage(root, 0x8001, IntPtr.Zero, IntPtr.Zero);

                var values = new Dictionary<string, string> { ["pin"] = Read(reference) };
                var prompt = new PromptItem { Prompt = "Pinned { PIN }", Arguments = new List<string> { "pin" } };
                Check(PromptItem.GetEffectiveArguments(prompt).Count == 0, "Pin is reserved even in older argument lists");
                Check(PromptItem.ReplaceReservedParameters(prompt.Prompt, "", "", "", values) == "Pinned edited after pin", "Pin substitutes case-insensitively");
                var literal = new Dictionary<string, string> { ["pin"] = "literal {text} {other} {red}" };
                Check(PromptItem.RenderPrompt("{pin} / {other}", "selected", "", "", literal,
                    new Dictionary<string, string> { ["other"] = "custom" }) == "literal {text} {other} {red} / custom",
                    "Pinned braces remain literal when reserved and custom arguments are rendered");
                var formatter = App.GetType("LMReplacer.PromptArgumentDisplayFormatter");
                Check(((string)formatter.GetMethod("Build", All).Invoke(null, new object[] { prompt, "", "", values })).Contains("edited after pin"),
                    "Argument and history display includes pinned content");

                bool failed = false;
                try { Read(Capture(root, passwordPoint)); }
                catch (InvalidOperationException) { failed = true; }
                Check(failed, "Password field fails instead of returning content");
                failed = false;
                try { Read(Capture(root, buttonPoint)); }
                catch (InvalidOperationException) { failed = true; }
                Check(failed, "A button without a text pattern fails visibly");

                SendMessage(root, 0x8003, IntPtr.Zero, IntPtr.Zero);
                timer.Restart();
                failed = false;
                try { Read(reference); }
                catch (TimeoutException) { failed = true; }
                Check(failed && timer.ElapsedMilliseconds < 6000, "Hung UI Automation provider is bounded by the worker timeout");
                SendMessage(root, 0x8001, IntPtr.Zero, IntPtr.Zero);
                Check(Read(reference) == "edited after pin", "Read recovers after terminating a timed-out worker");

                SendMessage(root, 0x8003, IntPtr.Zero, IntPtr.Zero);
                using (var cancellation = new CancellationTokenSource(200))
                {
                    timer.Restart();
                    failed = false;
                    try { Read(reference, cancellation.Token); }
                    catch (OperationCanceledException) { failed = true; }
                    Check(failed && timer.ElapsedMilliseconds < 2500, "Cancellation stops an active worker promptly");
                }
                SendMessage(root, 0x8001, IntPtr.Zero, IntPtr.Zero);
                Check(Read(reference) == "edited after pin", "Read recovers after cancellation");

                PopupText(root);
                EmbeddedText(directory, root);
                AutomaticRestore(directory, root, textPoint, passwordPoint, buttonPoint);
                SendMessage(root, 0x8004, IntPtr.Zero, IntPtr.Zero);
                failed = false;
                try { Read(reference); }
                catch (InvalidOperationException) { failed = true; }
                Check(failed, "Disposed target fails instead of selecting a different textbox");
            }
            finally
            {
                if (!process.HasExited) { process.CloseMainWindow(); if (!process.WaitForExit(3000)) process.Kill(); }
                WindowManager.TryRestoreForegroundWindow(originalForeground, originalFocus);
            }
        }
    }

    private static void PumpUntil(Func<bool> condition, int milliseconds)
    {
        var timer = Stopwatch.StartNew();
        while (!condition())
        {
            if (timer.ElapsedMilliseconds > milliseconds) throw new TimeoutException("Fixture condition did not complete.");
            Application.DoEvents(); Thread.Sleep(10);
        }
    }

    private static void WithCoordinator(Action<object> action)
    {
        using (var main = new Form1("guest", false, false))
        {
            main.GetType().GetField("_ocrProcessingService", All).SetValue(main,
                Activator.CreateInstance(App.GetType("LMReplacer.OcrProcessingService"), new object[] { new OcrService(new ServerSettings()) }));
            using (var coordinator = (IDisposable)Activator.CreateInstance(App.GetType("LMReplacer.MainPanelCoordinator"), new object[] { main }))
            {
                try { Call(coordinator, "Show"); action(coordinator); }
                finally { Call(coordinator, "RequestClose", false); }
            }
        }
    }

    private static void ExpectRestoreFailure(object reference, string expected, string message)
    {
        bool failed = false;
        try { Restore(reference); }
        catch (InvalidOperationException ex) { failed = ex.Message.Contains(expected); }
        Check(failed, message);
    }

    private static void AutomaticRestore(string directory, IntPtr root, Point point, Point password, Point button)
    {
        WindowManager.TryGetWindowIdentity(root, out string processName, out string title);
        var settings = new MainPanelSettings { CapturePanelPinned = false, PinnedTargetProcessName = processName, PinnedTargetWindowTitle = title };
        var service = new MainPanelSettingsService();
        service.SaveOrThrow(settings);
        WithCoordinator(coordinator =>
        {
            Task pinning = (Task)Call(coordinator, "TogglePinnedAsync");
            PinClick(coordinator, point);
            Await(pinning);
            Check(Property(service.Load(), "PinnedTextTarget") != null,
                "Explicit production pin selection persists the textbox restoration descriptor");
        });
        settings = service.Load();
        object reference = Property(settings, "PinnedTextTarget");
        string json = File.ReadAllText(MainPanelSettingsService.SettingsFilePath);
        Check(!json.Contains("edited after pin") && !json.Contains("fixture secret") && !json.Contains("\"Name\""),
            "Saved restoration metadata excludes text values and accessible names");
        object reloaded = Property(service.Load(), "PinnedTextTarget");
        Check(Read(Property(Restore(reloaded), "Target")) == "edited after pin", "Serialized pin restores the exact live control");
        Check(Property(Restore(reloaded), "Text") == null, "Background restore does not return control content");
        using (var hiddenMain = new Form1("guest", false, false))
        {
            var values = (IDictionary<string, string>)Await((Task)Call(hiddenMain, "ResolveReservedArgumentsAsync",
                new PromptItem { Prompt = "{pin}" }, null, CancellationToken.None));
            Check(values["pin"] == "edited after pin" && Field<object>(hiddenMain, "_mainPanelCoordinator") == null,
                "A prompt restores the saved pin while the main panel has never been opened, without creating UI");
        }
        var factory = App.GetType("LMReplacer.DefaultSettingsFactory");
        var preserved = factory.GetMethod("CreateMainPanelSettings", All).Invoke(null, new object[] { null, null, service.Load() });
        Check(JsonConvert.SerializeObject(Property(preserved, "PinnedTextTarget")) == JsonConvert.SerializeObject(reloaded),
            "Applying desktop defaults preserves the local pin descriptor");
        Check(Property(JsonConvert.DeserializeObject<MainPanelSettings>("{}"), "PinnedTextTarget") == null,
            "Older settings load without inventing a textbox target");
        object malformed = WithoutPoint(reference);
        SetProperty(malformed, "Control", null);
        ExpectRestoreFailure(malformed, "식별 정보", "Missing selector cannot authorize automatic restoration");
        object wrongApplication = Clone(reference);
        SetProperty(wrongApplication, "ProcessName", "no-such-pin-application");
        ExpectRestoreFailure(wrongApplication, "찾지 못", "A runtime reference cannot bypass the saved application identity");
        IntPtr foreground = WindowManager.GetForegroundWindow(), focus = WindowManager.GetFocusedControlHandle();
        string clipboard = ClipboardController.GetText();
        Restore(reference);
        Check(WindowManager.IsPasteTargetActive(foreground, focus) && ClipboardController.GetText() == clipboard,
            "Automatic restoration leaves focus and clipboard unchanged");

        string result = Path.Combine(directory, "restored-client.txt");
        using (var client = Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--restore-client \"" + result + "\"")
            { UseShellExecute = false, CreateNoWindow = true }))
        {
            try
            {
                PumpUntil(() => client.HasExited, 15000);
                Check(client.ExitCode == 0 && File.ReadAllText(result) == "edited after pin",
                    "A fresh client process loads settings and restores pin in the background before prompt execution");
            }
            finally { if (!client.HasExited) client.Kill(); }
        }

        SendMessage(root, 0x8008, IntPtr.Zero, IntPtr.Zero);
        object recreated = Property(Restore(reference), "Target");
        Check(Read(recreated) == "recreated text", "Selector discovery restores a recreated control in the surviving root");
        SendMessage(root, 0x8009, IntPtr.Zero, IntPtr.Zero);
        object discovery = WithoutPoint(reference);
        SetProperty(discovery, "RuntimeId", new int[] { -1 });
        ExpectRestoreFailure(discovery, "여러 개", "Identical textbox candidates are rejected instead of selecting the first");
        SendMessage(root, 0x800A, IntPtr.Zero, IntPtr.Zero);
        Check(Read(Property(Restore(discovery), "Target")) == "recreated text", "Restoration recovers after ambiguity is removed");

        SendMessage(root, 0x800B, IntPtr.Zero, IntPtr.Zero);
        object rootDiscovery = Clone(reference);
        SetProperty(rootDiscovery, "RootHandle", 0L);
        ExpectRestoreFailure(rootDiscovery, "창 후보가 여러 개", "Duplicate application windows require explicit selection");
        SendMessage(root, 0x800C, IntPtr.Zero, IntPtr.Zero);
        Check(Read(Property(Restore(rootDiscovery), "Target")) == "recreated text", "Unique root discovery recovers after duplicate window closes");
        ExpectRestoreFailure(Capture(root, password), "비밀번호", "Automatic restore rejects password controls");
        ExpectRestoreFailure(Capture(root, button), "텍스트 읽기", "Automatic restore rejects unsupported controls");

        SetProperty(settings, "PinnedTextTarget", recreated);
        service.SaveOrThrow(settings);
        WithCoordinator(coordinator =>
        {
            // Run two prompt reads without waiting between them; the connection boundary serializes them.
            Task first = (Task)Call(coordinator, "ReadPinnedControlTextAsync", CancellationToken.None);
            Task second = (Task)Call(coordinator, "ReadPinnedControlTextAsync", CancellationToken.None);
            Check((string)Await(first) == "recreated text" && (string)Await(second) == "recreated text",
                "Repeated prompt reads restore and read without racing target state");
            Task backgroundRead = Task.Run(async () => await (Task<string>)Call(coordinator, "ReadPinnedControlTextAsync", CancellationToken.None));
            Check((string)Await(backgroundRead) == "recreated text", "Worker-thread prompt callers marshal restoration to the UI owner");
            Task beforeReload = (Task)Call(coordinator, "ReadPinnedControlTextAsync", CancellationToken.None);
            Call(coordinator, "ReloadSttSettings");
            bool reloadRejected = false;
            try { Await(beforeReload); }
            catch (InvalidOperationException) { reloadRejected = true; }
            Check(reloadRejected && (string)Await((Task)Call(coordinator, "ReadPinnedControlTextAsync", CancellationToken.None)) == "recreated text",
                "Settings reload rejects an older read and the next invocation restores again");
            Task oldPinRead = (Task)Call(coordinator, "ReadPinnedControlTextAsync", CancellationToken.None);
            Task repinning = (Task)Call(coordinator, "SelectAndPinTargetAsync");
            PinClick(coordinator, point);
            Await(repinning);
            bool repinRejected = false;
            try { Await(oldPinRead); }
            catch (InvalidOperationException) { repinRejected = true; }
            Check(repinRejected && (string)Await((Task)Call(coordinator, "ReadPinnedControlTextAsync", CancellationToken.None)) == "recreated text",
                "Re-pinning rejects the older in-flight read and persists the new selection");
            Task pending = (Task)Call(coordinator, "ReadPinnedControlTextAsync", CancellationToken.None);
            Await((Task)Call(coordinator, "TogglePinnedAsync"));
            bool rejected = false;
            try { Await(pending); }
            catch (InvalidOperationException) { rejected = true; }
            Check(rejected && Field<object>(coordinator, "_pinnedControlReference") == null && Property(service.Load(), "PinnedTextTarget") == null,
                "Unpin during a read rejects its stale result and removes persisted restoration authority");
        });
        SetProperty(settings, "PinnedTextTarget", recreated);
        service.SaveOrThrow(settings);
        WithCoordinator(coordinator =>
        {
            Task restoring = (Task)Call(coordinator, "TryRestorePinnedControlAsync");
            Await((Task)Call(coordinator, "TogglePinnedAsync"));
            Await(restoring);
            Check(Field<object>(coordinator, "_pinnedControlReference") == null,
                "A background restoration cannot reconnect after unpin");
        });
        SendMessage(root, 0x8003, IntPtr.Zero, IntPtr.Zero);
        var timeout = Stopwatch.StartNew();
        bool timedOut = false;
        try { Restore(WithoutPoint(recreated)); }
        catch (TimeoutException) { timedOut = true; }
        Check(timedOut && timeout.ElapsedMilliseconds < 6000, "Automatic restoration retains the four-second worker timeout");
        SendMessage(root, 0x8001, IntPtr.Zero, IntPtr.Zero);
        Check(Read(Property(Restore(recreated), "Target")) == "edited after pin", "Automatic restoration recovers after a timed-out provider");
        SendMessage(root, 0x8003, IntPtr.Zero, IntPtr.Zero);
        using (var cancellation = new CancellationTokenSource(200))
        {
            bool canceled = false;
            timeout.Restart();
            try { Service("ReadWithRestoreAsync", recreated, cancellation.Token); }
            catch (OperationCanceledException) { canceled = true; }
            Check(canceled && timeout.ElapsedMilliseconds < 2500, "Cancellation interrupts the restored prompt-read worker");
        }
        SendMessage(root, 0x8001, IntPtr.Zero, IntPtr.Zero);
        Check((string)Property(Service("ReadWithRestoreAsync", recreated, CancellationToken.None), "Text") == "edited after pin",
            "Restored prompt reads recover after cancellation");
        service.SaveOrThrow(settings);
        object staleRoot = Clone(recreated);
        SetProperty(staleRoot, "RootHandle", 0L);
        SetProperty(settings, "PinnedTextTarget", staleRoot);
        service.SaveOrThrow(settings);
        WithCoordinator(coordinator =>
        {
            string path = MainPanelSettingsService.SettingsFilePath;
            string backup = path + ".fixture-backup";
            File.Move(path, backup);
            Directory.CreateDirectory(path); // Block only this isolated fixture's settings destination.
            try
            {
                Await((Task)Call(coordinator, "TryRestorePinnedControlAsync"));
                Check(Field<object>(coordinator, "_pinnedControlReference") == null &&
                    Field<string>(coordinator, "_statusText").Contains("자동 복원 대기"),
                    "A failed settings write is visible and does not report restoration as complete");
            }
            finally { Directory.Delete(path); File.Move(backup, path); }
            coordinator.GetType().GetField("_nextPinnedControlRestoreUtc", All).SetValue(coordinator, DateTime.MinValue);
            Await((Task)Call(coordinator, "TryRestorePinnedControlAsync"));
            Check(Field<object>(coordinator, "_pinnedControlReference") != null &&
                (long)Property(Property(service.Load(), "PinnedTextTarget"), "RootHandle") == root.ToInt64(),
                "Restoration retries successfully after settings storage becomes writable again");
        });
    }

    private static void RestartedTarget(string directory)
    {
        var service = new MainPanelSettingsService();
        object saved = Property(service.Load(), "PinnedTextTarget");
        // No fixture process is running yet. Keep the descriptor, then let the regular timer recover later.
        WithCoordinator(coordinator =>
        {
            Await((Task)Call(coordinator, "TryRestorePinnedControlAsync"));
            Check(Field<object>(coordinator, "_pinnedControlReference") == null &&
                Field<string>(coordinator, "_statusText").Contains("자동 복원 대기") && Property(service.Load(), "PinnedTextTarget") != null,
                "Unavailable target is visible and keeps the descriptor for a later retry");
            string ready = Path.Combine(directory, "pin-restarted.txt");
            using (var process = Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--target \"" + ready + "\"")
                { UseShellExecute = false, CreateNoWindow = true }))
            {
                try
                {
                    PumpUntil(() => File.Exists(ready), 10000);
                    PumpUntil(() => Field<object>(coordinator, "_pinnedControlReference") != null, 10000);
                    Check((string)Await((Task)Call(coordinator, "ReadPinnedControlTextAsync", CancellationToken.None)) == "first line\r\nsecond line",
                        "Timer automatically restores a target application that starts after LMReplacer");
                    object current = Property(service.Load(), "PinnedTextTarget");
                    Check((int)Property(current, "ProcessId") == process.Id && (int)Property(current, "ProcessId") != (int)Property(saved, "ProcessId"),
                        "Restarted application gets a fresh persisted process/runtime reference");
                    Task closing = (Task)Call(coordinator, "ReadPinnedControlTextAsync", CancellationToken.None);
                    Call(coordinator, "Dispose");
                    bool canceled = false;
                    try { Await(closing); }
                    catch (OperationCanceledException) { canceled = true; }
                    Check(canceled && Field<object>(coordinator, "_pinnedControlReference") == null,
                        "Shutdown cancels a pending restored read without reapplying its result");
                }
                finally { if (!process.HasExited) { process.CloseMainWindow(); if (!process.WaitForExit(3000)) process.Kill(); } }
            }
        });
    }

    private static void CoordinateRecovery(string directory)
    {
        SettingsService.Instance.SaveServerSettings(new ServerSettings { PromptHubUrl = "", ApiKey = null, OcrApiKey = null });
        var settingsService = new MainPanelSettingsService();
        MainPanelSettings previous = settingsService.Load();
        string ready = Path.Combine(directory, "coordinate-pin-target.txt");
        IntPtr foreground = WindowManager.GetForegroundWindow(), focus = WindowManager.GetFocusedControlHandle();
        using (var process = Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--target \"" + ready + "\"")
            { UseShellExecute = false, CreateNoWindow = true }))
        {
            try
            {
                PumpUntil(() => File.Exists(ready) || process.HasExited, 10000);
                if (process.HasExited) throw new Exception("Coordinate target exited before becoming ready.");
                long[] info = File.ReadAllLines(ready).Select(long.Parse).ToArray();
                IntPtr root = new IntPtr(info[0]);
                WindowManager.SetTopmost(root, true);
                Point point = new Point((int)info[5], (int)info[6]);
                object original = Capture(root, point);
                Check(Property(original, "WindowOffsetX") != null && Property(original, "WindowOffsetY") != null,
                    "Explicit pin records a complete window-relative point");
                var exact = Restore(original);
                Check(!(bool)Property(exact, "RecapturedAtPoint") && Read(Property(exact, "Target")) == "first line\r\nsecond line",
                    "A valid runtime target wins before coordinate recapture");
                var migrated = Restore(WithoutPoint(original));
                Check(!(bool)Property(migrated, "RecapturedAtPoint") && Property(Property(migrated, "Target"), "WindowOffsetX") != null,
                    "A valid older pin learns a fallback point without manual re-pinning");
                object missingSelector = Clone(original);
                SetProperty(missingSelector, "Control", null);
                Check((bool)Property(Restore(missingSelector), "RecapturedAtPoint"),
                    "A saved point can recover a missing control selector by fresh capture");
                object partial = Clone(missingSelector);
                SetProperty(partial, "WindowOffsetY", null);
                ExpectRestoreFailure(partial, "식별 정보", "Partial point metadata cannot authorize coordinate capture");
                object changedClass = Clone(original);
                SetProperty(changedClass, "WindowClass", "obsolete window class");
                Check((bool)Property(Restore(changedClass), "RecapturedAtPoint"),
                    "Legacy process/window identity recovers after a window-class mismatch");

                SendMessage(root, 0x800D, IntPtr.Zero, IntPtr.Zero);
                ExpectRestoreFailure(WithoutPoint(original), "찾지 못", "Older data with neither a matching selector nor a point fails visibly");
                var changed = Restore(original);
                Check((bool)Property(changed, "RecapturedAtPoint") && Read(Property(changed, "Target")) == "coordinate new target" &&
                    (string)Property(Property(Property(changed, "Target"), "Control"), "AutomationId") == "changedInput",
                    "A recreated and renamed control is re-pinned at the saved point with a fresh identity");
                SendMessage(root, 0x800E, IntPtr.Zero, IntPtr.Zero);
                Point movedPoint = new Point(point.X + 80, point.Y + 40);
                var moved = Restore(original);
                Check((bool)Property(moved, "RecapturedAtPoint") && Read(Property(moved, "Target")) == "coordinate new target" &&
                    Equals(Property(Property(moved, "Target"), "WindowOffsetX"), Property(original, "WindowOffsetX")),
                    "Window movement preserves the relative pin point instead of using the old screen coordinate");
                object live = Property(moved, "Target");
                SendMessage(root, 0x8013, IntPtr.Zero, IntPtr.Zero);
                object ambiguous = Clone(live);
                SetProperty(ambiguous, "RuntimeId", new int[] { -1 });
                var resolved = Restore(ambiguous);
                Check((bool)Property(resolved, "RecapturedAtPoint") && Read(Property(resolved, "Target")) == "coordinate new target",
                    "Ambiguous selectors re-pin the control at the saved point rather than choosing the first candidate");
                SendMessage(root, 0x800A, IntPtr.Zero, IntPtr.Zero);
                foreach (int invalid in new[] { -1, int.MaxValue })
                {
                    object outside = Clone(original);
                    SetProperty(outside, "WindowOffsetX", invalid);
                    ExpectRestoreFailure(outside, "창 밖", "An invalid saved offset cannot read outside the verified window");
                }
                foreach (var candidate in new[] { new { Index = 7, Error = "비밀번호" }, new { Index = 9, Error = "텍스트 읽기" } })
                {
                    Point position = new Point((int)info[candidate.Index] + 80, (int)info[candidate.Index + 1] + 40);
                    object candidateReference = Capture(root, position);
                    object atPosition = Clone(original);
                    SetProperty(atPosition, "WindowOffsetX", Property(candidateReference, "WindowOffsetX"));
                    SetProperty(atPosition, "WindowOffsetY", Property(candidateReference, "WindowOffsetY"));
                    ExpectRestoreFailure(atPosition, candidate.Error, "Fresh coordinate capture still rejects " + candidate.Error);
                }
                using (var blocker = new Form { StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(movedPoint.X - 10, movedPoint.Y - 10, 100, 90), Text = "Occluding fixture" })
                {
                    blocker.Show();
                    WindowManager.SetTopmostAboveAll(blocker.Handle);
                    Application.DoEvents();
                    ExpectRestoreFailure(original, "연결을 확인", "An occluding window cannot become the recovered pin target");
                }
                WindowManager.SetTopmostAboveAll(root);
                SendMessage(root, 0x8002, IntPtr.Zero, IntPtr.Zero);
                var empty = Service("ReadWithRestoreAsync", original, CancellationToken.None);
                Check((bool)Property(empty, "RecapturedAtPoint") && (string)Property(empty, "Text") == "",
                    "Coordinate recapture preserves a valid empty textbox value");
                SendMessage(root, 0x8001, IntPtr.Zero, IntPtr.Zero);
                IntPtr beforeForeground = WindowManager.GetForegroundWindow(), beforeFocus = WindowManager.GetFocusedControlHandle();
                string clipboard = ClipboardController.GetText();
                for (int repeat = 0; repeat < 3; repeat++)
                    Check((string)Property(Service("ReadWithRestoreAsync", original, CancellationToken.None), "Text") == "edited after pin",
                        "Repeated coordinate fallback reads fresh control text");
                Check(WindowManager.IsPasteTargetActive(beforeForeground, beforeFocus) && ClipboardController.GetText() == clipboard,
                    "Fresh pin recovery changes neither focus nor clipboard");
                SendMessage(root, 0x8003, IntPtr.Zero, IntPtr.Zero);
                var elapsed = Stopwatch.StartNew();
                var afterTimeout = Restore(live);
                Check((bool)Property(afterTimeout, "RecapturedAtPoint") && elapsed.ElapsedMilliseconds >= 3500 && elapsed.ElapsedMilliseconds < 9500,
                    "A timed-out restore receives one bounded fresh-coordinate capture attempt");
                SendMessage(root, 0x8003, IntPtr.Zero, IntPtr.Zero);
                using (var cancellation = new CancellationTokenSource(200))
                {
                    bool canceled = false;
                    elapsed.Restart();
                    try { Service("ReadWithRestoreAsync", original, cancellation.Token); }
                    catch (OperationCanceledException) { canceled = true; }
                    Check(canceled && elapsed.ElapsedMilliseconds < 2500, "Cancellation stops before coordinate recovery can start");
                }
                SendMessage(root, 0x8001, IntPtr.Zero, IntPtr.Zero);
                CoordinateOverlayRecovery(root, movedPoint, original);
            }
            finally
            {
                if (!process.HasExited) { process.CloseMainWindow(); if (!process.WaitForExit(3000)) process.Kill(); }
                settingsService.SaveOrThrow(previous);
                WindowManager.TryRestoreForegroundWindow(foreground, focus);
            }
        }
    }

    private static void CoordinateOverlayRecovery(IntPtr root, Point point, object stale)
    {
        var service = new MainPanelSettingsService();
        var settings = new MainPanelSettings { CapturePanelPinned = true, CaptureOverlayGreenEnabled = false, CaptureOverlayBlueEnabled = false };
        SetProperty(settings, "PinnedTextTarget", stale);
        service.SaveOrThrow(settings);
        using (var hidden = new Form1("guest", false, false))
        {
            var values = (IDictionary<string, string>)Await((Task)Call(hidden, "ResolveReservedArgumentsAsync",
                new PromptItem { Prompt = "{pin}" }, null, CancellationToken.None));
            Check(values["pin"] == "edited after pin", "Headless prompt execution uses coordinate recovery too");
        }
        WithCoordinator(coordinator =>
        {
            var overlays = (IDictionary)Field<object>(coordinator, "_overlayForms");
            var red = (Form)overlays[CaptureOverlayColor.Red];
            Call(red, "SetCaptureBoundsOnScreen", new Rectangle(point.X - 35, point.Y - 30, 120, 100));
            red.Show();
            WindowManager.SetTopmostAboveAll(red.Handle);
            int uiThread = Thread.CurrentThread.ManagedThreadId;
            bool wrongThread = false;
            red.VisibleChanged += (s, e) => { if (Thread.CurrentThread.ManagedThreadId != uiThread) wrongThread = true; };
            Task read = (Task)Call(coordinator, "ReadPinnedControlTextAsync", CancellationToken.None);
            PumpUntil(() => Field<bool>(coordinator, "_isCapturingPinnedControl") || read.IsCompleted, 8000);
            Check(Field<bool>(coordinator, "_isCapturingPinnedControl") && !red.Visible,
                "Only the coordinate fallback hides obstructing capture overlays");
            Call(coordinator, "ContextMonitorTimer_Tick", coordinator, EventArgs.Empty);
            Check(!red.Visible, "The layer monitor cannot restore overlays during coordinate capture");
            object selection = Activator.CreateInstance(App.GetType("LMReplacer.PinnedTargetSelectionResult"), new object[] { root, point });
            Task explicitCapture = (Task)Call(coordinator, "CapturePinnedControlAsync", selection, CancellationToken.None);
            Check(!explicitCapture.IsCompleted, "Explicit capture is serialized behind a restored read");
            Check((string)Await(read) == "edited after pin", "Production prompt execution recovers through the overlaid coordinate");
            Await(explicitCapture);
            Check(red.Visible && !wrongThread, "Coordinate recovery restores overlays on the UI thread");
            object saved = Property(service.Load(), "PinnedTextTarget");
            Check((string)Property(Property(saved, "Control"), "AutomationId") == "changedInput" &&
                Equals(Property(saved, "WindowOffsetX"), Property(stale, "WindowOffsetX")),
                "The coordinator persists the freshly captured identity and point");
            var marker = Field<Form>(coordinator, "_pinnedTargetMarkerForm");
            Check(marker.Visible && marker.Left + marker.Width / 2 == point.X && marker.Top + marker.Height / 2 == point.Y,
                "Recovered pin marker returns at the restored window-relative point");
        });
        service.SaveOrThrow(settings);
        WithCoordinator(coordinator =>
        {
            Task read = (Task)Call(coordinator, "ReadPinnedControlTextAsync", CancellationToken.None);
            PumpUntil(() => Field<bool>(coordinator, "_isCapturingPinnedControl") || read.IsCompleted, 8000);
            Await((Task)Call(coordinator, "TogglePinnedAsync"));
            bool rejected = false;
            try { Await(read); }
            catch (InvalidOperationException) { rejected = true; }
            Check(rejected && Property(service.Load(), "PinnedTextTarget") == null && Field<object>(coordinator, "_pinnedControlReference") == null,
                "Explicit unpin during coordinate recovery prevents applying or retaining the recovered pin");
        });
    }

    private static void PopupPresentation(IntPtr root, IntPtr input)
    {
        using (var main = new Form1("guest", false, false))
        {
            main.GetType().GetField("_currentServerSettings", All).SetValue(main, new ServerSettings { PromptHubUrl = "" });
            var prompt = new PromptItem { Title = "popup fixture", Prompt = "{pin} {custom}", Arguments = new List<string> { "custom" } };
            using (var popup = new PopupForm(main, new List<PromptItem> { prompt }))
            {
                Func<bool> isTopmost = () => (GetWindowLong(popup.Handle, -20) & 8) != 0;
                Func<bool> clientAbove = () =>
                {
                    for (IntPtr window = GetWindow(popup.Handle, 3); window != IntPtr.Zero; window = GetWindow(window, 3))
                        if (window == root) return true;
                    return false;
                };
                PopupUiStateService.Instance.SetZOrderMode(PopupZOrderMode.AlwaysOnTop);
                popup.SetupForPrompt(prompt, "", "", false, true, root, input);
                popup.SetArgumentValues(new Dictionary<string, string> { ["pin"] = "one\rtwo\nthree\r\nfour", ["custom"] = "typed" });
                var before = Field<TextBox>(popup, "txtBefore");
                Check(before.Lines.Contains("one") && before.Lines.Contains("two") && before.Lines.Contains("three") && before.Lines.Contains("four"),
                    "Popup argument textbox displays CR, LF and CRLF as separate lines");
                Check(popup.Visible && Field<Button>(popup, "btnSend").Visible, "Argument entry is presented before result popup policy");
                WindowManager.TryRestoreForegroundWindow(root, input);
                var focusTimer = Stopwatch.StartNew();
                while (focusTimer.ElapsedMilliseconds < 100) { Application.DoEvents(); Thread.Sleep(5); }
                IntPtr expectedForeground = WindowManager.GetForegroundWindow(), expectedFocus = WindowManager.GetFocusedControlHandle();
                Console.WriteLine("External fixture owns foreground/focus: " + (expectedForeground == root && expectedFocus == input));
                WindowManager.SetNotTopmost(root);
                var entry = new HistoryItem { ExecutedPrompt_Id = prompt.Id.ToString(), ExecutedPrompt_Title = prompt.Title,
                    ExecutedPrompt_Template = prompt.Prompt, SelectedText = "", ArgumentValues = new Dictionary<string, string> { ["pin"] = "one\rtwo" } };
                var plan = FollowingActionExecutionPlan.FromPreset(new FollowingActionPreset { PopupSkip = true }, true);
                plan.ApplyToHistory(entry);
                popup.FinalizeWithResponse(entry, "pulse then background result", "{}");
                Check(popup.ReplacementText == "pulse then background result" && Field<TextBox>(popup, "txtAfter").Text.Contains("pulse then background result"),
                    "Skip preset updates result contents before its pulse");
                Check(isTopmost() && !clientAbove() && WindowManager.IsPasteTargetActive(expectedForeground, expectedFocus),
                    "Skip result must first pulse above other windows without changing foreground or focus");
                var releaseTimer = Field<System.Windows.Forms.Timer>(popup, "_topOnceReleaseTimer");
                Check(releaseTimer.Enabled && releaseTimer.Interval == 500, "Skip uses a half-second WinForms timer");
                var elapsed = Stopwatch.StartNew();
                PumpUntil(() => !releaseTimer.Enabled, 2500);
                Check(elapsed.ElapsedMilliseconds >= 400 && elapsed.ElapsedMilliseconds < 950 && !isTopmost() && clientAbove(),
                    "Actual skip timer releases topmost and sends the result behind a normal external client");
                Check(WindowManager.IsPasteTargetActive(expectedForeground, expectedFocus), "Skip demotion preserves foreground and focused control");
                Console.WriteLine("Skip pulse elapsed milliseconds: " + elapsed.ElapsedMilliseconds);
                PopupUiStateService.Instance.SetZOrderMode(PopupZOrderMode.TopOnce);
                popup.PulseTopOnceAfterExternalAction();
                Check(!isTopmost() && !releaseTimer.Enabled && clientAbove(), "External action cannot trigger a second skip pulse");

                entry = new HistoryItem { ExecutedPrompt_Id = prompt.Id.ToString(), ExecutedPrompt_Title = prompt.Title,
                    ExecutedPrompt_Template = prompt.Prompt, SelectedText = "" };
                popup.FinalizeWithResponse(entry, "normal result", "{}");
                Check(isTopmost(), "Unchecked result renews TopOnce after refresh without a following shortcut");
                popup.PulseTopOnceAfterExternalAction();
                Check(isTopmost(), "Unchecked result retains normal TopOnce behavior");
                PumpUntil(() => !releaseTimer.Enabled, 2500);
                Check(!isTopmost() && !clientAbove(), "Normal TopOnce releases topmost while retaining the configured normal-window position");
                foreach (bool skip in new[] { true, false, true, false })
                {
                    entry = new HistoryItem { ExecutedPrompt_Id = prompt.Id.ToString(), FollowingActionPopupSkip = skip };
                    popup.FinalizeWithResponse(entry, skip ? "Typos: none" : "Typos: synthetic error", "{}");
                    Check(isTopmost(), "Alternating completed results start their own TopOnce pulse");
                    Check(releaseTimer.Interval == (skip ? 500 : 1000), "Each result resets its own 500ms skip or 1000ms normal pulse");
                    Check(Field<TextBox>(popup, "txtAfter").Text.Contains(skip ? "Typos: none" : "synthetic error"),
                        "Each policy is applied after its own refreshed contents");
                    PumpUntil(() => !releaseTimer.Enabled, 2500);
                    Check(!isTopmost() && clientAbove() == skip, "Each completed result releases to its own skip or configured position");
                    popup.PulseTopOnceAfterExternalAction();
                    Check(isTopmost() == !skip, "Only non-skip results can receive the configured external-action pulse");
                    Check(WindowManager.IsPasteTargetActive(expectedForeground, expectedFocus), "Alternating result pulses preserve external input focus");
                }
                foreach (PopupZOrderMode mode in new[] { PopupZOrderMode.TopOnce, PopupZOrderMode.AlwaysOnTop, PopupZOrderMode.AlwaysOff, PopupZOrderMode.BehindActive })
                {
                    PopupUiStateService.Instance.SetZOrderMode(mode);
                    popup.FinalizeWithResponse(new HistoryItem { ExecutedPrompt_Id = prompt.Id.ToString() }, "result mode " + mode, "{}");
                    Check(isTopmost() == (mode == PopupZOrderMode.AlwaysOnTop || mode == PopupZOrderMode.TopOnce),
                        "Unchecked completion respects global presentation mode " + mode);
                    Check(releaseTimer.Enabled == (mode == PopupZOrderMode.TopOnce), "Only configured TopOnce schedules a normal release in " + mode);
                    Console.WriteLine("Normal mode " + mode + ": popupTop=" + isTopmost() + ", clientAbove=" + clientAbove() + ", clientTop=" + ((GetWindowLong(root, -20) & 8) != 0));
                    // AlwaysOff releases topmost; Windows controls its relative position among normal windows.
                    if (mode != PopupZOrderMode.AlwaysOff)
                        Check(clientAbove() == (mode == PopupZOrderMode.BehindActive), "Unchecked completion respects native window position in " + mode);
                    popup.FinalizeWithResponse(new HistoryItem { ExecutedPrompt_Id = prompt.Id.ToString(), FollowingActionPopupSkip = true }, "skip mode " + mode, "{}");
                    Check(isTopmost() && !clientAbove() && PopupUiStateService.Instance.GetZOrderMode() == mode,
                        "Skip pulses once without overwriting global presentation mode " + mode);
                    popup.PulseTopOnceAfterExternalAction();
                    Check(releaseTimer.Interval == 500, "Skip uses half of the ordinary one-second pulse");
                    elapsed.Restart();
                    PumpUntil(() => elapsed.ElapsedMilliseconds >= 200, 1000);
                    Check(isTopmost() && releaseTimer.Enabled, "Skip still presents its result during the first 200ms");
                    PumpUntil(() => !releaseTimer.Enabled, 1500);
                    Check(elapsed.ElapsedMilliseconds < 950, "Actual skip demotion completes in half a second rather than one second");
                    Check(!isTopmost() && clientAbove(), "Skip returns behind the client regardless of saved mode " + mode);
                    popup.PulseTopOnceAfterExternalAction();
                    Check(!isTopmost() && !releaseTimer.Enabled, "Completed skip cannot be re-promoted in " + mode);
                    Check(WindowManager.IsPasteTargetActive(expectedForeground, expectedFocus), "Presentation preserves external focus in " + mode);
                }

                // A newer result owns a fresh full pulse even if the preceding result was also skip.
                popup.FinalizeWithResponse(new HistoryItem { FollowingActionPopupSkip = true }, "first skip", "{}");
                elapsed.Restart();
                PumpUntil(() => elapsed.ElapsedMilliseconds >= 300, 1500);
                popup.FinalizeWithResponse(new HistoryItem { FollowingActionPopupSkip = true }, "newer skip", "{}");
                PumpUntil(() => elapsed.ElapsedMilliseconds >= 550, 1500);
                Check(isTopmost() && releaseTimer.Enabled, "An earlier skip deadline cannot demote a newer result's pulse");
                PumpUntil(() => !releaseTimer.Enabled, 2500);
                Check(!isTopmost() && clientAbove(), "The newer skip result goes back when its own pulse expires");

                PopupUiStateService.Instance.SetZOrderMode(PopupZOrderMode.AlwaysOnTop);
                popup.FinalizeWithResponse(new HistoryItem { FollowingActionPopupSkip = true }, "superseded skip", "{}");
                popup.FinalizeWithResponse(new HistoryItem(), "new always-on-top result", "{}");
                elapsed.Restart();
                PumpUntil(() => elapsed.ElapsedMilliseconds >= 1200, 2500);
                Check(isTopmost() && !releaseTimer.Enabled, "A non-skip always-on-top result cancels the previous skip demotion");
                Call(popup, "TopOnceReleaseTimer_Tick", popup, EventArgs.Empty);
                Check(isTopmost(), "A canceled timer callback cannot demote the newer normal result");

                popup.FinalizeWithResponse(new HistoryItem { FollowingActionPopupSkip = true }, "skip before new request", "{}");
                var nextPrompt = new PromptItem { Title = "next request", Prompt = "text" };
                popup.SetupForPrompt(nextPrompt, "", "", false, false, root, input);
                Call(popup, "TopOnceReleaseTimer_Tick", popup, EventArgs.Empty);
                Check(isTopmost() && !releaseTimer.Enabled && Field<Button>(popup, "btnSend").Visible == false,
                    "New request cancels the preceding skip demotion and uses its configured loading presentation");
                popup.PulseTopOnceAfterExternalAction();
                Check(isTopmost() && !releaseTimer.Enabled, "A new always-on-top request does not inherit skip or TopOnce timer state");

                PopupUiStateService.Instance.SetZOrderMode(PopupZOrderMode.TopOnce);
                popup.FinalizeWithResponse(new HistoryItem { FollowingActionPopupSkip = true }, "skip before mode change", "{}");
                Call(popup, "btnToggleTopMost_Click", popup, EventArgs.Empty);
                Call(popup, "TopOnceReleaseTimer_Tick", popup, EventArgs.Empty);
                Check(PopupUiStateService.Instance.GetZOrderMode() == PopupZOrderMode.AlwaysOnTop && isTopmost() && !releaseTimer.Enabled,
                    "An explicit user mode change cancels the pending skip override");

                PopupUiStateService.Instance.SetZOrderMode(PopupZOrderMode.AlwaysOff);
                popup.FinalizeWithResponse(JsonConvert.DeserializeObject<HistoryItem>("{}"), "older history without skip", "{}");
                Check(!isTopmost() && !releaseTimer.Enabled, "Missing older skip state follows the current PopupForm setting");
                popup.FinalizeWithResponse(new HistoryItem { FollowingActionPopupSkip = true }, "skip before close", "{}");
                popup.Close();
                Call(popup, "TopOnceReleaseTimer_Tick", popup, EventArgs.Empty);
                Check(popup.IsDisposed && !releaseTimer.Enabled && Field<System.Windows.Forms.Timer>(popup, "_topOnceReleaseTimer") == null,
                    "Closing a popup cancels and disposes its pending skip timer safely");
            }
            using (var reopened = new PopupForm(main, new List<PromptItem> { prompt }))
            {
                PopupUiStateService.Instance.SetZOrderMode(PopupZOrderMode.AlwaysOnTop);
                reopened.SetupForPrompt(new PromptItem { Title = "reopened", Prompt = "text" }, "", "", false, true, root, input);
                reopened.FinalizeWithResponse(new HistoryItem(), "recovered normal result", "{}");
                Check((GetWindowLong(reopened.Handle, -20) & 8) != 0, "A fresh popup presents normally after a pending skip popup was closed");
                reopened.Close();
            }
        }
        WindowManager.SetTopmost(root, true);
    }

    private static void OverlayCapture(IntPtr root, Point point)
    {
        using (var main = new Form1("guest", false, false))
        {
            var ocr = Activator.CreateInstance(App.GetType("LMReplacer.OcrProcessingService"),
                new object[] { new OcrService(new ServerSettings()) });
            main.GetType().GetField("_ocrProcessingService", All).SetValue(main, ocr);
            var coordinatorType = App.GetType("LMReplacer.MainPanelCoordinator");
            using (var coordinator = (IDisposable)Activator.CreateInstance(coordinatorType, new object[] { main }))
            {
                coordinatorType.GetField("_settings", All).SetValue(coordinator, new MainPanelSettings { CapturePanelPinned = false });
                var overlays = (IDictionary)Field<object>(coordinator, "_overlayForms");
                var overlayType = App.GetType("LMReplacer.MainPanelOverlayForm");
                using (var red = (Form)Activator.CreateInstance(overlayType, new object[] { coordinator, CaptureOverlayColor.Red }))
                using (var green = (Form)Activator.CreateInstance(overlayType, new object[] { coordinator, CaptureOverlayColor.Green }))
                using (var blue = (Form)Activator.CreateInstance(overlayType, new object[] { coordinator, CaptureOverlayColor.Blue }))
                {
                    overlays.Add(CaptureOverlayColor.Red, red);
                    overlays.Add(CaptureOverlayColor.Green, green);
                    overlays.Add(CaptureOverlayColor.Blue, blue);
                    foreach (var form in new[] { red, green, blue })
                    {
                        Call(form, "SetCaptureBoundsOnScreen", new Rectangle(point.X - 35, point.Y - 30, 120, 100));
                        Call(form, "ApplyLayoutLock", true);
                        Call(form, "SetOverlayOpacityPercent", 50);
                    }
                    red.Show();
                    green.Location = new Point(700, 450);
                    green.Show();
                    WindowManager.SetTopmost(red.Handle, true);
                    WindowManager.SetTopmost(green.Handle, true);
                    Application.DoEvents();
                    Rectangle redBounds = red.Bounds, greenBounds = green.Bounds;
                    bool obstructed = false;
                    try { Capture(root, point); }
                    catch (InvalidOperationException) { obstructed = true; }
                    Console.WriteLine("Visible production red overlay blocks global UIA capture: " + obstructed);

                    Func<Point, CancellationToken, Task> begin = (position, token) =>
                    {
                        object selection = Activator.CreateInstance(App.GetType("LMReplacer.PinnedTargetSelectionResult"),
                            new object[] { root, position });
                        return (Task)Call(coordinator, "CapturePinnedControlAsync", selection, token);
                    };
                    for (int repeat = 0; repeat < 3; repeat++)
                    {
                        Task task = begin(point, CancellationToken.None);
                        Check(!red.Visible && !green.Visible && !blue.Visible, "Visible RGB overlays are hidden before UIA capture");
                        Call(coordinator, "ContextMonitorTimer_Tick", coordinator, EventArgs.Empty);
                        Check(!red.Visible && !green.Visible, "Layer monitor cannot restore overlays during pin capture");
                        object response = Await(task);
                        object reference = response.GetType().GetProperty("Target").GetValue(response);
                        Check(red.Visible && green.Visible && !blue.Visible && red.Bounds == redBounds && green.Bounds == greenBounds,
                            "Capture restores only previously visible overlays with identical bounds");
                        Check(Read(reference) == "first line\r\nsecond line",
                            "Pinned text remains readable after the red overlay is restored");
                    }

                    bool failed = false;
                    try { Await(begin(new Point(-100, -100), CancellationToken.None)); }
                    catch (InvalidOperationException) { failed = true; }
                    Check(failed && red.Visible && green.Visible && !blue.Visible
                        && !Field<bool>(coordinator, "_isCapturingPinnedControl"),
                        "Failed capture restores overlays and releases the layer guard");

                    using (var cancellation = new CancellationTokenSource(10))
                    {
                        failed = false;
                        try { Await(begin(point, cancellation.Token)); }
                        catch (OperationCanceledException) { failed = true; }
                        Check(failed && red.Visible && green.Visible && !blue.Visible
                            && !Field<bool>(coordinator, "_isCapturingPinnedControl"),
                            "Canceled capture restores the exact visibility snapshot");
                    }
                    object retry = Await(begin(point, CancellationToken.None));
                    Check(retry.GetType().GetProperty("Target").GetValue(retry) != null && red.Visible,
                        "Pin capture recovers after failure and cancellation");
                    var settings = Field<MainPanelSettings>(coordinator, "_settings");
                    settings.CaptureOverlayRedEnabled = false;
                    Call(coordinator, "ApplyPanelModes");
                    Check(!red.Visible && green.Visible, "Disabling red hides only its overlay");
                    Call(coordinator, "ShowManagedForm", red);
                    Call(coordinator, "ContextMonitorTimer_Tick", coordinator, EventArgs.Empty);
                    Check(!red.Visible, "Layer and restore paths cannot show a disabled overlay");
                    red.Show();
                    Check((string)Await((Task)Call(coordinator, "CaptureVisibleTextAsync", CaptureOverlayColor.Red)) == "",
                        "Disabled red capture yields empty text even if its form was made visible");
                    red.Hide();
                    settings.CaptureOverlayRedEnabled = true;
                    Call(coordinator, "ShowManagedForm", red);
                    Check(red.Visible, "Re-enabling restores overlay availability");
                    Task closing = begin(point, Field<CancellationTokenSource>(coordinator, "_pinnedTextLifetime").Token);
                    coordinator.Dispose();
                    bool canceledOnClose = false;
                    try { Await(closing); }
                    catch (OperationCanceledException) { canceledOnClose = true; }
                    Check(canceledOnClose && !red.Visible && !green.Visible && !blue.Visible,
                        "Closing the panel cancels capture without reopening hidden overlays");
                }
            }
        }
    }

    private static void PopupText(IntPtr owner)
    {
        IntPtr popup = SendMessage(owner, 0x8005, IntPtr.Zero, IntPtr.Zero);
        IntPtr input = SendMessage(owner, 0x8006, IntPtr.Zero, IntPtr.Zero);
        long location = SendMessage(owner, 0x8007, IntPtr.Zero, IntPtr.Zero).ToInt64();
        var point = new Point((short)(location & 0xffff), (short)((location >> 16) & 0xffff));
        try
        {
            object reference = Capture(popup, point);
            Check(Read(reference) == "editable popup text", "An editable textbox in a separate owned worklist is readable");
            var worker = App.GetType("LMReplacer.PinnedControlTextWorker");
            var belongs = worker.GetMethod("BelongsTo", All);
            var element = System.Windows.Automation.AutomationElement.FromHandle(input);
            var logicalOwner = System.Windows.Automation.AutomationElement.FromHandle(owner);
            Check((bool)belongs.Invoke(null, new object[] { element, logicalOwner, popup }),
                "Native popup ancestry proves membership when the logical UIA root differs");
            Check(!(bool)belongs.Invoke(null, new object[] { element, logicalOwner, owner }),
                "A common logical owner cannot authorize a textbox in a different native window");
            bool rejected = false;
            try { Capture(owner, point); }
            catch (InvalidOperationException) { rejected = true; }
            Check(rejected, "Pointing at the owned popup cannot bind the owner's different native root");
        }
        finally { SendMessage(popup, 0x0010, IntPtr.Zero, IntPtr.Zero); }
    }

    private static void EmbeddedText(string directory, IntPtr root)
    {
        string path = Path.Combine(directory, "embedded-target.txt");
        IntPtr childWindow = IntPtr.Zero;
        using (var process = Process.Start(new ProcessStartInfo(Application.ExecutablePath,
            "--embedded-target \"" + path + "\" " + root.ToInt64()) { UseShellExecute = false }))
        {
            try
            {
                var timer = Stopwatch.StartNew();
                while (!File.Exists(path))
                {
                    if (timer.ElapsedMilliseconds > 10000 || process.HasExited) throw new Exception("Embedded target did not start.");
                    Application.DoEvents(); Thread.Sleep(10);
                }
                long[] data = File.ReadAllLines(path).Select(long.Parse).ToArray();
                childWindow = new IntPtr(data[0]);
                object target = Capture(root, new Point((int)data[1], (int)data[2]));
                Check(target != null, "Pin captures a control hosted by another process inside the selected window");
                Check((int)target.GetType().GetProperty("ProcessId").GetValue(target)
                    != (int)target.GetType().GetProperty("ElementProcessId").GetValue(target),
                    "Window and embedded element process identities are retained separately");
                Check(Read(target) == "embedded text", "Pin reads only the selected cross-process descendant");
            }
            finally
            {
                if (!process.HasExited)
                {
                    if (childWindow != IntPtr.Zero) SendMessage(childWindow, 0x0010, IntPtr.Zero, IntPtr.Zero);
                    if (!process.WaitForExit(3000)) process.Kill();
                }
            }
        }
    }

    private static int EmbeddedTarget(string path, IntPtr parent)
    {
        Application.EnableVisualStyles();
        using (var form = new Form { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false })
        using (var input = new TextBox { Multiline = true, Bounds = new Rectangle(5, 5, 140, 60), Text = "embedded text" })
        {
            form.Controls.Add(input);
            form.Shown += (s, e) =>
            {
                SetParent(form.Handle, parent);
                SetWindowLong(form.Handle, -16, (GetWindowLong(form.Handle, -16) & ~unchecked((int)0x80000000)) | 0x40000000);
                SetWindowPos(form.Handle, IntPtr.Zero, 180, 30, 170, 95, 0x0010 | 0x0020);
                Point point = input.PointToScreen(new Point(15, 15));
                PublishTargetInfo(path, new[] { form.Handle.ToInt64().ToString(), point.X.ToString(), point.Y.ToString() });
            };
            Application.Run(form);
        }
        return 0;
    }

    private sealed class DelayedTextBox : TextBox
    {
        public bool DelayNext;
        protected override void WndProc(ref System.Windows.Forms.Message message)
        {
            if (message.Msg == 0x003D && DelayNext)
            {
                DelayNext = false;
                Thread.Sleep(6500);
            }
            base.WndProc(ref message);
        }
    }

    private sealed class TargetForm : Form
    {
        public DelayedTextBox Input = new DelayedTextBox { Name = "pinnedInput", Multiline = true, Bounds = new Rectangle(20, 30, 320, 85), Text = "first line\r\nsecond line" };
        public readonly TextBox Password = new TextBox { Bounds = new Rectangle(20, 130, 320, 30), UseSystemPasswordChar = true, Text = "fixture secret" };
        public readonly Button Button = new Button { Bounds = new Rectangle(20, 180, 150, 40), Text = "button" };
        private Form _popup;
        private TextBox _popupInput;
        private DelayedTextBox _duplicateInput;
        private Form _duplicateWindow;
        public TargetForm()
        {
            Text = "Pinned text fixture";
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(130, 130, 400, 300);
            Controls.Add(Input); Controls.Add(Password); Controls.Add(Button);
        }
        protected override void WndProc(ref System.Windows.Forms.Message message)
        {
            if (message.Msg == 0x800D)
            {
                Input.Dispose();
                Input = new DelayedTextBox { Name = "changedInput", Multiline = true, Bounds = new Rectangle(20, 30, 320, 85), Text = "coordinate new target" };
                Controls.Add(Input);
                message.Result = Input.Handle;
                return;
            }
            if (message.Msg == 0x800E) { Location = new Point(Left + 80, Top + 40); return; }
            if (message.Msg == 0x8013)
            {
                _duplicateInput = new DelayedTextBox { Name = Input.Name, Multiline = true, Bounds = new Rectangle(20, 220, 320, 30), Text = "wrong candidate" };
                Controls.Add(_duplicateInput);
                message.Result = _duplicateInput.Handle;
                return;
            }
            if (message.Msg == 0x8008)
            {
                Input.Dispose();
                Input = new DelayedTextBox { Name = "pinnedInput", Multiline = true, Bounds = new Rectangle(20, 30, 320, 85), Text = "recreated text" };
                Controls.Add(Input);
                message.Result = Input.Handle;
                return;
            }
            if (message.Msg == 0x8009)
            {
                _duplicateInput = new DelayedTextBox { Name = "pinnedInput", Multiline = true, Bounds = new Rectangle(20, 220, 320, 30), Text = "wrong candidate" };
                Controls.Add(_duplicateInput);
                message.Result = _duplicateInput.Handle;
                return;
            }
            if (message.Msg == 0x800A) { _duplicateInput.Dispose(); return; }
            if (message.Msg == 0x800B) { _duplicateWindow = new TargetForm(); _duplicateWindow.Show(); return; }
            if (message.Msg == 0x800C) { _duplicateWindow.Close(); return; }
            if (message.Msg == 0x8005)
            {
                _popup = new Form { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false,
                    StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(600, 200, 300, 140) };
                _popupInput = new TextBox { Multiline = true, Bounds = new Rectangle(15, 20, 240, 90), Text = "editable popup text" };
                _popup.Controls.Add(_popupInput);
                _popup.Show(this);
                message.Result = _popup.Handle;
                return;
            }
            if (message.Msg == 0x8006) { message.Result = _popupInput.Handle; return; }
            if (message.Msg == 0x8007)
            {
                Point point = _popupInput.PointToScreen(new Point(15, 15));
                message.Result = new IntPtr((point.Y << 16) | (point.X & 0xffff));
                return;
            }
            if (message.Msg == 0x8001) { Input.Text = "edited after pin"; Button.Focus(); return; }
            if (message.Msg == 0x8002) { Input.Text = ""; return; }
            if (message.Msg == 0x8003) { Input.DelayNext = true; return; }
            if (message.Msg == 0x8004) { Input.Dispose(); return; }
            base.WndProc(ref message);
        }
    }

    private static int Target(string path)
    {
        Application.EnableVisualStyles();
        using (var form = new TargetForm())
        {
            form.Shown += (s, e) =>
            {
                var fields = new List<long> { form.Handle.ToInt64(), form.Input.Handle.ToInt64(), form.Password.Handle.ToInt64(), form.Button.Handle.ToInt64(), 0 };
                foreach (Control control in new Control[] { form.Input, form.Password, form.Button })
                {
                    Point point = control.PointToScreen(new Point(15, 12));
                    fields.Add(point.X); fields.Add(point.Y);
                }
                PublishTargetInfo(path, fields.Select(value => value.ToString()));
            };
            Application.Run(form);
        }
        return 0;
    }
}
