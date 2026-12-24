using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using LMReplacer;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static class PromptHistoryConstructionHarness
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static int checks;
    private static void Check(bool value, string label)
    {
        if (!value) throw new Exception(label);
        checks++;
    }
    private static void Set(object target, string name, object value) => target.GetType().GetField(name, Hidden).SetValue(target, value);
    private static HistoryItem Call(object target, string name, params object[] args)
    {
        try { return (HistoryItem)target.GetType().GetMethod(name, Hidden).Invoke(target, args); }
        catch (TargetInvocationException ex) { throw ex.InnerException; }
    }
    private static Form1 MainForm(ServerSettings settings)
    {
        var form = (Form1)FormatterServices.GetUninitializedObject(typeof(Form1));
        Set(form, "_currentServerSettings", settings);
        Set(form, "_settingsService", SettingsService.Instance);
        return form;
    }
    private static PopupForm Popup(ServerSettings settings, bool attach = true)
    {
        // Construction methods use data only; avoid real hotkeys, windows and execution sessions.
        var popup = (PopupForm)FormatterServices.GetUninitializedObject(typeof(PopupForm));
        popup.OriginalText = "popup selected";
        popup.OriginalFullText = "popup full";
        if (attach)
        {
            Set(popup, "_mainForm", MainForm(settings));
        }
        return popup;
    }
    private static HistoryItem Source() => new HistoryItem
    {
        ExecutedPrompt_Id = "saved id", ExecutedPrompt_CreatorId = "saved creator",
        ExecutedPrompt_Title = "saved title", ExecutedPrompt_Template = "saved template",
        ExecutedPrompt_Content = "saved content", SelectedText = "saved selected", FullText = "saved full",
        SystemPrompt = "saved system", ReasoningEffort = "saved effort", EnableThinking = true,
        Temperature = 0.7, IsAutoMode = true, ExecutedPrompt_ToolPolicyCaptured = true,
        ExecutedPrompt_AllowedTools = new List<string> { "old tool" },
        ArgumentValues = new Dictionary<string, string>(StringComparer.Ordinal)
        { { " Name ", "first" }, { "name", "second" }, { "FULL TEXT", "excluded" }, { "empty", null }, { " ", "blank" } },
        FollowingActionSelectionMode = "preset", FollowingActionPresetName = "named", FollowingActionDescription = "description",
        FollowingActionActionType = "shortcut", FollowingActionShortcut = "CTRL+A", FollowingActionDelaySeconds = 1.5m,
        FollowingActionPostActionExecuted = true, FollowingActionSelectionError = "selection error",
        ReplacementText = "old result", RawJsonResponse = "old json", FullTranscript = "old transcript",
        ExecutedPrompt_ReasoningContent = "old reasoning", PromptTokens = 9, TotalExecutionTimeMs = 99
    };
    private static PromptItem Prompt() => new PromptItem
    {
        CreatorId = "current creator", Title = "current title", Prompt = "current template",
        ReasoningEffort = "current effort", EnableThinking = false, SystemPrompt = "current system",
        ToolNone = false, Tools = new List<string> { "chosen", "inactive", "invalid" }
    };
    private static void Arguments(HistoryItem entry, HistoryItem source)
    {
        Check(entry.ArgumentValues.Count == 3 && entry.ArgumentValues["NAME"] == "first" &&
            entry.ArgumentValues["empty"] == "" && entry.ArgumentValues[""] == "blank", "argument normalization, first wins and full text exclusion");
        Check(!ReferenceEquals(entry.ArgumentValues, source.ArgumentValues), "argument snapshot isolated");
    }
    private static void Fresh(HistoryItem entry, HistoryItem source, DateTime before)
    {
        Check(entry.Id != source.Id && Guid.TryParse(entry.Id, out var unused), "fresh history identity");
        Check(entry.Timestamp >= before && entry.Timestamp <= DateTime.Now, "fresh timestamp");
        Check(entry.ReplacementText == null && entry.RawJsonResponse == null && entry.FullTranscript == null &&
            entry.ExecutedPrompt_ReasoningContent == null && entry.PromptTokens == 0 && entry.TotalExecutionTimeMs == 0 &&
            entry.ToolExecutionHistory.Count == 0, "old outputs and execution data not copied");
    }
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify();
            string root = Path.GetFullPath(args[0]).TrimEnd('\\') + "\\";
            string sandbox = Path.GetFullPath(args[1]).TrimEnd('\\') + "\\";
            Check(root.StartsWith(sandbox, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("history-construction-"), "test-owned directory required");
            Check(string.Equals(root, AppDomain.CurrentDomain.BaseDirectory, StringComparison.OrdinalIgnoreCase), "isolated process base");
            foreach (string path in new[] { SettingsService.AppFolderPath, SettingsService.ServerConfigFilePath, SettingsService.ToolsFilePath })
                Check(Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase), "settings IO isolated");
            var settings = new ServerSettings { BaseSystemPrompt = "base system", Temperature = 0.2, UseSystemTools = true, PromptHubUrl = "" };
            SettingsService.Instance.SaveServerSettings(settings);
            SettingsService.Instance.SaveTools(new List<ToolItem> {
                new ToolItem { Name = "chosen", ParametersJson = "{\"type\":\"object\"}", ScriptBody = "var result = {};" },
                new ToolItem { Name = "inactive", IsActive = false, ParametersJson = "{\"type\":\"object\"}", ScriptBody = "var result = {};" },
                new ToolItem { Name = "invalid", ParametersJson = "invalid JSON", ScriptBody = "var result = {};" }
            });
            Initial(settings);
            Retry(settings);
            Supplemental(settings);
            Console.WriteLine("Prompt history construction passed: " + checks + " production-assembly checks.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    private static void Initial(ServerSettings settings)
    {
        var form = MainForm(settings);
        var popup = Popup(settings);
        foreach (bool modelDefault in new[] { false, true })
        foreach (bool? thinking in new bool?[] { null, false, true })
        foreach (string system in new string[] { null, "", " resolved system " })
        {
            settings.UseModelDefaultTemperature = modelDefault;
            var prompt = Prompt(); prompt.EnableThinking = thinking; prompt.ReasoningEffort = thinking.HasValue ? "effort" : null;
            var arguments = new Dictionary<string, string>(StringComparer.Ordinal) { { " Key ", "value" }, { "FULL TEXT", "kept" }, { "nullable", null } };
            var source = Source(); DateTime before = DateTime.Now;
            var entry = Call(form, "BuildInitialHistoryEntry", prompt, "final text", system, arguments, true, "selected", null);
            Fresh(entry, source, before);
            Check(entry.ExecutedPrompt_Id == prompt.Id.ToString() && entry.ExecutedPrompt_CreatorId == prompt.CreatorId && entry.ExecutedPrompt_Title == prompt.Title && entry.ExecutedPrompt_Template == prompt.Prompt && entry.ExecutedPrompt_Content == "final text", "initial prompt metadata/final snapshot");
            Check(entry.SystemPrompt == system && entry.ReasoningEffort == prompt.ReasoningEffort && entry.EnableThinking == thinking && entry.Temperature == (modelDefault ? (double?)null : 0.2), "initial resolved/system/model values retained");
            Check(entry.IsAutoMode && entry.SelectedText == "selected" && entry.FullText == null, "initial selected/full/auto context retained");
            Check(entry.ExecutedPrompt_ToolPolicyCaptured && entry.ExecutedPrompt_AllowedTools.SequenceEqual(new[] { "chosen" }), "initial actual valid tool snapshot");
            Check(!ReferenceEquals(entry.ArgumentValues, arguments) && entry.ArgumentValues.ContainsKey(" key ") && entry.ArgumentValues["FULL TEXT"] == "kept" && entry.ArgumentValues["nullable"] == null && !entry.ArgumentValues.ContainsKey("Key"), "Form1 clones case-insensitive arguments without trimming/filtering/null normalization");
            arguments[" Key "] = "mutated";
            Check(entry.ArgumentValues[" Key "] == "value", "Form1 history is isolated from preset mutation");
            popup.PendingPrompt = prompt; popup.IsAutoMode = false; popup.OriginalText = ""; popup.OriginalFullText = "popup full";
            before = DateTime.Now;
            var manual = Call(popup, "BuildInitialHistoryEntry", null, system, arguments);
            Fresh(manual, source, before);
            Check(manual.ExecutedPrompt_Id == prompt.Id.ToString() && manual.ExecutedPrompt_Template == prompt.Prompt && manual.ExecutedPrompt_Content == null && manual.SystemPrompt == system && manual.EnableThinking == thinking && manual.Temperature == entry.Temperature, "popup initial prompt/current settings");
            Check(!manual.IsAutoMode && manual.SelectedText == "" && manual.FullText == "popup full", "popup initial context differs from Form1");
            Check(ReferenceEquals(manual.ArgumentValues, arguments) && !manual.ArgumentValues.ContainsKey(" key "), "popup preserves argument reference and original comparer");
            arguments["nullable"] = "later";
            Check(manual.ArgumentValues["nullable"] == "later", "popup history keeps current alias behavior");
        }
        settings.UseModelDefaultTemperature = false;
        var item = Prompt();
        var empty = Call(form, "BuildInitialHistoryEntry", item, "", null, null, false, null, "");
        var repeated = Call(form, "BuildInitialHistoryEntry", item, "", null, null, false, null, "");
        Check(empty.ArgumentValues.Count == 0 && empty.ArgumentValues.Comparer.Equals(StringComparer.OrdinalIgnoreCase) && !ReferenceEquals(empty.ArgumentValues, repeated.ArgumentValues), "null presets create independent case-insensitive dictionaries");
        Check(empty.SelectedText == null && empty.FullText == "" && !empty.IsAutoMode, "null versus empty original text retained");
        popup.PendingPrompt = item;
        Check(Call(popup, "BuildInitialHistoryEntry", "", null, null).ArgumentValues == null, "popup null argument reference retained");
        var duplicates = new Dictionary<string, string>(StringComparer.Ordinal) { { "x", "first" }, { "X", "second" } };
        try { Call(form, "BuildInitialHistoryEntry", item, "", null, duplicates, false, null, null); throw new Exception("duplicate-case presets accepted"); }
        catch (ArgumentException) { checks++; }
        Check(duplicates.Count == 2 && duplicates["x"] == "first", "invalid presets not mutated");
        Check(Call(form, "BuildInitialHistoryEntry", item, "recovered", null, null, false, null, null).ExecutedPrompt_Content == "recovered", "same owner recovers after invalid presets");
        item.ToolNone = true;
        Check(Call(form, "BuildInitialHistoryEntry", item, "", null, null, false, null, null).ExecutedPrompt_AllowedTools.Count == 0, "initial tool-none policy honored");
        item.ToolNone = false; settings.UseSystemTools = false;
        Check(Call(popup, "BuildInitialHistoryEntry", "", null, null).ExecutedPrompt_AllowedTools.Count == 0, "initial disabled-system-tool policy honored");
        settings.UseSystemTools = true;
    }

    private static void Retry(ServerSettings settings)
    {
        var popup = Popup(settings);
        for (int round = 0; round < 3; round++)
        {
            var source = Source();
            var prompt = Prompt();
            string original = JsonConvert.SerializeObject(source);
            DateTime before = DateTime.Now;
            var entry = Call(popup, "BuildRetryHistoryEntry", source, prompt, "new final");
            Fresh(entry, source, before);
            Arguments(entry, source);
            Check(entry.ExecutedPrompt_Id == "saved id" && entry.ExecutedPrompt_CreatorId == "saved creator" && entry.ExecutedPrompt_Title == "saved title" && entry.ExecutedPrompt_Template == "saved template", "saved metadata retained");
            Check(entry.ExecutedPrompt_Content == "new final" && entry.SelectedText == "saved selected" && entry.FullText == "saved full" && entry.IsAutoMode, "retry text context");
            Check(entry.SystemPrompt == "current system" && entry.ReasoningEffort == "current effort" && entry.EnableThinking == false && entry.Temperature == 0.2, "current execution settings");
            Check(entry.ExecutedPrompt_ToolPolicyCaptured && entry.ExecutedPrompt_AllowedTools.SequenceEqual(new[] { "chosen" }), "actual active valid tool policy captured");
            Check(entry.FollowingActionPresetName == null && !entry.FollowingActionPostActionExecuted, "retry starts fresh following action");
            Check(JsonConvert.SerializeObject(source) == original, "retry does not mutate source");
            entry.ArgumentValues["name"] = "changed";
            entry.ExecutedPrompt_AllowedTools.Add("extra");
            Check(source.ArgumentValues[" Name "] == "first" && source.ExecutedPrompt_AllowedTools.SequenceEqual(new[] { "old tool" }), "retry collections do not alias source");
        }
        foreach (string missing in new string[] { null, "" })
        {
            var source = Source();
            source.ExecutedPrompt_Id = source.ExecutedPrompt_CreatorId = source.ExecutedPrompt_Title = source.ExecutedPrompt_Template = missing;
            source.SelectedText = source.FullText = null;
            var prompt = Prompt();
            var entry = Call(popup, "BuildRetryHistoryEntry", source, prompt, null);
            Check(entry.ExecutedPrompt_Id == prompt.Id.ToString() && entry.ExecutedPrompt_CreatorId == prompt.CreatorId && entry.ExecutedPrompt_Title == prompt.Title && entry.ExecutedPrompt_Template == prompt.Prompt, "missing metadata uses prompt");
            Check(entry.SelectedText == "popup selected" && entry.FullText == "popup full" && entry.ExecutedPrompt_Content == null, "null saved text uses popup");
        }
        var whitespace = Source();
        whitespace.ExecutedPrompt_Id = whitespace.ExecutedPrompt_CreatorId = whitespace.ExecutedPrompt_Title = whitespace.ExecutedPrompt_Template = " ";
        whitespace.SelectedText = whitespace.FullText = "";
        var preserved = Call(popup, "BuildRetryHistoryEntry", whitespace, Prompt(), "");
        Check(preserved.ExecutedPrompt_Id == " " && preserved.ExecutedPrompt_CreatorId == " " && preserved.ExecutedPrompt_Title == " " && preserved.ExecutedPrompt_Template == " ", "whitespace metadata retained");
        Check(preserved.SelectedText == "" && preserved.FullText == "", "empty saved text retained");
        var sourceSettings = Source();
        var linked = Prompt();
        linked.SystemPrompt = " "; linked.ReasoningEffort = null; linked.EnableThinking = null;
        var fallback = Call(popup, "BuildRetryHistoryEntry", sourceSettings, linked, "final");
        Check(fallback.SystemPrompt == "saved system" && fallback.ReasoningEffort == "saved effort" && fallback.EnableThinking == true, "source setting fallbacks");
        sourceSettings.SystemPrompt = " ";
        Check(Call(popup, "BuildRetryHistoryEntry", sourceSettings, linked, "final").SystemPrompt == "base system", "blank source system uses base");
        linked.ReasoningEffort = "";
        Check(Call(popup, "BuildRetryHistoryEntry", sourceSettings, linked, "final").ReasoningEffort == "", "empty current effort retained");
        settings.UseModelDefaultTemperature = true;
        Check(Call(popup, "BuildRetryHistoryEntry", Source(), linked, "final").Temperature == null, "model default temperature clears snapshot");
        settings.UseModelDefaultTemperature = false;
        linked.ToolNone = true;
        Check(Call(popup, "BuildRetryHistoryEntry", Source(), linked, "final").ExecutedPrompt_AllowedTools.Count == 0, "tool none honored");
        linked.ToolNone = false;
        settings.UseSystemTools = false;
        Check(Call(popup, "BuildRetryHistoryEntry", Source(), linked, "final").ExecutedPrompt_AllowedTools.Count == 0, "system tool disable honored");
        settings.UseSystemTools = true;
        var detached = Call(Popup(null, false), "BuildRetryHistoryEntry", Source(), null, "final");
        Check(detached.SystemPrompt == "saved system" && detached.Temperature == 0.7 && detached.ExecutedPrompt_ToolPolicyCaptured && detached.ExecutedPrompt_AllowedTools.Count == 0, "detached popup uses saved settings without tools");
        var noSettings = Call(Popup(null), "BuildRetryHistoryEntry", Source(), linked, "final");
        Check(noSettings.Temperature == 0.7 && noSettings.ExecutedPrompt_AllowedTools.Count == 0, "missing settings retains temperature");
        var preset = new SystemPromptPreset { Name = "linked", Content = "linked system" };
        settings.SystemPrompts = new List<SystemPromptPreset> { preset };
        linked.SystemPromptId = preset.Id;
        Check(Call(popup, "BuildRetryHistoryEntry", Source(), linked, "final").SystemPrompt == "linked system", "linked catalog resolution wins");
        linked.SystemPromptId = Guid.NewGuid();
        try { Call(popup, "BuildRetryHistoryEntry", Source(), linked, "final"); throw new Exception("missing preset should fail"); }
        catch (InvalidOperationException ex) { Check(ex.Message.Contains("시스템 프롬프트"), "missing preset failure visible"); }
        linked.SystemPromptId = preset.Id;
        Check(Call(popup, "BuildRetryHistoryEntry", Source(), linked, "final").SystemPrompt == "linked system", "recovery after invalid preset");
    }
    private static void Supplemental(ServerSettings settings)
    {
        var popup = Popup(settings);
        for (int round = 0; round < 3; round++)
        {
            var source = Source();
            string original = JsonConvert.SerializeObject(source);
            DateTime before = DateTime.Now;
            var entry = Call(popup, "BuildSupplementalHistoryEntry", source);
            Fresh(entry, source, before);
            Arguments(entry, source);
            Check(entry.ExecutedPrompt_Id == source.ExecutedPrompt_Id && entry.ExecutedPrompt_CreatorId == source.ExecutedPrompt_CreatorId && entry.ExecutedPrompt_Title == source.ExecutedPrompt_Title && entry.ExecutedPrompt_Content == source.ExecutedPrompt_Content, "supplemental metadata subset");
            Check(entry.ExecutedPrompt_Template == null && entry.EnableThinking == null, "existing supplemental omissions retained");
            Check(entry.SystemPrompt == source.SystemPrompt && entry.ReasoningEffort == source.ReasoningEffort && entry.Temperature == source.Temperature && entry.SelectedText == source.SelectedText && entry.FullText == source.FullText && entry.IsAutoMode, "supplemental source context");
            Check(entry.ExecutedPrompt_ToolPolicyCaptured && entry.ExecutedPrompt_AllowedTools.SequenceEqual(source.ExecutedPrompt_AllowedTools) && !ReferenceEquals(entry.ExecutedPrompt_AllowedTools, source.ExecutedPrompt_AllowedTools), "saved tool policy cloned");
            foreach (string property in new[] { "FollowingActionSelectionMode", "FollowingActionPresetName", "FollowingActionDescription", "FollowingActionActionType", "FollowingActionShortcut", "FollowingActionDelaySeconds", "FollowingActionPostActionExecuted", "FollowingActionSelectionError" })
                Check(JToken.DeepEquals(JObject.FromObject(entry)[property], JObject.FromObject(source)[property]), "following action copied: " + property);
            Check(JsonConvert.SerializeObject(source) == original, "supplemental source unchanged");
        }
        var empty = Call(popup, "BuildSupplementalHistoryEntry", new object[] { null });
        Check(empty.ArgumentValues.Count == 0 && empty.ExecutedPrompt_AllowedTools.Count == 0 && !empty.IsAutoMode && !empty.ExecutedPrompt_ToolPolicyCaptured && empty.FollowingActionDelaySeconds == 0m && !empty.FollowingActionPostActionExecuted, "null supplemental source defaults");
        var nullable = Source(); nullable.ArgumentValues = null; nullable.ExecutedPrompt_AllowedTools = null;
        var missing = Call(popup, "BuildSupplementalHistoryEntry", nullable);
        Check(missing.ArgumentValues.Count == 0 && missing.ExecutedPrompt_AllowedTools.Count == 0, "missing legacy collections");
    }
}
