using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using LMReplacer;
using Newtonsoft.Json;

internal static class MainPanelButtonsContractHarness
{
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Assembly App = typeof(MainPanelSettings).Assembly;
    private static int checks;
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr handle, int index);

    private static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        checks++;
    }
    private static object Call(object o, string name, params object[] args)
    {
        try { return o.GetType().GetMethod(name, All).Invoke(o, args); }
        catch (TargetInvocationException ex) { throw ex.InnerException; }
    }
    private static T Field<T>(object o, string name) => (T)o.GetType().GetField(name, All).GetValue(o);
    private static void Set(object o, string name, object value) => o.GetType().GetField(name, All).SetValue(o, value);
    private static object New(string name, params object[] args) => Activator.CreateInstance(App.GetType("LMReplacer." + name), All, null, args, null);
    private static T Pump<T>(Task<T> task)
    {
        var watch = Stopwatch.StartNew();
        while (!task.IsCompleted)
        {
            if (watch.ElapsedMilliseconds > 10000) throw new TimeoutException("Test operation exceeded 10s.");
            Application.DoEvents();
            Thread.Sleep(5);
        }
        return task.GetAwaiter().GetResult();
    }

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--target") return Target(args[1]);
        try
        {
            ContractTestRuntime.Verify();
            string root = Path.GetFullPath(args[0]).TrimEnd('\\') + "\\";
            if (!Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory).StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new Exception("Harness must execute in its isolated directory.");
            Application.EnableVisualStyles();
            Settings();
            ManualPromptSelection();
            ButtonAppearanceSettings();
            PerButtonClickSettings();
            SettingsUi();
            PromptEditorNavigation();
            MenuCaptureLifecycle();
            MessageDialogChecks.Run(Check);
            if (args.Length < 2 || args[1] != "--ui-only") Windows(root);
            Console.WriteLine("Main panel contracts passed: " + checks + " checks.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static void Settings()
    {
        var service = new MainPanelSettingsService();
        File.WriteAllText(MainPanelSettingsService.SettingsFilePath, "{\"ShowRgb\":false}");
        var old = service.Load();
        Check(old.CaptureOverlayRedEnabled && old.CaptureOverlayGreenEnabled && old.CaptureOverlayBlueEnabled, "Older settings keep RGB overlays enabled");
        Check(!old.GetButtonAppearance(MainPanelMenuButton.Ocr).LeftClickThrough, "Missing button settings default to blocking external click relay");
        Check(old.LayoutLocked, "Missing layout mode defaults to locked independently of pin state");
        Check(!old.IsColorButtonVisible(CaptureOverlayColor.Red) && !old.IsColorButtonVisible(CaptureOverlayColor.Blue), "Legacy RGB false inherited");
        File.WriteAllText(MainPanelSettingsService.SettingsFilePath, "{}");
        Check(service.Load().IsColorButtonVisible(CaptureOverlayColor.Green), "Missing RGB settings retain visible buttons");
        File.WriteAllText(MainPanelSettingsService.SettingsFilePath,
            "{\"ShowGreen\":true,\"CaptureOverlayRedButtonPosition\":4,\"CaptureOverlayGreenButtonPosition\":999}");
        var legacy = service.Load();
        service.SaveOrThrow(legacy);
        Check(legacy.ShowGreen == true && !File.ReadAllText(MainPanelSettingsService.SettingsFilePath).Contains("ButtonPosition"),
            "Obsolete corner-scanner settings are ignored on load and removed on save");
        var settings = new MainPanelSettings { ShowRed = false, ShowGreen = true, ShowBlue = false };
        service.SaveOrThrow(settings);
        var loaded = service.Load();
        Check(loaded.ShowRed == false && loaded.ShowGreen == true && loaded.ShowBlue == false && loaded.ShowRgb == true,
            "Independent visibility round trip: " + loaded.ShowRed + "/" + loaded.ShowGreen + "/" + loaded.ShowBlue + "/" + loaded.ShowRgb);
        var provider = App.GetType("LMReplacer.DefaultSettingsProvider").GetProperty("Instance", BindingFlags.Public | BindingFlags.Static).GetValue(null);
        var preserved = (MainPanelSettings)Call(provider, "CreateMainPanelSettings", null, loaded);
        Check(preserved.ShowGreen == true && preserved.ShowBlue == false, "Default refresh preserves local options");
        Check(loaded.MenuButtonOrder.Count == 17 && loaded.DetachedButtons.Count == 0, "Old layout gets complete default order and no floating buttons");
        loaded.MenuButtonOrder = new List<MainPanelMenuButton> { MainPanelMenuButton.Stt, MainPanelMenuButton.Stt, (MainPanelMenuButton)999 };
        loaded.LayoutLocked = false;
        loaded.SetButtonAppearance(new MainPanelButtonAppearance { Button = MainPanelMenuButton.Ocr, LeftClickThrough = true });
        loaded.CaptureOverlayRedEnabled = false;
        loaded.CaptureOverlayBlueEnabled = false;
        loaded.CapturePanelPinned = true;
        loaded.DetachedButtons = new List<MainPanelDetachedButton> { null,
            new MainPanelDetachedButton { Button = MainPanelMenuButton.Ocr, X = 530, Y = 210, Width = 51, Height = 24 },
            new MainPanelDetachedButton { Button = (MainPanelMenuButton)999 } };
        service.SaveOrThrow(loaded);
        loaded = service.Load();
        Check(!loaded.CaptureOverlayRedEnabled && loaded.CaptureOverlayGreenEnabled && !loaded.CaptureOverlayBlueEnabled, "RGB use flags round trip independently");
        Check(loaded.GetButtonAppearance(MainPanelMenuButton.Ocr).LeftClickThrough
            && !loaded.GetButtonAppearance(MainPanelMenuButton.AutoSelect).LeftClickThrough, "Opt-in click relay round trips independently through the settings service");
        Check(!loaded.LayoutLocked && loaded.CapturePanelPinned, "Layout lock and target pin persist independently");
        Check(loaded.MenuButtonOrder[0] == MainPanelMenuButton.Stt && loaded.MenuButtonOrder.Distinct().Count() == 17, "Menu order persists and invalid/duplicate IDs normalize");
        Check(loaded.DetachedButtons.Count == 1 && loaded.DetachedButtons[0].X == 530 && loaded.DetachedButtons[0].Y == 210 && loaded.DetachedButtons[0].Width == 51 && loaded.DetachedButtons[0].Height == 24, "Floating layout round trip");
        preserved = (MainPanelSettings)Call(provider, "CreateMainPanelSettings", null, loaded);
        Check(!preserved.CaptureOverlayRedEnabled && preserved.CaptureOverlayGreenEnabled && !preserved.CaptureOverlayBlueEnabled, "Default refresh retains RGB use flags");
        Check(preserved.GetButtonAppearance(MainPanelMenuButton.Ocr).LeftClickThrough
            && !preserved.GetButtonAppearance(MainPanelMenuButton.AutoSelect).LeftClickThrough, "Default refresh retains independent click relay options");
        Check(!preserved.LayoutLocked && preserved.CapturePanelPinned, "Default refresh preserves independent dock and pin modes");
        Check(preserved.MenuButtonOrder[0] == MainPanelMenuButton.Stt && preserved.DetachedButtons.Single().Button == MainPanelMenuButton.Ocr && preserved.DetachedButtons[0].Width == 51 && preserved.DetachedButtons[0].Height == 24, "Default refresh preserves custom layout");
    }

    private static void ButtonAppearanceSettings()
    {
        Check((int)MainPanelButtonTextColor.Black == 0 && (int)MainPanelButtonTextColor.Gray == 1
            && (int)MainPanelButtonTextColor.White == 2, "Existing text color identities stay compatible");
        foreach (var color in new[] { MainPanelButtonTextColor.Red, MainPanelButtonTextColor.Blue, MainPanelButtonTextColor.Green })
        {
            var colorService = new MainPanelSettingsService();
            var colored = new MainPanelSettings();
            colored.SetButtonAppearance(new MainPanelButtonAppearance { Button = MainPanelMenuButton.Ocr, TextColor = color });
            colorService.SaveOrThrow(colored);
            Check(colorService.Load().GetButtonAppearance(MainPanelMenuButton.Ocr).TextColor == color, "Text color persists: " + color);
        }

        var service = new MainPanelSettingsService();
        var settings = new MainPanelSettings { ManualPromptCount = 4 };
        Check(settings.GetButtonAppearance(MainPanelMenuButton.Ocr).BackgroundArgb == null
            && !settings.GetButtonAppearance(MainPanelMenuButton.Ocr).TransparentBackground,
            "Older settings keep their original opaque background");
        var appearance = new MainPanelButtonAppearance { Button = MainPanelMenuButton.Ocr,
            TransparentBackground = true, BackgroundArgb = Color.SteelBlue.ToArgb(), TextColor = MainPanelButtonTextColor.White };
        settings.SetButtonAppearance(appearance);
        appearance.TextColor = MainPanelButtonTextColor.Black;
        service.SaveOrThrow(settings);
        var loaded = service.Load();
        var actual = loaded.GetButtonAppearance(MainPanelMenuButton.Ocr);
        Check(actual.TransparentBackground && actual.BackgroundArgb == Color.SteelBlue.ToArgb()
            && actual.TextColor == MainPanelButtonTextColor.White, "Per-button color settings round trip without sharing mutable inputs");
        var copy = (MainPanelSettings)Call(loaded, "Copy");
        copy.ButtonAppearances[0].TransparentBackground = false;
        Check(loaded.ButtonAppearances[0].TransparentBackground, "Candidate appearance changes cannot mutate live settings before save");
        var provider = App.GetType("LMReplacer.DefaultSettingsProvider").GetProperty("Instance", BindingFlags.Public | BindingFlags.Static).GetValue(null);
        var refreshed = (MainPanelSettings)Call(provider, "CreateMainPanelSettings", null, loaded);
        Check(refreshed.GetButtonAppearance(MainPanelMenuButton.Ocr).TextColor == MainPanelButtonTextColor.White
            && !ReferenceEquals(refreshed.ButtonAppearances[0], loaded.ButtonAppearances[0]), "Default refresh clones local button colors");
        loaded.ButtonAppearances.Add(null);
        loaded.ButtonAppearances.Add(new MainPanelButtonAppearance { Button = (MainPanelMenuButton)999 });
        loaded.ButtonAppearances.Add(new MainPanelButtonAppearance { Button = MainPanelMenuButton.Ocr });
        loaded.ButtonAppearances.Add(new MainPanelButtonAppearance { Button = MainPanelMenuButton.Stt, BackgroundArgb = 0x123456,
            TextColor = (MainPanelButtonTextColor)999 });
        service.SaveOrThrow(loaded);
        loaded = service.Load();
        Check(loaded.ButtonAppearances.Count == 2 && loaded.GetButtonAppearance(MainPanelMenuButton.Stt).TextColor == null
            && loaded.GetButtonAppearance(MainPanelMenuButton.Stt).BackgroundArgb == Color.FromArgb(0x12, 0x34, 0x56).ToArgb(),
            "Malformed button IDs, duplicates, text enums and alpha normalize through settings persistence");
        loaded.SetButtonAppearance(new MainPanelButtonAppearance { Button = MainPanelMenuButton.ManualPrompt4, TextColor = MainPanelButtonTextColor.Gray });
        loaded.SetMenuButtonVisible(MainPanelMenuButton.ManualPrompt2, false);
        Check(loaded.GetButtonAppearance(MainPanelMenuButton.ManualPrompt3).TextColor == MainPanelButtonTextColor.Gray
            && loaded.GetButtonAppearance(MainPanelMenuButton.ManualPrompt4).TextColor == null, "Manual-slot removal compacts color identity with prompt identity");
        var coordinator = FormatterServices.GetUninitializedObject(App.GetType("LMReplacer.MainPanelCoordinator"));
        Set(coordinator, "_settings", loaded);
        Set(coordinator, "_settingsService", service);
        // A directory occupying the settings destination makes the real atomic save fail.
        string file = MainPanelSettingsService.SettingsFilePath;
        File.Delete(file);
        Directory.CreateDirectory(file);
        try
        {
            bool failed = false;
            try { Call(coordinator, "SetMenuButtonAppearance", new MainPanelButtonAppearance { Button = MainPanelMenuButton.Ocr, TextColor = MainPanelButtonTextColor.Black }); }
            catch (IOException) { failed = true; }
            catch (UnauthorizedAccessException) { failed = true; }
            Check(failed && ReferenceEquals(Field<MainPanelSettings>(coordinator, "_settings"), loaded)
                && loaded.GetButtonAppearance(MainPanelMenuButton.Ocr).TextColor == MainPanelButtonTextColor.White,
                "Failed appearance save surfaces the error and preserves the current settings");
        }
        finally { Directory.Delete(file); service.SaveOrThrow(loaded); }
        Call(coordinator, "SetMenuButtonAppearance", new MainPanelButtonAppearance { Button = MainPanelMenuButton.Ocr, TextColor = MainPanelButtonTextColor.Black });
        Check(!ReferenceEquals(Field<MainPanelSettings>(coordinator, "_settings"), loaded)
            && service.Load().GetButtonAppearance(MainPanelMenuButton.Ocr).TextColor == MainPanelButtonTextColor.Black,
            "Appearance save recovers after failure and commits through the production coordinator");
    }

    private static void PerButtonClickSettings()
    {
        var service = new MainPanelSettingsService();
        File.WriteAllText(MainPanelSettingsService.SettingsFilePath,
            "{\"LeftClickThrough\":true,\"ManualPromptCount\":4,\"ButtonAppearances\":["
            + "{\"Button\":7,\"TextColor\":3,\"TransparentBackground\":true},"
            + "{\"Button\":0,\"LeftClickThrough\":true},"
            + "{\"Button\":999,\"LeftClickThrough\":true}]}");
        var loaded = service.Load();
        Check(!loaded.GetButtonAppearance(MainPanelMenuButton.Ocr).LeftClickThrough
            && !loaded.GetButtonAppearance(MainPanelMenuButton.Red).LeftClickThrough,
            "Old global true does not authorize relay on unrelated buttons or color-only records");
        Check(loaded.GetButtonAppearance(MainPanelMenuButton.AutoSelect).LeftClickThrough,
            "Explicit button opt-in is retained while the old global flag is ignored");
        Check(loaded.ButtonAppearances.Count == 2, "Invalid button IDs cannot create relay permissions");
        service.SaveOrThrow(loaded);
        Check(Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(MainPanelSettingsService.SettingsFilePath))["LeftClickThrough"] == null,
            "Saving removes the obsolete root relay flag");
        var copy = (MainPanelSettings)Call(loaded, "Copy");
        copy.ButtonAppearances.Single(item => item.Button == MainPanelMenuButton.AutoSelect).LeftClickThrough = false;
        Check(loaded.GetButtonAppearance(MainPanelMenuButton.AutoSelect).LeftClickThrough,
            "Copied button flags do not mutate the live settings");
        var coordinator = FormatterServices.GetUninitializedObject(App.GetType("LMReplacer.MainPanelCoordinator"));
        Set(coordinator, "_settings", loaded);
        Set(coordinator, "_settingsService", service);
        Call(coordinator, "SetLeftClickThrough", MainPanelMenuButton.Ocr, true);
        var current = Field<MainPanelSettings>(coordinator, "_settings");
        Check(current.GetButtonAppearance(MainPanelMenuButton.Ocr).LeftClickThrough
            && current.GetButtonAppearance(MainPanelMenuButton.Ocr).TransparentBackground
            && current.GetButtonAppearance(MainPanelMenuButton.Ocr).TextColor == MainPanelButtonTextColor.Red,
            "Relay update preserves the same button's existing colors and transparency");
        Check(current.GetButtonAppearance(MainPanelMenuButton.AutoSelect).LeftClickThrough
            && !current.GetButtonAppearance(MainPanelMenuButton.Green).LeftClickThrough,
            "Enabling OCR leaves other buttons' different choices unchanged");
        var colorOnly = current.GetButtonAppearance(MainPanelMenuButton.Ocr);
        colorOnly.TextColor = MainPanelButtonTextColor.Blue;
        Call(coordinator, "SetMenuButtonAppearance", colorOnly);
        Check(service.Load().GetButtonAppearance(MainPanelMenuButton.Ocr).LeftClickThrough,
            "Changing color retains the button's relay selection");
        Call(coordinator, "SetLeftClickThrough", MainPanelMenuButton.Ocr, false);
        current = Field<MainPanelSettings>(coordinator, "_settings");
        Check(!current.GetButtonAppearance(MainPanelMenuButton.Ocr).LeftClickThrough
            && current.GetButtonAppearance(MainPanelMenuButton.AutoSelect).LeftClickThrough,
            "Blocking OCR leaves Auto opted in");
        using (var locked = File.Open(MainPanelSettingsService.SettingsFilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Call(coordinator, "SetLeftClickThrough", MainPanelMenuButton.Ocr, false);
            Check(ReferenceEquals(current, Field<MainPanelSettings>(coordinator, "_settings")),
                "Repeating an unchanged button choice performs no save");
            bool failed = false;
            try { Call(coordinator, "SetLeftClickThrough", MainPanelMenuButton.Ocr, true); }
            catch (IOException) { failed = true; }
            Check(failed && ReferenceEquals(current, Field<MainPanelSettings>(coordinator, "_settings"))
                && !current.GetButtonAppearance(MainPanelMenuButton.Ocr).LeftClickThrough,
                "Failed relay save is visible and preserves the live selection");
        }
        Check(!service.Load().GetButtonAppearance(MainPanelMenuButton.Ocr).LeftClickThrough,
            "Failed relay save also preserves the persisted selection");
        Call(coordinator, "SetLeftClickThrough", MainPanelMenuButton.Ocr, true);
        loaded = service.Load();
        Check(loaded.GetButtonAppearance(MainPanelMenuButton.Ocr).LeftClickThrough
            && loaded.GetButtonAppearance(MainPanelMenuButton.AutoSelect).LeftClickThrough,
            "Relay save recovers after the file is unlocked");
        loaded.SetMenuButtonVisible(MainPanelMenuButton.Ocr, false);
        loaded.SetMenuButtonVisible(MainPanelMenuButton.Ocr, true);
        Check(loaded.GetButtonAppearance(MainPanelMenuButton.Ocr).LeftClickThrough,
            "Hiding and readding a named action retains its own options");
        loaded.SetButtonAppearance(new MainPanelButtonAppearance { Button = MainPanelMenuButton.ManualPrompt4,
            LeftClickThrough = true, TextColor = MainPanelButtonTextColor.Green });
        loaded.SetMenuButtonVisible(MainPanelMenuButton.ManualPrompt2, false);
        Check(loaded.GetButtonAppearance(MainPanelMenuButton.ManualPrompt3).LeftClickThrough
            && loaded.GetButtonAppearance(MainPanelMenuButton.ManualPrompt3).TextColor == MainPanelButtonTextColor.Green
            && !loaded.GetButtonAppearance(MainPanelMenuButton.ManualPrompt4).LeftClickThrough,
            "Manual-slot removal compacts all options together and leaves the new tail blocked");
        service.SaveOrThrow(loaded);
        var provider = App.GetType("LMReplacer.DefaultSettingsProvider").GetProperty("Instance", BindingFlags.Public | BindingFlags.Static).GetValue(null);
        var refreshed = (MainPanelSettings)Call(provider, "CreateMainPanelSettings", null, service.Load());
        Check(refreshed.GetButtonAppearance(MainPanelMenuButton.ManualPrompt3).LeftClickThrough
            && refreshed.GetButtonAppearance(MainPanelMenuButton.Ocr).LeftClickThrough
            && !refreshed.GetButtonAppearance(MainPanelMenuButton.Blue).LeftClickThrough,
            "Save/load/default refresh retains independent manual and named button flags");
        bool invalid = false;
        try { Call(coordinator, "SetLeftClickThrough", (MainPanelMenuButton)999, true); }
        catch (ArgumentOutOfRangeException) { invalid = true; }
        Check(invalid, "An invalid button ID cannot authorize external input");
    }

    private static void ManualPromptSelection()
    {
        var coordinator = FormatterServices.GetUninitializedObject(App.GetType("LMReplacer.MainPanelCoordinator"));
        var service = new MainPanelSettingsService();
        Set(coordinator, "_settingsService", service);
        var overlays = coordinator.GetType().GetField("_overlayForms", All);
        overlays.SetValue(coordinator, Activator.CreateInstance(overlays.FieldType));
        foreach (int? count in new int?[] { null, -1, 0, 1, 2, 3, 4, 9, 10, 99 })
        foreach (int index in new[] { -1, 0, 1, 2, 3, 8, 9, 10 })
        {
            var settings = new MainPanelSettings { ManualPromptCount = count, ManualPromptId = "primary", LastPromptId = "last" };
            Set(coordinator, "_settings", settings);
            string before = JsonConvert.SerializeObject(settings);
            File.WriteAllText(MainPanelSettingsService.SettingsFilePath, before);
            Call(coordinator, "ManualPromptSelectionChanged", index, " selected ");
            int slots = count == null ? 1 : count < 0 ? 0 : count > 10 ? 10 : count.Value;
            if (index < 0 || index >= slots)
            {
                Check(JsonConvert.SerializeObject(settings) == before && File.ReadAllText(MainPanelSettingsService.SettingsFilePath) == before, "Invalid selection leaves live and persisted settings untouched");
                continue;
            }
            var expected = Enumerable.Repeat("primary", slots).ToArray();
            expected[index] = "selected";
            Check(settings.ManualPromptIds.SequenceEqual(expected), "Legacy selection fills slots and trims saved IDs");
            Check(settings.ManualPromptId == " selected " && settings.LastPromptId == " selected ", "Selected slot sets primary and last ID without changing legacy whitespace");
            var loaded = service.Load();
            Check(loaded.ManualPromptIds.SequenceEqual(expected) && loaded.ManualPromptId == settings.ManualPromptId, "Selection round trip preserves slots and primary");
            string saved = File.ReadAllText(MainPanelSettingsService.SettingsFilePath);
            Call(coordinator, "ManualPromptSelectionChanged", index, " selected ");
            Check(File.ReadAllText(MainPanelSettingsService.SettingsFilePath) == saved, "Repeated selection has identical persisted content");
        }
        foreach (string selected in new[] { null, "", " ", "NoNe" })
        {
            var settings = new MainPanelSettings { ManualPromptCount = 2, ManualPromptId = "primary", LastPromptId = "last", ManualPromptIds = new List<string> { " first ", null, "ignored" } };
            Set(coordinator, "_settings", settings);
            Call(coordinator, "ManualPromptSelectionChanged", 1, selected);
            Check(settings.ManualPromptIds.SequenceEqual(new[] { "first", selected == "NoNe" ? selected : "" }), "Blank and none slot selection keep distinct meanings");
            Check(settings.ManualPromptId == (selected == "NoNe" ? selected : "primary") && settings.LastPromptId == settings.ManualPromptId, "Blank slot retains primary while none replaces it");
        }
        Set(coordinator, "_settings", null);
        string previous = File.ReadAllText(MainPanelSettingsService.SettingsFilePath);
        Call(coordinator, "ManualPromptSelectionChanged", 0, "ignored");
        Check(File.ReadAllText(MainPanelSettingsService.SettingsFilePath) == previous, "Missing selection state does not write settings");

        var state = new MainPanelSettings { ManualPromptCount = 2, ManualPromptId = "primary", LastPromptId = "last", ManualPromptIds = new List<string> { "FIRST", "second" } };
        Set(coordinator, "_settings", state);
        object userLock = new object();
        Set(coordinator, "_userActionLock", userLock);
        Set(coordinator, "_sttOperationController", New("MainPanelSttOperationController", userLock));
        Set(coordinator, "_promptRunner", FormatterServices.GetUninitializedObject(typeof(SttPromptRunner)));
        using (var panel = (Form)New("MainPanelControlForm", coordinator))
        {
            Set(coordinator, "_controlForm", panel);
            var first = new PromptItem { Title = "First" };
            var second = new PromptItem { Title = "Second" };
            SettingsService.Instance.SavePrompts(new List<PromptItem> { first, second });
            state.ManualPromptIds = new List<string> { first.Id.ToString().ToUpperInvariant(), second.Id.ToString() };
            service.SaveOrThrow(state);
            previous = File.ReadAllText(MainPanelSettingsService.SettingsFilePath);
            Call(coordinator, "RefreshPromptItems");
            Check(File.ReadAllText(MainPanelSettingsService.SettingsFilePath) == previous && state.ManualPromptId == "primary", "Case-only selection refresh does not persist or change primary");
            SettingsService.Instance.SavePrompts(new List<PromptItem> { second });
            Call(coordinator, "RefreshPromptItems");
            Check(state.ManualPromptIds.All(id => id == second.Id.ToString()) && state.ManualPromptId == second.Id.ToString(), "Removed selected prompt falls back to available choice and updates primary");
            var loaded = service.Load();
            Check(loaded.ManualPromptIds.SequenceEqual(state.ManualPromptIds) && loaded.LastPromptId == state.ManualPromptId, "Effective selection refresh is persisted; live=" + string.Join(",", state.ManualPromptIds)
                + "; loaded=" + string.Join(",", loaded.ManualPromptIds) + "; primary=" + state.ManualPromptId + "; last=" + loaded.LastPromptId);
        }
    }

    private static void SettingsUi()
    {
        using (var form = new SettingForm())
        {
            foreach (string name in new[] { "Auto", "Red", "Green", "Blue", "OCR", "STT" })
            {
                var combo = Field<ComboBox>(form, "cmbPosition" + name);
                Check(combo.Items.Count == 2 && combo.DropDownStyle == ComboBoxStyle.DropDownList && combo.Items[0].ToString() == "버튼 사용 않음", "Panel combo options " + name);
            }
            foreach (string name in new[] { "Red", "Green", "Blue" })
                Check(form.GetType().GetField("cmbBtn" + name, All) == null, "Removed corner-scanner setting " + name);
            var settings = new MainPanelSettings { ShowRed = false, ShowGreen = true, ShowBlue = false,
                ShowAutoSelect = false, ShowOcr = false, ShowStt = true,
                CaptureOverlayRedEnabled = false, CaptureOverlayGreenEnabled = true, CaptureOverlayBlueEnabled = false };
            Call(form, "LoadMainPanelLayoutSettingsIntoControls", settings);
            Check(Field<ComboBox>(form, "cmbPositionRed").SelectedIndex == 0 && Field<ComboBox>(form, "cmbPositionGreen").SelectedIndex == 1, "Load independent combo state");
            Check(!Field<CheckBox>(form, "cbxRedOverlayUse").Checked && Field<CheckBox>(form, "cbxGreenOverlayUse").Checked
                && !Field<CheckBox>(form, "cbxBlueOverlayUse").Checked, "RGB use checkboxes load independent settings");
            Field<CheckBox>(form, "cbxGreenOverlayUse").Checked = false;
            var edited = new MainPanelSettings();
            Call(form, "SaveMainPanelButtonControls", edited);
            Check(!edited.CaptureOverlayRedEnabled && !edited.CaptureOverlayGreenEnabled && !edited.CaptureOverlayBlueEnabled,
                "Unchecked RGB use controls write disabled settings");
            Field<ComboBox>(form, "cmbPositionGreen").SelectedIndex = 0;
            Check(!Field<CheckBox>(form, "checkBoxRGB").Checked, "RGB aggregate clears on last color disabled");
            Field<CheckBox>(form, "checkBoxRGB").Checked = true;
            Check(Field<ComboBox>(form, "cmbPositionRed").SelectedIndex == 1 && Field<ComboBox>(form, "cmbPositionBlue").SelectedIndex == 1, "Legacy RGB checkbox enables all colors");
            Field<ComboBox>(form, "cmbPositionAuto").SelectedIndex = 1;
            Check(Field<CheckBox>(form, "checkBoxAutoSelect").Checked, "Combo and checkbox synchronize");
            var saved = new MainPanelSettings();
            Call(form, "SaveMainPanelLayoutSettingsFromControls", saved);
            Check(saved.ShowRed == true && saved.ShowGreen == true && saved.ShowAutoSelect == true, "UI saves button state");
            Check(Field<NumericUpDown>(form, "numericUpDownManual").Maximum == 10, "Settings UI supports ten manual slots");
            var panelUpdate = new MainPanelSettings { ShowOcr = false, ShowRed = false, ManualPromptCount = 2 };
            Call(form, "RefreshMainPanelButtonSettings", panelUpdate);
            Check(Field<ComboBox>(form, "cmbPositionOCR").SelectedIndex == 0
                && Field<ComboBox>(form, "cmbPositionRed").SelectedIndex == 0
                && Field<NumericUpDown>(form, "numericUpDownManual").Value == 2, "Panel edits synchronize an already-open SettingForm");
            var prompt = new PromptItem { Id = Guid.NewGuid(), Title = "Example", IsAutoTarget = true };
            Set(form, "_mainPanelSettings", new MainPanelSettings { ManualPromptCount = 1, ManualPromptIds = new List<string> { prompt.Id.ToString() } });
            Check((string)Call(form, "GetPromptListDisplayTitle", prompt) == "Mainpanel_자동_Example", "Visible manual prompt gets prefix");
            Check(prompt.Title == "Example", "Prefix does not mutate title");
            prompt.Title = "Mainpanel_Example";
            Check((string)Call(form, "GetPromptListDisplayTitle", prompt) == "Mainpanel_Example", "Existing prefix is not duplicated");
            prompt.Title = "Example";
            Field<MainPanelSettings>(form, "_mainPanelSettings").ManualPromptCount = 0;
            Check((string)Call(form, "GetPromptListDisplayTitle", prompt) == "자동_Example", "Hidden rows remove prefix");
        }
    }

    private static void PromptEditorNavigation()
    {
        SettingsService.Instance.SaveServerSettings(new ServerSettings { PromptHubUrl = "", ApiKey = null, OcrApiKey = null });
        var first = new PromptItem { Title = "Same title", Prompt = "first prompt body" };
        var second = new PromptItem { Title = "Same title", Prompt = "second prompt body" };
        SettingsService.Instance.SavePrompts(new List<PromptItem> { first, second });
        new MainPanelSettingsService().SaveOrThrow(new MainPanelSettings { ManualPromptCount = 2,
            ManualPromptIds = new List<string> { first.Id.ToString(), second.Id.ToString() },
            ShowAutoSelect = false, ShowRgb = false, ShowOcr = false, ShowStt = false,
            CaptureOverlayRedEnabled = false, CaptureOverlayGreenEnabled = false, CaptureOverlayBlueEnabled = false });
        using (var main = new Form1("guest", false, false))
        {
            Set(main, "_currentServerSettings", new ServerSettings { PromptHubUrl = "" });
            Set(main, "_ocrProcessingService", New("OcrProcessingService", new OcrService(new ServerSettings())));
            using (var coordinator = (IDisposable)New("MainPanelCoordinator", main))
            {
                Set(main, "_mainPanelCoordinator", coordinator);
                try
                {
                    Call(coordinator, "Show");
                    var panel = Field<Form>(coordinator, "_controlForm");
                    var selectors = ((System.Collections.IEnumerable)Field<object>(panel, "_promptSelectors")).Cast<Control>().ToArray();
                    var context = Field<ContextMenuStrip>(panel, "_menuContext");
                    Action<int> edit = slot =>
                    {
                        context.Show(selectors[slot], new Point(5, 5));
                        context.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "프롬프트 편집").PerformClick();
                        context.Close();
                        Application.DoEvents();
                    };
                    string saved = File.ReadAllText(SettingsService.PromptsFilePath);
                    edit(1);
                    var editor = Field<SettingForm>(main, "_settingsFormInstance");
                    Check(editor != null && editor.Visible && Field<PromptItem>(editor, "_currentItem").Id == second.Id &&
                        Field<TextBox>(editor, "txtPrompt").Text == second.Prompt,
                        "Production menu/coordinator opens the editor on the clicked prompt by ID despite duplicate titles");
                    Check(Field<TabControl>(editor, "tabControl1").SelectedIndex == 0,
                        "Prompt editing opens the prompt tab");
                    Field<TextBox>(editor, "txtPrompt").Text = "unsaved editor text";
                    edit(1);
                    Check(ReferenceEquals(editor, Field<SettingForm>(main, "_settingsFormInstance")) &&
                        Field<TextBox>(editor, "txtPrompt").Text == "unsaved editor text",
                        "Repeated editing reuses the settings window without resetting same-prompt edits");
                    Field<TabControl>(editor, "tabControl1").SelectedIndex = 2;
                    editor.WindowState = FormWindowState.Minimized;
                    edit(0);
                    Check(ReferenceEquals(editor, Field<SettingForm>(main, "_settingsFormInstance")) &&
                        editor.WindowState != FormWindowState.Minimized && Field<PromptItem>(editor, "_currentItem").Id == first.Id &&
                        Field<TabControl>(editor, "tabControl1").SelectedIndex == 0 && Field<TextBox>(editor, "txtPrompt").Text == first.Prompt,
                        "Editing another button restores the minimized existing editor and selects its prompt");
                    Check(!(bool)Call(editor, "SelectPrompt", Guid.NewGuid()) && !(bool)Call(editor, "SelectPrompt", Guid.Empty) &&
                        Field<PromptItem>(editor, "_currentItem").Id == first.Id,
                        "Missing or empty prompt IDs leave the current editor selection untouched");
                    bool missing = false;
                    try { Call(coordinator, "EditPrompt", Guid.NewGuid()); }
                    catch (InvalidOperationException) { missing = true; }
                    Check(missing && Field<PromptItem>(editor, "_currentItem").Id == first.Id,
                        "An invalid edit request surfaces an error instead of selecting a different prompt");
                    Check(File.ReadAllText(SettingsService.PromptsFilePath) == saved,
                        "Editor navigation never saves prompt changes");
                    editor.Close();
                    edit(1);
                    var reopened = Field<SettingForm>(main, "_settingsFormInstance");
                    Check(!ReferenceEquals(editor, reopened) && reopened.Visible && Field<PromptItem>(reopened, "_currentItem").Id == second.Id,
                        "Editing after settings close creates a fresh editor at the requested prompt");
                    reopened.Close();
                }
                finally
                {
                    Field<SettingForm>(main, "_settingsFormInstance")?.Close();
                    Call(coordinator, "RequestClose", false);
                }
            }
        }
    }

    private static void MenuCaptureLifecycle()
    {
        var coordinator = FormatterServices.GetUninitializedObject(App.GetType("LMReplacer.MainPanelCoordinator"));
        var settings = new MainPanelSettings
        {
            CapturePanelPinned = true,
            LayoutLocked = false,
            DetachedButtons = new List<MainPanelDetachedButton>
            {
                new MainPanelDetachedButton { Button = MainPanelMenuButton.Ocr, X = 520, Y = 250 },
                new MainPanelDetachedButton { Button = MainPanelMenuButton.Stt, X = 520, Y = 310 }
            }
        };
        object userLock = new object();
        Set(coordinator, "_userActionLock", userLock);
        Set(coordinator, "_sttOperationController", New("MainPanelSttOperationController", userLock));
        Set(coordinator, "_promptRunner", FormatterServices.GetUninitializedObject(typeof(SttPromptRunner)));
        Set(coordinator, "_settings", settings);
        var service = new MainPanelSettingsService();
        service.SaveOrThrow(settings);
        Set(coordinator, "_settingsService", service);
        Set(coordinator, "_externalTargetTracker", New("MainPanelExternalTargetTracker"));
        Set(coordinator, "_windowLayerController", New("MainPanelWindowLayerController", New("MainPanelPinnedTargetResolver")));
        Set(coordinator, "_captureHiddenMenuForms", new List<Form>());
        var overlayField = coordinator.GetType().GetField("_overlayForms", All);
        overlayField.SetValue(coordinator, Activator.CreateInstance(overlayField.FieldType));
        using (var panel = (Form)New("MainPanelControlForm", coordinator))
        {
            Set(coordinator, "_controlForm", panel);
            panel.Bounds = new Rectangle(50, 50, 180, 300);
            var state = New("MainPanelViewState");
            state.GetType().GetProperty("IsPinned").SetValue(state, false);
            state.GetType().GetProperty("IsLayoutLocked").SetValue(state, false);
            state.GetType().GetProperty("DetachedButtons").SetValue(state, settings.DetachedButtons);
            Call(panel, "ApplyViewState", state);
            panel.Show();
            Application.DoEvents();
            var forms = ((IEnumerable<Form>)Call(panel, "GetDetachedMenuForms")).ToArray();
            foreach (var form in forms) form.Show();
            Application.DoEvents();
            var order = MainPanelSettings.NormalizeMenuButtonOrder(new[] { MainPanelMenuButton.Stt });
            bool saveFailed = false;
            bool lockFailed = false;
            using (var locked = File.Open(MainPanelSettingsService.SettingsFilePath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                try { Call(coordinator, "UpdateMenuLayout", order, settings.DetachedButtons); }
                catch (IOException) { saveFailed = true; }
                try { Call(coordinator, "ToggleLayoutLock"); }
                catch (IOException) { lockFailed = true; }
            }
            Check(saveFailed, "Locked settings file exposes the menu save error");
            Check(lockFailed && !Field<MainPanelSettings>(coordinator, "_settings").LayoutLocked && !service.Load().LayoutLocked,
                "Failed mode save leaves both the live and persisted layout unlocked");
            Check(ReferenceEquals(Field<MainPanelSettings>(coordinator, "_settings"), settings)
                && ((IEnumerable<Form>)Call(panel, "GetDetachedMenuForms")).Count() == 8, "Failed menu save preserves live state and windows");
            Call(coordinator, "UpdateMenuLayout", order, settings.DetachedButtons);
            Check(service.Load().MenuButtonOrder.First() == MainPanelMenuButton.Stt, "Menu save recovers after file unlock");
            Call(coordinator, "ToggleLayoutLock");
            Check(service.Load().LayoutLocked && service.Load().CapturePanelPinned,
                "Docking persists the lock while retaining the target pin");
            ((Task)Call(coordinator, "TogglePinnedAsync")).GetAwaiter().GetResult();
            Check(service.Load().LayoutLocked && !service.Load().CapturePanelPinned,
                "Unpinning the target leaves layout locked");
            Call(coordinator, "ToggleLayoutLock");
            Check(!service.Load().LayoutLocked && !service.Load().CapturePanelPinned,
                "Layout unlocks independently after target unpinning");
            var managed = ((IEnumerable<Form>)Call(coordinator, "LMReplacer.IMainPanelWindowLayerHost.GetManagedFormsForWindowLayer")).ToArray();
            Check(forms.All(managed.Contains), "Floating menus participate in managed window layering");
            var ignored = (IntPtr[])Call(coordinator, "GetPinnedTargetSelectionIgnoredHandles");
            Check(forms.All(form => ignored.Contains(form.Handle)), "Floating menus are excluded from pin target selection");
            var captionItems = Array.CreateInstance(App.GetType("LMReplacer.MainPanelPromptSelectionItem"), 1);
            captionItems.SetValue(New("MainPanelPromptSelectionItem", "long", "A long prompt caption inside a narrow window", new PromptItem()), 0);
            Call(panel, "SetPromptItems", captionItems, new[] { "long" });
            var selectors = (System.Collections.IList)Field<object>(panel, "_promptSelectors");
            var selector = (Control)selectors[0];
            selector.FindForm().Width = 68;
            Application.DoEvents();
            Check(((IEnumerable<Form>)Call(panel, "GetMenuForms")).Count() == forms.Length,
                "Long captions stay inside buttons without extra windows");
            var ownedButton = forms.Last();
            ownedButton.Owner = selector.FindForm();
            WindowLayerRecovery(coordinator, forms.Where(form => form != ownedButton).ToArray(), ownedButton);
            Check((bool)Call(coordinator, "ShouldHideControlFormForCapture", ownedButton.Bounds), "OCR detects an independently owned action button");
            forms[2].Hide();
            Check((bool)Call(coordinator, "ShouldHideControlFormForCapture", forms[0].Bounds), "OCR detects a floating button outside main panel");
            Check(!(bool)Call(coordinator, "ShouldHideControlFormForCapture", new Rectangle(-1000, -1000, 10, 10)), "Unrelated capture does not hide panel");
            Call(coordinator, "SetControlFormVisibleForCapture", false);
            Check(!panel.Visible && forms.All(form => !form.Visible) && !ownedButton.Visible, "OCR hides panel and floating menus before screen capture");
            Call(coordinator, "SetControlFormVisibleForCapture", true);
            Check(panel.Visible && forms[0].Visible && !forms[2].Visible && ownedButton.Visible, "OCR restores only previously visible floating menus");
            Call(coordinator, "SetControlFormVisibleForCapture", false);
            Call(coordinator, "SetControlFormVisibleForCapture", true);
            Check(panel.Visible && forms[0].Visible, "Repeated capture visibility lifecycle recovers");
            Check(forms.Where(form => form.Visible).All(NativeTopmost) && NativeTopmost(ownedButton), "Repeated capture restoration retains button and owned button topmost styles");
            panel.Dispose();
            Check(forms.All(form => form.IsDisposed) && ownedButton.IsDisposed, "Real panel disposes restored floating windows");
        }
    }

    private static bool NativeTopmost(Form form) => (GetWindowLong(form.Handle, -20) & 8) != 0;

    private static void WindowLayerRecovery(object coordinator, Form[] buttons, Form ownedButton)
    {
        var controller = Field<object>(coordinator, "_windowLayerController");
        IntPtr foreground = WindowManager.GetForegroundWindow();
        IntPtr focus = WindowManager.GetFocusedControlHandle();
        Call(coordinator, "ApplyWindowLayerPolicy");
        Check(buttons.All(NativeTopmost) && NativeTopmost(ownedButton), "Unchanged policy includes a newly created owned button window");
        for (int attempt = 0; attempt < 3; attempt++)
        {
            var button = buttons[0];
            Call(button, "RecreateHandle");
            Check(!NativeTopmost(button), "Recreated button fixture loses its native style " + attempt);
            Call(coordinator, "ApplyWindowLayerPolicy");
            Check(button.Visible && NativeTopmost(button), "Unchanged policy recovers a recreated button handle " + attempt);
            WindowManager.SetNotTopmost(button.Handle);
            Check(!NativeTopmost(button), "Native demotion fixture removes the actual topmost style " + attempt);
            Call(coordinator, "ApplyWindowLayerPolicy");
            Check(NativeTopmost(button), "Unchanged policy repairs native topmost drift " + attempt);

            // A topmost owned button owned by a normal button reproduces the ownership failure.
            WindowManager.SetNotTopmost(ownedButton.Owner.Handle);
            WindowManager.SetTopmost(ownedButton.Handle);
            Check(!NativeTopmost(ownedButton.Owner) && NativeTopmost(ownedButton), "Owned button ownership drift fixture " + attempt);
            Call(coordinator, "ApplyWindowLayerPolicy");
            Check(buttons.All(NativeTopmost) && NativeTopmost(ownedButton), "Layer repair preserves both owned button and owning button " + attempt);
            Call(ownedButton.Owner, "RecreateHandle");
            Call(ownedButton, "RecreateHandle");
            Call(coordinator, "ApplyWindowLayerPolicy");
            Check(buttons.All(NativeTopmost) && NativeTopmost(ownedButton), "Owned owned button and button recover after recreation " + attempt);
            ownedButton.Hide();
            ownedButton.Show();
            Call(coordinator, "ApplyWindowLayerPolicy");
            Check(buttons.All(NativeTopmost) && NativeTopmost(ownedButton), "Owned button hide/show retains owner layer " + attempt);
        }

        Call(controller, "SuspendForSettingsForm");
        Call(controller, "ReleaseManagedFormsForForegroundForm", coordinator);
        Check(buttons.All(form => !NativeTopmost(form)) && !NativeTopmost(ownedButton), "Settings suspension releases buttons and owned button");
        Call(buttons[0], "RecreateHandle");
        Call(coordinator, "ApplyWindowLayerPolicy");
        Check(buttons.All(form => !NativeTopmost(form)) && !NativeTopmost(ownedButton), "Suspended policy does not promote recreated windows");
        Call(controller, "SuspendForPopupForm");
        Check(!(bool)Call(controller, "ResumeAfterSettingsForm"), "Popup retains suspension after settings close");
        Call(coordinator, "ApplyWindowLayerPolicy");
        Check(buttons.All(form => !NativeTopmost(form)), "Nested suspension keeps buttons in the normal layer");
        Check((bool)Call(controller, "ResumeAfterPopupForm"), "Closing the final foreground form resumes the policy");
        Call(coordinator, "ApplyWindowLayerPolicy");
        Check(buttons.All(NativeTopmost) && NativeTopmost(ownedButton), "Buttons and owned button recover after foreground forms close");
        for (int repeat = 0; repeat < 3; repeat++) Call(coordinator, "ApplyWindowLayerPolicy");
        Check(buttons.All(NativeTopmost) && NativeTopmost(ownedButton), "Repeated unchanged policy retains actual native layer");
        WindowLayerOwnerGroup(coordinator, buttons, ownedButton);
        Check(WindowManager.GetForegroundWindow() == foreground && WindowManager.GetFocusedControlHandle() == focus,
            "Layer recovery and suspension preserve foreground and keyboard focus");
    }

    private static void WindowLayerOwnerGroup(object coordinator, Form[] buttons, Form ownedButton)
    {
        var previousOwners = buttons.Select(form => form.Owner).ToArray();
        using (var owner = new Form { ShowInTaskbar = false })
        {
            try
            {
                IntPtr ownerHandle = owner.Handle;
                foreach (var button in buttons) button.Owner = owner;
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    WindowManager.SetTopmost(ownerHandle);
                    WindowManager.SetNotTopmost(ownerHandle);
                    Check(!NativeTopmost(owner) && buttons.All(form => !NativeTopmost(form)) && !NativeTopmost(ownedButton),
                        "Common owner demotion fixture releases the whole window group " + attempt);
                    Call(coordinator, "ApplyWindowLayerPolicy");
                    Check(buttons.All(NativeTopmost) && NativeTopmost(ownedButton) && !NativeTopmost(owner),
                        "Group recovery promotes buttons and owned button while preserving normal main owner " + attempt);
                }
            }
            finally
            {
                for (int index = 0; index < buttons.Length; index++) buttons[index].Owner = previousOwners[index];
            }
        }
    }

    private static void Windows(string root)
    {
        string handlesPath = Path.Combine(root, "target-handles.txt");
        IntPtr previousForeground = WindowManager.GetForegroundWindow();
        IntPtr previousFocus = WindowManager.GetFocusedControlHandle();
        using (var target = Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--target \"" + handlesPath + "\"") { UseShellExecute = false }))
        {
            try
            {
                var watch = Stopwatch.StartNew();
                while (!File.Exists(handlesPath))
                {
                    if (target.HasExited || watch.ElapsedMilliseconds > 10000) throw new Exception("Target did not start.");
                    Application.DoEvents(); Thread.Sleep(10);
                }
                string[] handles = File.ReadAllLines(handlesPath);
                var window = new IntPtr(long.Parse(handles[0]));
                var text = new IntPtr(long.Parse(handles[1]));
                var rich = new IntPtr(long.Parse(handles[2]));
                Console.WriteLine("Target window=" + window + "; text=" + text + "; foreground=" + WindowManager.GetForegroundWindow()
                    + "; focused=" + WindowManager.GetFocusedControlHandle() + "; process=" + target.Id
                    + "; handle process=" + WindowManager.GetWindowProcessId(window));
                WindowManager.ShowWindowAsync(window, 5);
                uint foregroundThread = WindowManager.GetWindowThreadProcessId(WindowManager.GetForegroundWindow(), out _);
                uint testThread = WindowManager.GetCurrentThreadId();
                bool attachedForeground = WindowManager.AttachThreadInput(testThread, foregroundThread, true);
                bool initialRestore;
                try { initialRestore = WindowManager.TryRestoreForegroundWindow(window, text); }
                finally { if (attachedForeground) WindowManager.AttachThreadInput(testThread, foregroundThread, false); }
                Console.WriteLine("Attached foreground for test setup=" + attachedForeground);
                Console.WriteLine("Restore=" + initialRestore + "; foreground=" + WindowManager.GetForegroundWindow()
                    + "; focused=" + WindowManager.GetFocusedControlHandle());
                Check(initialRestore, "Bring isolated target forward");
                Thread.Sleep(100);
                var coordinator = FormatterServices.GetUninitializedObject(App.GetType("LMReplacer.MainPanelCoordinator"));
                using (var overlay = (Form)New("MainPanelOverlayForm", coordinator, CaptureOverlayColor.Red))
                using (var panel = (Form)New("MainPanelControlForm", coordinator))
                {
                    Call(overlay, "SetCaptureBoundsOnScreen", new Rectangle(120, 130, 320, 200));
                    overlay.TopMost = true;
                    overlay.Show(); Application.DoEvents();
                    Check(overlay.Controls.Count == 1 && overlay.Controls[0] == Field<Button>(overlay, "_btnMove"),
                        "RGB overlay only retains its area selector, without a scanner control");
                    Call(overlay, "ApplyLayoutLock", true);
                    Check(!Field<Button>(overlay, "_btnMove").Visible, "Locked overlay has no interactive corner scanner");
                    overlay.Size = new Size(400, 280);
                    using (var bitmap = new Bitmap(overlay.Width, overlay.Height))
                    {
                        overlay.DrawToBitmap(bitmap, overlay.ClientRectangle);
                        bitmap.Save(Path.Combine(root, "overlay-preview.png"));
                    }
                    foreach (string color in new[] { "Red", "Green", "Blue" })
                        Check(Field<Button>(panel, "_btnOcr" + color).ForeColor == Color.FromName(color), "Panel text color " + color);
                    var state = New("MainPanelViewState");
                    state.GetType().GetProperty("ShowRed").SetValue(state, false);
                    state.GetType().GetProperty("ShowBlue").SetValue(state, false);
                    Call(panel, "ApplyViewState", state);
                    Check(((IEnumerable<Form>)Call(panel, "GetDetachedMenuForms")).Count() == 0, "Hidden panel defers independent windows until shown");
                    int visibleHeight = panel.Height;
                    state.GetType().GetProperty("ShowGreen").SetValue(state, false);
                    Call(panel, "ApplyViewState", state);
                    Check(panel.Height == visibleHeight, "Color visibility does not resize the independent header");
                    Check(SendMessage(overlay.Handle, 0x0021, IntPtr.Zero, IntPtr.Zero).ToInt32() == 3,
                        "Overlay never activates on mouse click");

                    Application.DoEvents();
                    Thread.Sleep(100);
                    var point = new Point(220, 170);
                    Console.WriteLine("Hit test expected target=" + window + "; overlay=" + overlay.Handle
                        + "; raw=" + WindowFromPoint(point) + "; root=" + WindowManager.GetTopLevelWindow(WindowFromPoint(point)));
                    Check(WindowManager.GetTopLevelWindow(WindowFromPoint(point)) == window, "Transparent overlay passes hit test to external textbox");
                    Check(WindowManager.GetTopLevelWindowAtPoint(point, overlay.Handle) == window, "Pin target resolves textbox through transparent overlay");
                    Call(overlay, "ApplyLayoutLock", false);
                    var move = Field<Button>(overlay, "_btnMove");
                    overlay.Update(); Application.DoEvents();
                    Thread.Sleep(50);
                    var chrome = move.PointToScreen(new Point(8, 8));
                    Check(WindowManager.GetTopLevelWindowAtPoint(chrome, overlay.Handle) == IntPtr.Zero, "Solid managed chrome is ignored");
                    PinSelection(point, chrome, window, overlay.Handle);
                    overlay.Hide();
                    FocusAndClipboard(window, text, rich);
                }
                PostMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero);
                Check(target.WaitForExit(3000), "External test target closes");
                var tracker = New("MainPanelExternalTargetTracker");
                var dead = New("MainPanelExternalTargetContext", window, text);
                Check(!Pump((Task<bool>)Call(tracker, "RestoreAsync", dead)), "Closed target restore fails");
                var guardCoordinator = FormatterServices.GetUninitializedObject(App.GetType("LMReplacer.MainPanelCoordinator"));
                Set(guardCoordinator, "_externalTargetTracker", tracker);
                string before = ClipboardController.GetText();
                var rejected = (Task)Call(guardCoordinator, "CaptureAssistActionExecutionContextAsync", dead, CancellationToken.None, true);
                while (!rejected.IsCompleted) { Application.DoEvents(); Thread.Sleep(5); }
                Check(rejected.IsFaulted && rejected.Exception.InnerException is InvalidOperationException, "Capture rejects unavailable target visibly");
                Check(ClipboardController.GetText() == before, "Failed target capture preserves clipboard");
                var canceledToken = new CancellationToken(true);
                var canceled = (Task)Call(guardCoordinator, "CaptureAssistActionExecutionContextAsync", dead, canceledToken, true);
                Check(canceled.IsCanceled, "Canceled capture stops before target or clipboard access");
            }
            finally
            {
                if (!target.HasExited) { target.CloseMainWindow(); target.WaitForExit(3000); }
                WindowManager.TryRestoreForegroundWindow(previousForeground, previousFocus);
            }
        }
    }

    private static void PinSelection(Point point, Point chrome, IntPtr window, IntPtr overlay)
    {
        using (var service = (IDisposable)New("PinnedTargetSelectionService"))
        {
            var first = (Task)Call(service, "SelectNextLeftClickAsync", new object[] { new[] { overlay } });
            var second = (Task)Call(service, "SelectNextLeftClickAsync", new object[] { new[] { overlay } });
            Check(first.IsCompleted && first.GetType().GetProperty("Result").GetValue(first) == null, "Repeated pin request cancels prior selection");
            Hook(service, chrome, 0x0201);
            Check(!second.IsCompleted, "Pin ignores chrome and keeps waiting");
            Hook(service, point, 0x0201);
            Check(second.IsCompleted && (IntPtr)second.GetType().GetProperty("Result").GetValue(second).GetType().GetProperty("WindowHandle").GetValue(second.GetType().GetProperty("Result").GetValue(second)) == window, "Pin hook selects textbox root");
            var canceled = (Task)Call(service, "SelectNextLeftClickAsync", new object[] { new[] { overlay } });
            Hook(service, Point.Empty, 0x0204);
            Check(canceled.IsCompleted && canceled.GetType().GetProperty("Result").GetValue(canceled) == null, "Right click cancels pin");
            var disposed = (Task)Call(service, "SelectNextLeftClickAsync", new object[] { new[] { overlay } });
            service.Dispose();
            Check(disposed.IsCompleted, "Disposal cancels pin selection");
        }
    }

    private static void Hook(object service, Point point, int message)
    {
        IntPtr data = Marshal.AllocHGlobal(48);
        try
        {
            for (int i = 0; i < 48; i += 4) Marshal.WriteInt32(data, i, 0);
            Marshal.WriteInt32(data, 0, point.X); Marshal.WriteInt32(data, 4, point.Y);
            Call(service, "HookCallback", 0, new IntPtr(message), data);
        }
        finally { Marshal.FreeHGlobal(data); }
    }

    [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern IntPtr SetClipboardData(uint format, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);

    [DllImport("user32.dll", EntryPoint = "SendMessageW", CharSet = CharSet.Unicode)]
    private static extern IntPtr ReadWindowText(IntPtr window, int message, IntPtr capacity, System.Text.StringBuilder text);

    private static void PublishUnreadableFormat(IntPtr window)
    {
        // The external fixture never renders this advertised format.
        uint format = RegisterClipboardFormat("LMReplacer.Test.Unavailable");
        Check(format != 0 && OpenClipboard(window), "Open test clipboard");
        try
        {
            Check(EmptyClipboard(), "Prepare delayed rendering");
            SetClipboardData(format, IntPtr.Zero);
        }
        finally { CloseClipboard(); }
        Check(IsClipboardFormatAvailable(format), "Delayed format is advertised");
    }

    private static void BestEffortClipboard(IntPtr window, IntPtr text)
    {
        var settings = SettingsService.Instance.LoadServerSettings();
        settings.LogPayloads = true;
        SettingsService.Instance.SaveServerSettings(settings);
        LoggingService.StartLogger();
        try
        {
            Console.WriteLine("Testing backup and restoration failures on an initially empty clipboard.");
            var controller = typeof(ClipboardController);
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            using (var incomplete = (IDisposable)controller.GetMethod("CaptureSnapshot", flags).Invoke(null, null))
            {
                object sequence = incomplete.GetType().GetProperty("SequenceNumber").GetValue(incomplete);
                var formats = (string[])incomplete.GetType().GetProperty("Formats").GetValue(incomplete);
                formats[0] = "LMReplacer.Test.MissingOnRestore";
                Check(!(bool)controller.GetMethod("TryRestoreSnapshot", flags).Invoke(null, new[] { incomplete, sequence }),
                    "Restore verification failure is nonfatal");
                Check(ClipboardController.GetText() == "harness clipboard sentinel", "Readable data survives a missing restored format");
            }
            PublishUnreadableFormat(window);
            SendMessage(text, 0x00B1, IntPtr.Zero, new IntPtr(5));
            var captured = Pump(ClipboardManager.CaptureSelectedTextDetailsAsync());
            Check(captured.HadSelection && captured.SelectedText == "hello", "Backup failure still copies the selection");
            Check(ClipboardController.GetText() == "hello", "Failed backup does not restore an empty snapshot");

            PublishUnreadableFormat(window);
            SendMessage(text, 0x00B1, IntPtr.Zero, IntPtr.Zero);
            var empty = Pump(ClipboardManager.CaptureSelectedTextDetailsAsync());
            Check(!empty.HadSelection && ClipboardController.GetText() == "", "Empty selection removes the marker without a snapshot");

            using (var main = new Form1("guest", false, false))
            {
                PublishUnreadableFormat(window);
                SendMessage(text, 0x00B1, IntPtr.Zero, new IntPtr(5));
                main.PerformAutoAppendAsync("hello", "world", PromptActionType.Replace, true, window, text).GetAwaiter().GetResult();
                var value = new System.Text.StringBuilder(64);
                ReadWindowText(text, 0x000D, new IntPtr(value.Capacity), value);
                Check(value.ToString() == "world textbox", "Paste completed after backup failure");
                Check(ClipboardController.GetText() == "world", "Replacement stays available without a snapshot");
                SendMessage(text, 0x00B1, IntPtr.Zero, new IntPtr(5));
                main.PerformAutoAppendAsync("world", "hello", PromptActionType.Replace, true, window, text).GetAwaiter().GetResult();
                Check(ClipboardController.GetText() == "harness clipboard sentinel", "Newer clipboard survives a skipped restore");
            }
            Check(SpinWait.SpinUntil(() => File.Exists(SettingsService.LogFilePath) &&
                File.ReadAllText(SettingsService.LogFilePath).Contains("Clipboard Snapshot Restore Skipped"), 3000),
                "Skipped restore is logged");
            string log = File.ReadAllText(SettingsService.LogFilePath);
            Check(log.Contains("Clipboard Snapshot Restore Error"), "Restore exception is logged");
            Check(log.Contains("Clipboard Snapshot Capture Error") && log.Contains("LMReplacer.Test.Unavailable"), "Backup failure is logged");
        }
        catch (Exception failure)
        {
            Console.Error.WriteLine(failure);
            throw;
        }
        finally { LoggingService.StopLogger(); }
    }

    private static void FocusAndClipboard(IntPtr window, IntPtr text, IntPtr rich)
    {
        var tracker = New("MainPanelExternalTargetTracker");
        foreach (IntPtr control in new[] { text, rich })
        {
            var context = New("MainPanelExternalTargetContext", window, control);
            Check(Pump((Task<bool>)Call(tracker, "RestoreAsync", context)), "Window and child focus restoration " + control);
            Check(WindowManager.IsPasteTargetActive(window, control), "Actual focused child matches");
            SendMessage(control, 0x00B1, IntPtr.Zero, new IntPtr(5));
            var snapshot = typeof(ClipboardController).GetMethod("CaptureSnapshot", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
            try
            {
                ClipboardController.SetText("harness clipboard sentinel");
                var capture = Pump(ClipboardManager.CaptureSelectedTextDetailsAsync());
                Check(capture.HadSelection && capture.SelectedText == "hello", "TextBox/RichTextBox selected text copied");
                Check(ClipboardController.GetText() == "harness clipboard sentinel", "Selection capture preserves clipboard");
                SendMessage(control, 0x00B1, IntPtr.Zero, IntPtr.Zero);
                var empty = Pump(ClipboardManager.CaptureSelectedTextDetailsAsync());
                Check(!empty.HadSelection && empty.SelectedText.Length == 0, "Empty selection stays empty");
                if (control == text && (bool)snapshot.GetType().GetProperty("IsEmpty").GetValue(snapshot))
                    BestEffortClipboard(window, text);
            }
            finally
            {
                var sequence = typeof(ClipboardController).GetMethod("ReadTextState", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
                uint current = (uint)sequence.GetType().GetProperty("SequenceNumber").GetValue(sequence);
                try
                {
                    string currentText = (string)sequence.GetType().GetProperty("Text").GetValue(sequence);
                    bool ownTestData = (bool)snapshot.GetType().GetProperty("IsEmpty").GetValue(snapshot) &&
                        (currentText == "hello" || currentText == "world" || IsClipboardFormatAvailable(RegisterClipboardFormat("LMReplacer.Test.Unavailable")));
                    if (currentText == "harness clipboard sentinel" || ownTestData)
                        typeof(ClipboardController).GetMethod("RestoreSnapshot", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new[] { snapshot, (object)current });
                    else
                        throw new Exception("Clipboard changed externally during harness; newer contents preserved.");
                }
                finally { ((IDisposable)snapshot).Dispose(); }
            }
        }
        var wrong = New("MainPanelExternalTargetContext", window, new IntPtr(-123));
        Check(!Pump((Task<bool>)Call(tracker, "RestoreAsync", wrong)), "Invalid focused child does not report success");
    }

    private static int Target(string path)
    {
        using (var form = new Form { Text = "LMReplacer isolated input test", StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(80, 80, 500, 320) })
        using (var text = new TextBox { Text = "hello textbox", Multiline = true, Bounds = new Rectangle(20, 25, 400, 85) })
        using (var rich = new RichTextBox { Text = "hello richtextbox", Bounds = new Rectangle(20, 140, 400, 85) })
        {
            form.Controls.Add(text); form.Controls.Add(rich);
            text.TextChanged += (sender, e) =>
            {
                if (text.Text == "hello textbox")
                    text.BeginInvoke(new Action(() => Clipboard.SetText("harness clipboard sentinel")));
            };
            form.Shown += (s, e) => File.WriteAllLines(path, new[] { form.Handle.ToInt64().ToString(), text.Handle.ToInt64().ToString(), rich.Handle.ToInt64().ToString() });
            Application.Run(form);
        }
        return 0;
    }
}
