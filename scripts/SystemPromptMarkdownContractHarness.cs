using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using LMReplacer;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Message = LMReplacer.Message;

internal static class SystemPromptMarkdownContractHarness
{
    private static int checks;
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    [StructLayout(LayoutKind.Sequential)] private struct PrintRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct PrintChars { public int Start, End; }
    [StructLayout(LayoutKind.Sequential)] private struct PrintRange
    {
        public IntPtr Hdc, Target;
        public PrintRect Area, Page;
        public PrintChars Chars;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr handle, int index);

    private static void Check(bool condition, string label)
    {
        if (!condition) throw new Exception(label);
        checks++;
    }
    private static object Call(object target, string name, params object[] args)
    {
        try { return target.GetType().GetMethod(name, Hidden).Invoke(target, args); }
        catch (TargetInvocationException ex) { throw ex.InnerException; }
    }
    private static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, Hidden).GetValue(target);
    private static void Set(object target, string name, object value) => target.GetType().GetField(name, Hidden).SetValue(target, value);
    private static object Catalog(string name, params object[] args)
    {
        try { return typeof(ServerSettings).Assembly.GetType("LMReplacer.SystemPromptCatalog").GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, args); }
        catch (TargetInvocationException ex) { throw ex.InnerException; }
    }
    private static string Resolve(PromptItem task, ServerSettings settings) => (string)Catalog("Resolve", task, settings);
    private static void Click(Button button) => Call(button, "OnClick", EventArgs.Empty);
    private static void Fails<T>(Action action) where T : Exception
    {
        try { action(); } catch (T) { checks++; return; }
        throw new Exception("Expected " + typeof(T).Name);
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify();
            // Validate the process location BEFORE initializing SettingsService.
            if (args.Length < 2) throw new Exception("An isolated sandbox path and root are required.");
            string sandbox = Path.GetFullPath(args[0]).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string temp = Path.GetFullPath(args[1]).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            Check(Path.GetFileName(args[1]) == ".review_tmp", "dedicated test root required");
            Check(sandbox.StartsWith(temp, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("lmreplacer-system-prompts-"), "test-owned temporary directory required");
            Check(string.Equals(AppDomain.CurrentDomain.BaseDirectory, sandbox, StringComparison.OrdinalIgnoreCase), "process base directory must be sandbox");
            foreach (string path in new[] { SettingsService.AppFolderPath, SettingsService.ServerConfigFilePath, SettingsService.PromptsFilePath, SettingsService.ToolsFilePath })
                Check(Path.GetFullPath(path).StartsWith(sandbox, StringComparison.OrdinalIgnoreCase), "refuse writes outside sandbox: " + path);

            if (args.Length == 3)
            {
                bool expected = bool.Parse(args[2]);
                Check(PopupUiStateService.Instance.Load().ShowMarkdown == expected, "view mode restored in fresh process");
                return 0;
            }

            var settings = new ServerSettings { BaseSystemPrompt = "GLOBAL", ModelName = "google/gemma-4-26b", ServiceProvider = "vllm", LogPayloads = false, PromptHubUrl = "" };
            SettingsService.Instance.SaveServerSettings(settings);
            ModelChecks(settings);
            Task.Run(() => HttpChecks(settings)).GetAwaiter().GetResult();
            Task.Run(FollowingActionSelectionChecks).GetAwaiter().GetResult();
            ConditionalPopupPlanChecks();
            PopupRetryPolicyChecks();
            Console.WriteLine("HTTP contracts passed.");
            Task.Run(RefinementChecks).GetAwaiter().GetResult();
            UiChecks(settings);
            PopupChecks();
            ReasoningHistoryChecks();
            HotkeyPolicyChecks();
            MathChecks();
            ModeChecks(sandbox, temp);
            Console.WriteLine("PASS: " + checks + " isolated settings, HTTP, UI and Markdown checks.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static void HotkeyPolicyChecks()
    {
        // Exercise only pure wrappers; do not construct a window or register a native hotkey.
        var form = (SettingForm)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(SettingForm));
        var reserved = new Dictionary<string, string>();
        foreach (Keys key in new[] { Keys.Tab, Keys.F4, Keys.Escape, Keys.Space }) reserved[(int)key + ":1"] = "Windows 기본 단축키";
        reserved[(int)Keys.Escape + ":2"] = "Windows 시작 메뉴 단축키";
        reserved[(int)Keys.Escape + ":6"] = "Windows 작업 관리자 단축키";
        reserved[(int)Keys.Delete + ":3"] = "Windows 보안 화면 단축키";
        foreach (Keys key in new[] { Keys.A, Keys.C, Keys.F, Keys.N, Keys.O, Keys.P, Keys.S, Keys.V, Keys.W, Keys.X, Keys.Y, Keys.Z }) reserved[(int)key + ":2"] = "Windows 기본 편집/파일 단축키";
        reserved[(int)Keys.PrintScreen + ":0"] = reserved[(int)Keys.PrintScreen + ":1"] = "Windows 화면 캡처 단축키";
        int matches = 0;
        for (int keyValue = 0; keyValue <= 255; keyValue++)
        for (uint modifiers = 0; modifiers <= 31; modifiers++)
        {
            Keys key = (Keys)keyValue;
            string text = key == Keys.None ? "단축키 없음" :
                ((modifiers & 2) != 0 ? "Ctrl + " : "") + ((modifiers & 4) != 0 ? "Shift + " : "") + ((modifiers & 1) != 0 ? "Alt + " : "") + key.ToString();
            string formatted = (string)Call(form, "FormatHotkeyText", key, modifiers);
            if (formatted != text || FollowingActionExecutionPlan.FormatShortcut(key, modifiers) != text)
                throw new Exception("Hotkey display changed for " + keyValue + ":" + modifiers);
            var args = new object[] { key, modifiers, "stale output" };
            bool conflict = (bool)Call(form, "TryGetWindowsShortcutConflict", args);
            string category;
            bool expected = reserved.TryGetValue(keyValue + ":" + modifiers, out category);
            string message = expected ? "이 단축키(" + text + ")는 " + category + "와 충돌합니다." : null;
            if (conflict != expected || (string)args[2] != message)
                throw new Exception("Hotkey conflict/message changed for " + keyValue + ":" + modifiers + ": " + args[2]);
            if (conflict) matches++;
        }
        Check(matches == reserved.Count && matches == 21, "8192 key/modifier cases preserve all conflict messages and formatting");
        foreach (uint modifiers in new uint[] { 0, 1, 2, 4, 8, 15, 0x4002, uint.MaxValue })
            Check((string)Call(form, "FormatHotkeyText", Keys.None, modifiers) == "단축키 없음", "no shortcut display ignores modifiers");
        for (int round = 0; round < 3; round++)
        {
            var args = new object[] { Keys.C, (uint)2, null };
            Check((bool)Call(form, "TryGetWindowsShortcutConflict", args) && ((string)args[2]).Contains("Ctrl + C"), "repeated reserved key validation");
            args[0] = Keys.C | Keys.Control; args[2] = "stale";
            Check(!(bool)Call(form, "TryGetWindowsShortcutConflict", args) && args[2] == null, "combined Keys flags retain current non-normalized rule");
        }
        Console.WriteLine("Hotkey policy matrix passed: 8192 key/modifier combinations; no OS hotkeys registered.");
    }

    private static void ModelChecks(ServerSettings settings)
    {
        var old = JsonConvert.DeserializeObject<ServerSettings>("{\"BaseSystemPrompt\":\"old\"}");
        var legacy = JsonConvert.DeserializeObject<PromptItem>("{\"SystemPrompt\":\"legacy\"}");
        Check(old.SystemPrompts.Count == 0 && legacy.SystemPromptId == null, "old JSON compatible");
        Check(Resolve(legacy, old) == "legacy" && Resolve(new PromptItem(), old) == "old", "legacy and default precedence");
        var preset = new SystemPromptPreset { Name = "Shared", Content = "FIRST" };
        settings.SystemPrompts.Add(preset);
        var task = new PromptItem { SystemPromptId = preset.Id, SystemPrompt = "stale" };
        Check(Resolve(task, settings) == "FIRST", "ID precedence");
        preset.Content = "SECOND";
        Check(Resolve(task, settings) == "SECOND", "linked edit visible immediately");
        Fails<InvalidOperationException>(() => Resolve(task, old));
        Fails<ArgumentException>(() => Catalog("Validate", new List<SystemPromptPreset> { null }));
        Fails<ArgumentException>(() => Catalog("Validate", new List<SystemPromptPreset> { new SystemPromptPreset { Name = " " } }));
        Fails<ArgumentException>(() => Catalog("Validate", new List<SystemPromptPreset> { new SystemPromptPreset { Name = "Name", Content = " " } }));
        Fails<ArgumentException>(() => Catalog("Validate", new List<SystemPromptPreset> { preset, preset }));
        Fails<ArgumentException>(() => Catalog("Validate", new List<SystemPromptPreset> { preset, new SystemPromptPreset { Name = " shared ", Content = "x" } }));
        var saved = (List<SystemPromptPreset>)Catalog("Save", settings.SystemPrompts, preset.Id, "Renamed", "THIRD");
        Check(saved.Single().Id == preset.Id && saved.Single().Content == "THIRD" && preset.Content == "SECOND", "edit retains ID and does not mutate saved source");
        Fails<InvalidOperationException>(() => Catalog("Delete", saved, preset.Id, new List<PromptItem> { task }));
        Check(saved.Count == 1, "in-use delete preserves catalog");
        var removed = (List<SystemPromptPreset>)Catalog("Delete", saved, preset.Id, new List<PromptItem>());
        Check(removed.Count == 0 && saved.Count == 1, "delete produces isolated new catalog");
        Fails<ArgumentException>(() => Catalog("Save", saved, null, "renamed", "DUPLICATE"));
        var assembly = typeof(ServerSettings).Assembly;
        var providerType = assembly.GetType("LMReplacer.DefaultSettingsProvider");
        var provider = providerType.GetProperty("Instance").GetValue(null);
        var bundle = JsonConvert.DeserializeObject(File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "default_settings.local.json")), assembly.GetType("LMReplacer.DefaultSettingsBundle"));
        var reset = (ServerSettings)providerType.GetMethod("CreateServerSettings").Invoke(provider, new object[] { bundle, settings, null });
        Check(reset.SystemPrompts.Single().Id == preset.Id && Resolve(task, reset) == "SECOND", "default reset preserves saved catalog and connected tasks");
        settings.SystemPrompts.Clear();
    }

    private const string Success = "{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"OK\"},\"finish_reason\":\"stop\"}]}";
    private static async Task HttpChecks(ServerSettings settings)
    {
        var preset = new SystemPromptPreset { Name = "Wire", Content = "CURRENT SYSTEM" };
        settings.SystemPrompts.Add(preset);
        var task = new PromptItem { SystemPromptId = preset.Id, SystemPrompt = "OLD", EnableThinking = true, ToolNone = true };
        var api = new OpenAiApiService(settings);
        await RequestShapeChecks(settings, api);
        var execution = new PromptExecutionService(api, SettingsService.Instance);
        var wire = await Capture(settings, () => execution.ExecuteApiWithToolLoopAsync("USER TEXT", task, settings), Success);
        Check((string)wire["messages"][0]["role"] == "system" && (string)wire["messages"][0]["content"] == "CURRENT SYSTEM", "native Gemma system role and latest text");
        Check(wire["messages"].Count() == 2 && (string)wire["messages"][1]["content"] == "USER TEXT", "one system message and intact user");
        Check((bool)wire["chat_template_kwargs"]["enable_thinking"], "thinking true");
        preset.Content = "EDITED"; task.EnableThinking = false;
        wire = await Capture(settings, () => execution.ExecuteApiWithToolLoopAsync("NEXT", task, settings), Success);
        Check((string)wire["messages"][0]["content"] == "EDITED" && !(bool)wire["chat_template_kwargs"]["enable_thinking"], "linked edit and thinking false on next execution");
        task.SystemPromptId = null; task.SystemPrompt = "";
        wire = await Capture(settings, () => execution.ExecuteApiWithToolLoopAsync("DEFAULT", task, settings), Success);
        Check((string)wire["messages"][0]["content"] == "GLOBAL", "global default applied");
        wire = await Capture(settings, () => api.GetCompletionAsync("SINGLE", "EXPLICIT"), Success);
        Check((string)wire["messages"][0]["content"] == "EXPLICIT" && !(bool)wire["chat_template_kwargs"]["enable_thinking"], "single request and default thinking false");
        var tool = new { type = "function", function = new { name = "pick", parameters = new { type = "object" } } };
        wire = await Capture(settings, () => api.GetCompletionWithSingleToolChoiceAsync("PICK", tool, "pick", "SELECTOR"), Success);
        Check((string)wire["messages"][0]["content"] == "SELECTOR", "tool-choice system preserved");
        using (var cts = new CancellationTokenSource())
        {
            cts.Cancel();
            try { await execution.ExecuteApiWithToolLoopAsync("CANCEL", task, settings, cts.Token); throw new Exception("Cancellation ignored"); }
            catch (OperationCanceledException) { checks++; }
        }
        using (var cts = new CancellationTokenSource())
        {
            await Capture(settings, async () =>
            {
                try { await execution.ExecuteApiWithToolLoopAsync("CANCEL IN FLIGHT", task, settings, cts.Token); throw new Exception("In-flight cancellation ignored"); }
                catch (OperationCanceledException) { checks++; return new OpenAiApiResponse(); }
            }, null, 200, () => cts.Cancel());
        }
        await Capture(settings, async () => { var r = await api.GetCompletionAsync("FAIL"); Check(r.Choices[0].FinishReason == "error", "HTTP failure visible"); return r; }, "{\"error\":\"invalid\"}", 400);
        await Capture(settings, async () => { var r = await api.GetCompletionAsync("BAD JSON"); Check(r.Choices[0].FinishReason == "error", "malformed response visible"); return r; }, "not JSON");
        await Capture(settings, async () => { var r = await api.GetCompletionAsync("RECOVER"); Check(r.Choices[0].Message.Content == "OK", "request recovers"); return r; }, Success);
        task.SystemPromptId = preset.Id;
        wire = await Capture(settings, async () =>
        {
            var hub = new ManagementHubClient(settings.BaseUrl.Replace("/v1/chat/completions", ""));
            var result = await hub.SharePromptAsync(task, settings);
            Check(result.Success, "selected system prompt shares successfully");
            return new OpenAiApiResponse();
        }, "{}");
        Check((string)wire["system_prompt"] == "EDITED" && wire["system_prompt_id"] == null, "Hub receives latest portable text without local ID");
        task.SystemPromptId = null;
        wire = await Capture(settings, async () =>
        {
            var hub = new ManagementHubClient(settings.BaseUrl.Replace("/v1/chat/completions", ""));
            await hub.SharePromptAsync(task, settings);
            return new OpenAiApiResponse();
        }, "{}");
        Check((string)wire["system_prompt"] == "", "inherited global instructions are not published automatically");
        settings.SystemPrompts.Clear();
    }

    private static Task<OpenAiApiResponse> SendShapeRequest(OpenAiApiService api, int kind, string system, CancellationToken token)
    {
        if (kind == 0)
            return api.GetCompletionAsync("USER 한글", system, true, null, null, true, null, token);
        if (kind == 1)
            return api.GetCompletionWithSingleToolChoiceAsync("USER 한글", new { type = "function", function = new { name = "pick" } }, "pick", system, null, null, token);
        return api.GetCompletionWithHistoryAsync(new List<Message> {
            new Message { Role = "assistant", Content = "PRIOR" },
            new Message { Role = "user", Content = "USER 한글" }
        }, system, null, null, null, true, token);
    }

    private static string SelectionResponse(string arguments, bool tool = true)
    {
        return JsonConvert.SerializeObject(new { choices = new[] { new { message = new {
            role = "assistant", content = tool ? null : arguments,
            tool_calls = tool ? new[] { new { id = "selection", type = "function", function = new { name = "SELECT_FOLLOWING_ACTION", arguments } } } : null
        }, finish_reason = tool ? "tool_calls" : "stop" } } });
    }

    private static async Task FollowingActionSelectionChecks()
    {
        var settings = new ServerSettings { ModelName = "other", ServiceProvider = "vllm", BaseSystemPrompt = "PRIVATE SYSTEM", LogPayloads = false, PromptHubUrl = "" };
        var execution = new PromptExecutionService(new OpenAiApiService(settings), SettingsService.Instance);
        var first = new FollowingActionPreset { Name = "같은 이름", Description = "first criteria", ActionType = PromptActionType.Replace };
        var second = new FollowingActionPreset { Name = "같은 이름", Description = "second criteria", ActionType = PromptActionType.None, PostActionDelaySeconds = 19m, PostActionHotkey = Keys.F12 };
        var prompt = new PromptItem { Title = "selection title", FollowingActionPresets = new List<FollowingActionPreset> { null, new FollowingActionPreset { Name = " " }, first, second } };
        string preview = PromptExecutionService.BuildFollowingActionSelectionPreviewPrompt(prompt, "input 한글", "output");
        Check(preview.Contains("[PROMPT]" + Environment.NewLine + "selection title") && preview.Contains("preset_id: 1" + Environment.NewLine + "name: 같은 이름" + Environment.NewLine + "selection_criteria: first criteria") && preview.Contains("preset_id: 2" + Environment.NewLine + "name: 같은 이름"), "preview preserves filtered preset order and duplicate names");
        Check(!preview.Contains("F12") && !preview.Contains("19") && !preview.Contains("PRIVATE SYSTEM"), "preview contains selection metadata only");
        string defaults = PromptExecutionService.BuildFollowingActionSelectionPreviewPrompt(null);
        Check(defaults.Contains("(untitled)") && defaults.Contains("{text 실행 시 선택 텍스트 또는 빈 값}") && defaults.Contains("{main 프롬프트 실행 결과}"), "null preview placeholders retained");
        foreach (int length in new[] { 0, 8000, 8001 })
        {
            string input = new string('x', length);
            string truncated = PromptExecutionService.BuildFollowingActionSelectionPreviewPrompt(prompt, input, "");
            Check(truncated.Contains("[INPUT_TEXT]" + Environment.NewLine + new string('x', Math.Min(length, 8000)) + (length > 8000 ? "\n...[truncated]" : "") + Environment.NewLine), "input truncation boundary: " + length);
            Check(!truncated.Contains(new string('x', 8001)), "input never exceeds truncation limit");
            string output = PromptExecutionService.BuildFollowingActionSelectionPreviewPrompt(prompt, "", input);
            Check(output.Contains("[MAIN_LLM_OUTPUT]" + Environment.NewLine + new string('x', Math.Min(length, 8000)) + (length > 8000 ? "\n...[truncated]" : "") + Environment.NewLine), "output truncation boundary: " + length);
        }
        foreach (string arguments in new[] { "{\"preset_id\":2}", " {\"preset_number\":\"2\"} ", "{\"presetIndex\":2}", "{\"preset\":2}", "{\"preset_id\":2,\"extra\":true}" })
        {
            FollowingActionSelectionResult selected = null;
            var wire = await Capture(settings, async () => { selected = await execution.SelectFollowingActionByAiAsync(prompt, "input 한글", "output", settings); return new OpenAiApiResponse(); }, SelectionResponse(arguments));
            Check(selected.Succeeded && selected.PresetNumber == 2 && ReferenceEquals(selected.Preset, second) && selected.Error == null && selected.RawArguments == arguments, "selection aliases map to actual preset identity");
            Check((string)wire["messages"].Last["content"] == preview && (double)wire["temperature"] == 0.0, "wire prompt equals preview and uses deterministic temperature");
            Check((string)wire["tool_choice"]["function"]["name"] == "select_following_action" && wire["tools"].Count() == 1, "exact forced selection tool");
            var schema = wire["tools"][0]["function"]["parameters"];
            Check(schema["properties"]["preset_id"]["enum"].Values<int>().SequenceEqual(new[] { 1, 2 }) && (string)schema["properties"]["preset_id"]["type"] == "integer" && (bool)schema["additionalProperties"] == false && schema["required"].Values<string>().SequenceEqual(new[] { "preset_id" }), "selection schema and filtered indices unchanged");
        }
        foreach (string arguments in new[] { "", "not JSON", "```json\n{\"preset_id\":1}\n```", "[]", "{}", "{\"preset_id\":null,\"preset_number\":1}", "{\"preset_id\":\"bad\",\"preset\":1}", "{\"Preset_id\":1}", "{\"preset_id\":2147483648}", "{\"preset_id\":true}" })
        {
            await Capture(settings, async () => {
                var result = await execution.SelectFollowingActionByAiAsync(prompt, "", "", settings);
                Check(!result.Succeeded && result.Preset == null && result.Error == "AI가 select_following_action 도구 인자를 반환하지 않았습니다.", "invalid selection visible without execution");
                return new OpenAiApiResponse();
            }, SelectionResponse(arguments));
        }
        foreach (int number in new[] { -1, 0, 3 })
        {
            await Capture(settings, async () => {
                var result = await execution.SelectFollowingActionByAiAsync(prompt, "", "", settings);
                Check(!result.Succeeded && result.Preset == null && result.Error == "AI가 범위를 벗어난 프리셋 번호를 선택했습니다: " + number, "out of range selection rejected");
                return new OpenAiApiResponse();
            }, SelectionResponse("{\"preset_id\":" + number + "}"));
        }
        for (int round = 0; round < 3; round++)
        {
            await Capture(settings, async () => {
                var result = await execution.SelectFollowingActionByAiAsync(prompt, "", "", settings);
                Check(result.Succeeded && ReferenceEquals(result.Preset, first), "content fallback/repeated selection recovers");
                return new OpenAiApiResponse();
            }, SelectionResponse("{\"preset_id\":1}", false));
        }
        await Capture(settings, async () => {
            var result = await execution.SelectFollowingActionByAiAsync(prompt, "", "", settings);
            Check(!result.Succeeded && result.Preset == null && !string.IsNullOrEmpty(result.Error), "HTTP failure cannot select an action");
            return new OpenAiApiResponse();
        }, "{\"error\":\"fixture failure\"}", 400);
        var unavailable = await execution.SelectFollowingActionByAiAsync(new PromptItem(), "", "", settings);
        Check(!unavailable.Succeeded && unavailable.Error == "선택 가능한 후속 액션 프리셋이 없습니다.", "missing presets rejected before network");
        using (var cts = new CancellationTokenSource())
        {
            cts.Cancel();
            try { await execution.SelectFollowingActionByAiAsync(prompt, "", "", settings, cts.Token); throw new Exception("pre-cancel ignored"); }
            catch (OperationCanceledException) { checks++; }
        }
        using (var cts = new CancellationTokenSource())
        {
            await Capture(settings, async () => {
                try { await execution.SelectFollowingActionByAiAsync(prompt, "", "", settings, cts.Token); throw new Exception("in-flight cancel ignored"); }
                catch (OperationCanceledException) { checks++; }
                return new OpenAiApiResponse();
            }, null, 200, () => cts.Cancel());
        }
        await Capture(settings, async () => {
            var result = await execution.SelectFollowingActionByAiAsync(prompt, "", "", settings);
            Check(result.Succeeded && ReferenceEquals(result.Preset, second), "same service recovers after cancellation and HTTP failure");
            return new OpenAiApiResponse();
        }, SelectionResponse("{\"preset_id\":2}"));
        Check(prompt.FollowingActionPresets.Count == 4 && first.Name == "같은 이름" && second.ActionType == PromptActionType.None && second.PostActionDelaySeconds == 19m, "selection preserves saved preset data");
    }

    private static void ConditionalPopupPlanChecks()
    {
        var settings = new ServerSettings { ModelName = "fixture", ServiceProvider = "vllm", LogPayloads = false, PromptHubUrl = "" };
        var noTypo = new FollowingActionPreset { Name = "no_typo", Description = "No confirmed typo", PopupSkip = true, ActionType = PromptActionType.None };
        var presentTypo = new FollowingActionPreset { Name = "present_typo", Description = "Confirmed typo exists", PopupSkip = false, ActionType = PromptActionType.Clipboard };
        var prompt = new PromptItem { Title = "conditional fixture", Prompt = "Review {text}", UseAiFollowingAction = true,
            FollowingActionPresets = new List<FollowingActionPreset> { noTypo, presentTypo } };
        SettingsService.Instance.SavePrompts(new List<PromptItem> { prompt });
        using (var editor = new SettingForm())
        {
            Call(editor, "SettingForm_Load", editor, EventArgs.Empty);
            foreach (string name in new[] { "no_typo", "present_typo" })
            {
                var combo = Field<ComboBox>(editor, "comboBox2");
                combo.SelectedItem = combo.Items.Cast<object>().Single(item => item.ToString() == name);
                Call(editor, "btnSaveFollowingActionPreset_Click", editor, EventArgs.Empty);
            }
        }
        prompt = JsonConvert.DeserializeObject<List<PromptItem>>(File.ReadAllText(SettingsService.PromptsFilePath)).Single();
        Check(prompt.UseAiFollowingAction && prompt.SelectedFollowingActionPresetId == null,
            "reloaded candidate edits still route execution through AI selection");
        using (var main = new Form1("guest", false, false))
        {
            Set(main, "_currentServerSettings", settings);
            Set(main, "_promptService", new PromptExecutionService(new OpenAiApiService(settings), SettingsService.Instance));
            foreach (int number in new[] { 1, 2, 1 })
            {
                string output = number == 1 ? "Typos: none" : "Typos: synthetic misspelling";
                FollowingActionExecutionPlan plan = null;
                JObject wire = Task.Run(() => Capture(settings, async () =>
                {
                    plan = await main.ResolveFollowingActionPlanAsync(prompt, "synthetic input", output);
                    return new OpenAiApiResponse();
                }, SelectionResponse("{\"preset_id\":" + number + "}"))).GetAwaiter().GetResult();
                var history = new HistoryItem();
                plan.ApplyToHistory(history);
                Check(plan.SelectionMode == "AI 선택" && plan.PresetName == (number == 1 ? "no_typo" : "present_typo") &&
                    plan.PopupSkip == (number == 1) && history.FollowingActionPopupSkip == (number == 1),
                    "alternating selected candidate keeps its own popup policy through execution and history");
                Check(plan.ActionType == (number == 1 ? PromptActionType.None : PromptActionType.Clipboard),
                    "conditional selection retains None/Clipboard semantics without applying any text");
                Check((string)wire["tool_choice"]["function"]["name"] == "select_following_action" &&
                    ((string)wire["messages"].Last["content"]).Contains(output),
                    "each conditional execution sends the current result to the forced selection tool");
            }
            FollowingActionExecutionPlan failed = null;
            Task.Run(() => Capture(settings, async () =>
            {
                failed = await main.ResolveFollowingActionPlanAsync(prompt, "input", "result");
                return new OpenAiApiResponse();
            }, SelectionResponse("{}"))).GetAwaiter().GetResult();
            Check(failed.ActionType == PromptActionType.None && !failed.PopupSkip && failed.SelectionMode == "AI 선택 실패" &&
                !string.IsNullOrEmpty(failed.SelectionError), "failed selection cannot reuse the prior candidate or its skip policy");
            using (var cancellation = new CancellationTokenSource())
            {
                bool canceled = false;
                Task.Run(() => Capture(settings, async () =>
                {
                    try { await (Task<FollowingActionExecutionPlan>)Call(main, "ResolveFollowingActionPlanAsync", prompt, "input", "result", cancellation.Token); }
                    catch (OperationCanceledException) { canceled = true; }
                    return new OpenAiApiResponse();
                }, null, 200, () => cancellation.Cancel())).GetAwaiter().GetResult();
                Check(canceled, "canceled conditional selection stops instead of applying a previous popup policy");
            }
            prompt.UseAiFollowingAction = false;
            prompt.SelectedFollowingActionPresetId = presentTypo.Id;
            var manual = main.ResolveFollowingActionPlanAsync(prompt, "input", "Typos: none").GetAwaiter().GetResult();
            Check(manual.SelectionMode == "수동 선택" && manual.PresetName == "present_typo" && !manual.PopupSkip,
                "an explicitly saved manual choice remains fixed independently of model output");
            SettingsService.Instance.SaveServerSettings(new ServerSettings { LogPayloads = true, PromptHubUrl = "" });
            LoggingService.StartLogger();
            try
            {
                prompt.SelectedFollowingActionPresetId = noTypo.Id;
                main.ResolveFollowingActionPlanAsync(prompt, "private input sentinel", "private result sentinel").GetAwaiter().GetResult();
                prompt.SelectedFollowingActionPresetId = presentTypo.Id;
                main.ResolveFollowingActionPlanAsync(prompt, "private input sentinel", "private result sentinel").GetAwaiter().GetResult();
                string log = "";
                var deadline = DateTime.UtcNow.AddSeconds(5);
                while (DateTime.UtcNow < deadline)
                {
                    if (File.Exists(SettingsService.LogFilePath))
                        using (var stream = new FileStream(SettingsService.LogFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        using (var reader = new StreamReader(stream)) log = reader.ReadToEnd();
                    if (log.Contains("Preset: present_typo") && log.Contains("PopupSkip: False")) break;
                    Thread.Sleep(10);
                }
                Check(log.Contains("[ Following Action Resolved ]") && log.Contains("Preset: no_typo") &&
                    log.Contains("PopupSkip: True") && log.Contains("Preset: present_typo") && log.Contains("PopupSkip: False") &&
                    !log.Contains("private input sentinel") && !log.Contains("private result sentinel"),
                    "execution log identifies selected mode, candidate and policy without input/result text");
            }
            finally
            {
                LoggingService.StopLogger();
                SettingsService.Instance.SaveServerSettings(new ServerSettings { LogPayloads = false, PromptHubUrl = "" });
            }
        }
    }

    private static Task<JObject[]> ServeSequence(TcpListener listener, string[] responses)
    {
        return Task.Run(async () =>
        {
            var requests = new List<JObject>();
            foreach (string response in responses)
            {
                using (var socket = await listener.AcceptTcpClientAsync())
                using (var stream = socket.GetStream())
                {
                    var header = new List<byte>();
                    while (true)
                    {
                        int value = stream.ReadByte();
                        if (value < 0) throw new IOException("Missing retry HTTP headers");
                        header.Add((byte)value); int n = header.Count;
                        if (n >= 4 && header[n - 4] == 13 && header[n - 3] == 10 && header[n - 2] == 13 && header[n - 1] == 10) break;
                    }
                    string headers = Encoding.ASCII.GetString(header.ToArray());
                    int length = int.Parse(headers.Split(new[] { "\r\n" }, StringSplitOptions.None)
                        .Single(line => line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)).Split(':')[1]);
                    var body = new byte[length]; int read = 0;
                    while (read < length)
                    {
                        int count = await stream.ReadAsync(body, read, length - read);
                        if (count == 0) throw new IOException("Short retry request body");
                        read += count;
                    }
                    requests.Add(JObject.Parse(Encoding.UTF8.GetString(body)));
                    byte[] output = Encoding.UTF8.GetBytes(response);
                    byte[] prefix = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: " + output.Length + "\r\nConnection: close\r\n\r\n");
                    await stream.WriteAsync(prefix, 0, prefix.Length);
                    await stream.WriteAsync(output, 0, output.Length);
                }
            }
            return requests.ToArray();
        });
    }

    private static void PopupRetryPolicyChecks()
    {
        var settings = new ServerSettings { ModelName = "fixture", ServiceProvider = "vllm", LogPayloads = false, PromptHubUrl = "", UseSystemTools = false };
        var prompt = new PromptItem { Title = "retry policy fixture", Prompt = "Review {text}", ToolNone = true, UseAiFollowingAction = true,
            FollowingActionPresets = new List<FollowingActionPreset> {
                new FollowingActionPreset { Name = "no_typo", Description = "No typo", PopupSkip = true, ActionType = PromptActionType.None },
                new FollowingActionPreset { Name = "present_typo", Description = "Typo exists", PopupSkip = false,
                    ActionType = PromptActionType.Clipboard, PostActionHotkey = Keys.F12 }
            } };
        var stalePrompt = JsonConvert.DeserializeObject<PromptItem>(JsonConvert.SerializeObject(prompt));
        stalePrompt.UseAiFollowingAction = false;
        stalePrompt.SelectedFollowingActionPresetId = stalePrompt.FollowingActionPresets[1].Id;
        using (var main = new Form1("guest", false, false))
        using (var popup = new PopupForm(main, new List<PromptItem> { stalePrompt }))
        {
            Set(main, "_currentServerSettings", settings);
            Set(main, "_promptService", new PromptExecutionService(new OpenAiApiService(settings), SettingsService.Instance));
            PopupUiStateService.Instance.SetZOrderMode(PopupZOrderMode.TopOnce);
            popup.SetupForPrompt(stalePrompt, "synthetic input", "synthetic input", false, true);
            popup.FinalizeWithResponse(new HistoryItem { ExecutedPrompt_Id = prompt.Id.ToString(), ExecutedPrompt_Title = prompt.Title,
                ExecutedPrompt_Template = prompt.Prompt, ExecutedPrompt_Content = "fixed synthetic payload", SelectedText = "synthetic input" }, "initial result", "{}");
            // Simulate saving AI selection while an older, manually fixed popup is still open.
            SettingsService.Instance.SavePrompts(new List<PromptItem> { prompt });
            var uiContext = SynchronizationContext.Current;
            Check(uiContext is WindowsFormsSynchronizationContext, "retry fixture has a real WinForms UI context");
            foreach (int number in new[] { 1, 2, 1, 0 })
            {
                string result = number == 1 ? "Typos: none" : "Typos: synthetic misspelling";
                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                settings.BaseUrl = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/v1/chat/completions";
                var server = ServeSequence(listener, new[] {
                    JsonConvert.SerializeObject(new { choices = new[] { new { message = new { role = "assistant", content = result } } } }),
                    SelectionResponse(number == 0 ? "{}" : "{\"preset_id\":" + number + "}")
                });
                string clipboard = ClipboardController.GetText();
                try
                {
                    // Console-driven DoEvents can restore a plain SynchronizationContext between rounds.
                    // Dispatch the handler with the popup's UI context, as an actual WinForms click does.
                    var previousContext = SynchronizationContext.Current;
                    try
                    {
                        SynchronizationContext.SetSynchronizationContext(uiContext);
                        Call(popup, "button2_Click", popup, EventArgs.Empty);
                    }
                    finally { SynchronizationContext.SetSynchronizationContext(previousContext); }
                    var deadline = DateTime.UtcNow.AddSeconds(15);
                    while (Field<bool>(popup, "_isExecutionInProgress") && DateTime.UtcNow < deadline)
                    { Application.DoEvents(); Thread.Sleep(5); }
                    Check(!Field<bool>(popup, "_isExecutionInProgress"), "actual retry handler completes");
                    Check(server.Wait(1000), "retry requests both a new main result and a fresh following-action selection");
                    var requests = server.GetAwaiter().GetResult();
                    var history = popup.GetCurrentHistoryItem();
                    Check(history.ReplacementText == result && history.FollowingActionPopupSkip == (number == 1) &&
                        (GetWindowLong(popup.Handle, -20) & 8) != 0,
                        "retry refreshes contents before starting the completed result's pulse");
                    var releaseTimer = Field<System.Windows.Forms.Timer>(popup, "_topOnceReleaseTimer");
                    var releaseDeadline = DateTime.UtcNow.AddSeconds(3);
                    while (releaseTimer.Enabled && DateTime.UtcNow < releaseDeadline)
                    { Application.DoEvents(); Thread.Sleep(5); }
                    Console.WriteLine("Retry " + number + " released: timerEnabled=" + releaseTimer.Enabled + ", topmost=" + ((GetWindowLong(popup.Handle, -20) & 8) != 0) + ", mode=" + PopupUiStateService.Instance.GetZOrderMode());
                    Check(!releaseTimer.Enabled && (GetWindowLong(popup.Handle, -20) & 8) == 0,
                        "actual retry completion timer releases both skip and configured TopOnce pulses");
                    popup.PulseTopOnceAfterExternalAction();
                    Check(((GetWindowLong(popup.Handle, -20) & 8) != 0) == (number != 1),
                        "retry skip cannot pulse twice while non-skip retains the configured behavior");
                    Check(history.FollowingActionPresetName == (number == 0 ? "" : number == 1 ? "no_typo" : "present_typo") &&
                        history.FollowingActionSelectionMode == (number == 0 ? "AI 선택 실패" : "AI 선택"),
                        "retry history records the newly resolved selection, including visible failure");
                    Check(!history.FollowingActionPostActionExecuted && ClipboardController.GetText() == clipboard,
                        "retry does not repeat text/clipboard application or a following shortcut");
                    Check((string)requests[0]["messages"].Last["content"] == "fixed synthetic payload" &&
                        ((string)requests[1]["messages"].Last["content"]).Contains(result),
                        "retry preserves its captured payload while selecting presentation from its current result");
                }
                finally { listener.Stop(); }
            }
        }
    }

    private static async Task RequestShapeChecks(ServerSettings settings, OpenAiApiService api)
    {
        string originalModel = settings.ModelName;
        string originalProvider = settings.ServiceProvider;
        bool originalTools = settings.UseSystemTools;
        try
        {
            var applyOptions = typeof(OpenAiApiService).GetMethod("ApplyModelSpecificRequestOptions", BindingFlags.Static | BindingFlags.NonPublic);
            string[] providers = { "vllm", "groq", "lm_studio", "unknown" };
            string[] models = { " openai/GPT-OSS-20B ", "tenant/gpt-oss-120b", "Qwen/Qwen3.6-27B", "google/gemma-4-26b", "Gemma4", null, "other" };
            foreach (string provider in providers)
            foreach (string model in models)
            foreach (bool? thinking in new bool?[] { null, false, true })
            {
                var payload = new Dictionary<string, object> { { "keep", 42 }, { "reasoning_effort", "stale" }, { "chat_template_kwargs", "stale" } };
                applyOptions.Invoke(null, new object[] { payload, model, provider, thinking });
                string name = (model ?? "").Trim().ToLowerInvariant();
                bool supportsOptions = provider != "lm_studio";
                string effort = !supportsOptions ? null : name.Contains("gpt-oss-") ? (thinking == true ? "high" : "low") : name.Contains("qwen3.6-27b") ? (thinking == true ? "default" : "none") : null;
                var json = JObject.FromObject(payload);
                Check((string)json["reasoning_effort"] == effort, "provider/model/thinking effort");
                bool gemma = supportsOptions && provider != "groq" && (name.Contains("gemma-4") || name.Contains("gemma4"));
                Check((json["chat_template_kwargs"] != null) == gemma && (!gemma || (bool)json["chat_template_kwargs"]["enable_thinking"] == (thinking == true)), "template options and stale option removal");
                Check((int)json["keep"] == 42, "options retain unrelated fields");
            }
            applyOptions.Invoke(null, new object[] { null, null, null, null });
            Check(!OpenAiApiService.ResolveEnableThinking(null) && !OpenAiApiService.ResolveEnableThinking(false) && OpenAiApiService.ResolveEnableThinking(true), "thinking compatibility API");

            settings.UseSystemTools = false;
            foreach (int kind in new[] { 0, 1, 2 })
            foreach (string system in new[] { null, "", " ", "EXPLICIT" })
            {
                JObject wire = await Capture(settings, () => SendShapeRequest(api, kind, system, CancellationToken.None), Success);
                string expectedSystem = kind == 2 ? (string.IsNullOrEmpty(system) ? null : system) : (string.IsNullOrWhiteSpace(system) ? settings.BaseSystemPrompt : system);
                var messages = (JArray)wire["messages"];
                Check(messages.Count == (kind == 2 ? 2 : 1) + (expectedSystem == null ? 0 : 1), "message count and system fallback");
                Check(expectedSystem == null || (string)messages[0]["content"] == expectedSystem, "system whitespace contract");
                Check((string)messages.Last["content"] == "USER 한글" && (string)wire["model"] == originalModel, "user text and model preserved");
                Check(wire["temperature"] != null && wire["temperature"].Type == JTokenType.Null, "null dictionary temperature retained on wire");
                Check((wire["response_format"] != null) == (kind == 0), "structured output only for single request");
                Check(kind == 1 ? (string)wire["tool_choice"]["function"]["name"] == "pick" && wire["tools"].Count() == 1 : wire["tools"] == null && wire["tool_choice"] == null, "forced tool independent of system tools");
            }
            foreach (string provider in providers)
            foreach (int kind in new[] { 0, 1, 2 })
            {
                settings.ServiceProvider = provider;
                settings.ModelName = "openai/gpt-oss-20b";
                var wire = await Capture(settings, () => SendShapeRequest(api, kind, null, CancellationToken.None), Success);
                Check((string)wire["reasoning_effort"] == (provider == "lm_studio" ? null : "low"), "all request paths apply provider options");
            }
            settings.ServiceProvider = originalProvider;
            settings.ModelName = originalModel;
            SettingsService.Instance.SaveTools(new List<ToolItem> {
                new ToolItem { Name = "allowed", Description = "test", ParametersJson = "{\"type\":\"object\",\"properties\":{}}", ScriptBody = "var result = {};" },
                new ToolItem { Name = "other", Description = "test", ParametersJson = "{\"type\":\"object\",\"properties\":{}}", ScriptBody = "var result = {};" },
                new ToolItem { Name = "inactive", IsActive = false, ParametersJson = "{\"type\":\"object\",\"properties\":{}}", ScriptBody = "var result = {};" }
            });
            settings.UseSystemTools = true;
            foreach (bool history in new[] { false, true })
            foreach (bool disabled in new[] { false, true })
            foreach (string[] allowed in new[] { null, new string[0], new[] { "ALLOWED" }, new[] { "missing" } })
            {
                var wire = await Capture(settings, () => history
                    ? api.GetCompletionWithHistoryAsync(new List<Message> { new Message { Role = "user", Content = "TOOLS" } }, null, true, 0.25, allowed, disabled, CancellationToken.None)
                    : api.GetCompletionAsync("TOOLS", null, false, true, 0.25, disabled, allowed, CancellationToken.None), Success);
                int expected = disabled || (allowed != null && allowed.Contains("missing")) ? 0 : allowed != null && allowed.Length > 0 ? 1 : 2;
                Check((wire["tools"] == null ? 0 : wire["tools"].Count()) == expected && (string)wire["tool_choice"] == (expected > 0 ? "auto" : null), "active tool filtering/override/empty allowlist");
                Check((double)wire["temperature"] == 0.25 && (bool)wire["chat_template_kwargs"]["enable_thinking"], "explicit temperature and thinking preserved");
            }
            settings.UseSystemTools = false;
            foreach (int kind in new[] { 0, 1, 2 })
            {
                using (var cts = new CancellationTokenSource())
                {
                    cts.Cancel();
                    try { await SendShapeRequest(api, kind, null, cts.Token); throw new Exception("pre-cancel ignored"); }
                    catch (OperationCanceledException) { checks++; }
                }
                foreach (string response in new[] { "null", "not JSON" })
                    await Capture(settings, async () => { var result = await SendShapeRequest(api, kind, null, CancellationToken.None); Check(result.Choices[0].FinishReason == "error" && result.RawJson == response, "unusable response visible with original body"); return result; }, response);
                await Capture(settings, async () => { var result = await SendShapeRequest(api, kind, null, CancellationToken.None); Check(result.Choices[0].FinishReason == "error", "HTTP error visible in every request path"); return result; }, "{\"error\":\"test\"}", 400);
                await Capture(settings, async () => { var result = await SendShapeRequest(api, kind, null, CancellationToken.None); Check(result.Choices[0].Message.Content == "OK", "every request path recovers after failure"); return result; }, Success);
            }
        }
        finally
        {
            settings.ModelName = originalModel;
            settings.ServiceProvider = originalProvider;
            settings.UseSystemTools = originalTools;
            SettingsService.Instance.SaveTools(new List<ToolItem>());
        }
    }

    private static async Task<JObject> Capture(ServerSettings settings, Func<Task<OpenAiApiResponse>> action, string response, int status = 200, Action received = null)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        settings.BaseUrl = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/v1/chat/completions";
        var server = Task.Run(async () =>
        {
            using (var socket = await listener.AcceptTcpClientAsync())
            using (var stream = socket.GetStream())
            {
                var header = new List<byte>();
                while (true)
                {
                    int value = stream.ReadByte(); if (value < 0) throw new IOException("Missing HTTP headers");
                    header.Add((byte)value); int n = header.Count;
                    if (n >= 4 && header[n-4] == 13 && header[n-3] == 10 && header[n-2] == 13 && header[n-1] == 10) break;
                }
                string headers = Encoding.ASCII.GetString(header.ToArray());
                int length = int.Parse(headers.Split(new[] { "\r\n" }, StringSplitOptions.None).Single(s => s.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)).Split(':')[1]);
                var body = new byte[length]; int read = 0;
                while (read < length) { int count = await stream.ReadAsync(body, read, length-read); if (count == 0) throw new IOException("Short body"); read += count; }
                received?.Invoke();
                if (response == null) { await Task.Delay(250); return JObject.Parse(Encoding.UTF8.GetString(body)); }
                byte[] output = Encoding.UTF8.GetBytes(response);
                byte[] prefix = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + " Test\r\nContent-Type: application/json\r\nContent-Length: " + output.Length + "\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(prefix, 0, prefix.Length); await stream.WriteAsync(output, 0, output.Length);
                return JObject.Parse(Encoding.UTF8.GetString(body));
            }
        });
        try
        {
            var request = action();
            if (await Task.WhenAny(request, Task.Delay(15000)) != request) throw new TimeoutException("HTTP check exceeded 15s");
            await request;
            return await server;
        }
        finally { listener.Stop(); }
    }

    private static async Task RefinementChecks()
    {
        var assembly = typeof(ServerSettings).Assembly;
        var requestType = assembly.GetType("LMReplacer.PromptRefinementPromptRequest");
        var build = assembly.GetType("LMReplacer.PromptRefinementPromptBuilder").GetMethod("BuildAsync", BindingFlags.Static | BindingFlags.Public);
        string guidePath = Path.Combine(SettingsService.AppFolderPath, "PromptGuide.md");
        string toolGuidePath = Path.Combine(SettingsService.AppFolderPath, "ToolGuide.md");
        File.WriteAllText(guidePath, "GUIDE\n````\ncode\n```\n", Encoding.UTF8);
        File.WriteAllText(toolGuidePath, "TOOL GUIDE\r\n", Encoding.UTF8);
        SettingsService.Instance.SaveTools(new List<ToolItem> {
            new ToolItem { Name = "visible", Description = "VISIBLE DESCRIPTION", ParametersJson = "{\"type\":\"object\"}", ScriptBody = "var result = {};" },
            new ToolItem { Name = "inactive", Description = "HIDDEN DESCRIPTION", IsActive = false, ParametersJson = "{\"type\":\"object\"}", ScriptBody = "var result = {};" }
        });
        try
        {
            var request = Activator.CreateInstance(requestType);
            foreach (var pair in new Dictionary<string, string> { { "Title", "TITLE" }, { "Description", "DESCRIPTION" }, { "CurrentPrompt", "CURRENT {text}" }, { "Arguments", "custom" }, { "AllowedTools", " visible " }, { "ExtractionRegex", "(?s)<final>(.*?)</final>" } })
                requestType.GetProperty(pair.Key).SetValue(request, pair.Value);
            string result = await (Task<string>)build.Invoke(null, new object[] { request, null, null });
            Check(result.Contains("- Title: TITLE") && result.Contains("- Input Text Description: DESCRIPTION") && result.Contains("CURRENT {text}"), "refinement request text preserved");
            Check(result.Contains("- Available Arguments: custom") && result.Contains("- Allowed Tools: visible"), "refinement tool/argument fields");
            Check(result.Contains("<final>결과</final>"), "refinement extraction tag and closing tag");
            Check(result.Contains("- 도구: visible\n  설명: VISIBLE DESCRIPTION") && !result.Contains("HIDDEN DESCRIPTION"), "refinement uses only active catalog tools");
            Check(result.Contains("`````markdown\r\nGUIDE\n````\ncode\n```\r\n`````"), "guide code fence exceeds embedded backtick runs");
            Check(result.Contains("```markdown\r\nTOOL GUIDE\r\n```"), "guide strips only trailing newlines");
            Check(result.Contains("(허브 데이터를 가져올 수 없습니다.)"), "no-Hub refinement remains explicit");
            Check(result == await (Task<string>)build.Invoke(null, new object[] { request, null, null }), "repeated refinement generation is stable");
            File.Delete(guidePath);
            File.Delete(toolGuidePath);
            SettingsService.Instance.SaveTools(new List<ToolItem>());
            result = await (Task<string>)build.Invoke(null, new object[] { null, null, null });
            Check(result.Contains("<|FINAL|>결과</|FINAL|>") && result.Contains("- Allowed Tools: None"), "null refinement request retains defaults");
            Check(result.Contains("(PromptGuide.md 파일을 찾을 수 없습니다.)") && result.Contains("(ToolGuide.md 파일을 찾을 수 없습니다.)"), "missing guides retain visible fallback");
        }
        finally { SettingsService.Instance.SaveTools(new List<ToolItem>()); }
    }

    private static void RegexPreviewChecks(SettingForm form)
    {
        string[][] cases = {
            new[] { null, "실제: (미설정)", "실제: (미설정)" },
            new[] { " \t", "실제: (미설정)", "실제: (미설정)" },
            new[] { "not-a-tag", "실제: (태그 인식 안 됨)", "실제: (태그 인식 안 됨)" },
            new[] { "<>", "실제: (태그 인식 안 됨)", "실제: (태그 인식 안 됨)" },
            new[] { "<a>.*?</a>", "실제: <a>, </a>", "실제: <a> ... </a>" },
            new[] { @"\<\|FINAL\|\>x\<\|/FINAL\|\>", "실제: <|FINAL|>, <|/FINAL|>", "실제: <|FINAL|> ... <|/FINAL|>" },
            new[] { "(?<named>.*)<literal>", "실제: <literal>", "실제: <literal>" },
            new[] { "(?<named>.*)", "실제: (태그 인식 안 됨)", "실제: (태그 인식 안 됨)" },
            new[] { "</?tag>", "실제: <tag>, </tag>", "실제: <tag> ... </tag>" },
            new[] { "<|/?FINAL|>", "실제: <|FINAL|>, <|/FINAL|>", "실제: <|FINAL|> ... <|/FINAL|>" },
            new[] { "<a><a><A>", "실제: <a>, <A>", "실제: <a> ... <A>" },
            new[] { "<a>\r\n<b>", "실제: <a>, <b>", "실제: <a> ... <b>" },
            new[] { "<a<b>c>", "실제: <b>", "실제: <b>" },
            new[] { "<broken\nline>", "실제: (태그 인식 안 됨)", "실제: (태그 인식 안 됨)" },
            new[] { "<tag attr='x'>", "실제: <tag attr='x'>", "실제: <tag attr='x'>" },
            new[] { "<|/?FINAL|><|FINAL|>", "실제: <|FINAL|>, <|/FINAL|>", "실제: <|FINAL|> ... <|/FINAL|>" },
            new[] { "(?s)<a>[", "실제: <a>", "실제: <a>" }
        };
        foreach (var fixture in cases)
        {
            Check((string)Call(form, "BuildRegexTagPreviewText", fixture[0], false) == fixture[1], "removal preview literal output: " + fixture[0]);
            Check((string)Call(form, "BuildRegexTagPreviewText", fixture[0], true) == fixture[2], "extraction preview literal output: " + fixture[0]);
            Field<TextBox>(form, "txtRemovalRegex").Text = fixture[0] ?? "";
            Field<TextBox>(form, "txtExtractionRegex").Text = fixture[0] ?? "";
            Check(Field<Label>(form, "LblRemover").Text == fixture[1], "actual removal label updates");
            Check(Field<Label>(form, "LblExtractor").Text == fixture[2], "actual extraction label updates");
        }
        string large = new string('x', 30000) + "<a><a></a>";
        for (int round = 0; round < 3; round++)
            Check((string)Call(form, "BuildRegexTagPreviewText", large, true) == "실제: <a> ... </a>", "large/repeated regex preview stable");
    }

    private static void UiChecks(ServerSettings settings)
    {
        SettingsService.Instance.SaveServerSettings(settings);
        using (var form = new SettingForm())
        {
            RegexPreviewChecks(form);
            var task = new PromptItem { Title = "Linked task" };
            Set(form, "_prompts", new List<PromptItem> { task }); Set(form, "_currentItem", task);
            Call(form, "LoadSystemPromptSettings", settings);
            var editor = Field<ComboBox>(form, "cmbsyssettingselect");
            var picker = Field<ComboBox>(form, "cmbSysselect");
            var name = Field<TextBox>(form, "txtsysname");
            var text = Field<TextBox>(form, "txtBaseSystemPrompt");
            Check(editor.Items.Count == 2 && name.ReadOnly && text.Text == "GLOBAL", "global/new editor choices");
            editor.SelectedIndex = 1;
            Check(name.Text == "" && text.Text == "", "new editor clears fields");
            var first = new SystemPromptPreset { Name = "Reusable", Content = "VERSION ONE" };
            var presets = new List<SystemPromptPreset> { first };
            Call(form, "PersistSystemPromptCatalog", presets, "GLOBAL");
            Call(form, "RefreshSystemPromptLists", (object)first.Id);
            Check(name.Text == "Reusable" && text.Text == "VERSION ONE", "saved selection loads name and body");
            Check((string)Call(form, "GetBaseSystemPromptToSave") == "GLOBAL", "server save does not use named editor text as global default");
            Check(SettingsService.Instance.LoadServerSettings().BaseSystemPrompt == "GLOBAL", "catalog save preserves global");
            picker.SelectedItem = picker.Items.OfType<SystemPromptPreset>().Single(); Call(form, "ApplySystemPromptSelection");
            SettingsService.Instance.SavePrompts(new List<PromptItem> { task });
            var updated = new SystemPromptPreset { Id = first.Id, Name = "Renamed", Content = "VERSION TWO" };
            Call(form, "PersistSystemPromptCatalog", new List<SystemPromptPreset> { updated }, "GLOBAL");
            Call(form, "RefreshSystemPromptLists", (object)updated.Id);
            var savedTask = JsonConvert.DeserializeObject<List<PromptItem>>(File.ReadAllText(SettingsService.PromptsFilePath)).Single();
            SettingsService.Instance.InvalidateCache(); var reloaded = SettingsService.Instance.LoadServerSettings();
            Check(reloaded.SystemPrompts.Single().Id == first.Id && reloaded.SystemPrompts.Single().Name == "Renamed", "rename retains ID after reload");
            Check(Resolve(savedTask, reloaded) == "VERSION TWO", "persisted task resolves edited text after reload");
            Fails<ArgumentException>(() => Call(form, "PersistSystemPromptCatalog", new List<SystemPromptPreset> { updated, updated }, "GLOBAL"));
            Check(SettingsService.Instance.LoadServerSettings().SystemPrompts.Count == 1, "invalid catalog never overwrites settings");
            var unsaved = new SystemPromptPreset { Id = first.Id, Name = "Unsaved", Content = "UNSAVED" };
            using (var locked = File.Open(SettingsService.ServerConfigFilePath, FileMode.Open, FileAccess.Read, FileShare.None))
                Fails<IOException>(() => Call(form, "PersistSystemPromptCatalog", new List<SystemPromptPreset> { unsaved }, "GLOBAL"));
            Check(SettingsService.Instance.LoadServerSettings().SystemPrompts.Single().Content == "VERSION TWO", "failed write preserves cached saved data");
            updated = new SystemPromptPreset { Id = first.Id, Name = "Recovered", Content = "RECOVERED" };
            Call(form, "PersistSystemPromptCatalog", new List<SystemPromptPreset> { updated }, "GLOBAL");
            Check(Resolve(task, SettingsService.Instance.LoadServerSettings()) == "RECOVERED", "write recovers after lock");
            picker.SelectedIndex = 0; Call(form, "ApplySystemPromptSelection"); SettingsService.Instance.SavePrompts(new List<PromptItem> { task });
            Call(form, "PersistSystemPromptCatalog", new List<SystemPromptPreset>(), "GLOBAL");
            Call(form, "RefreshSystemPromptLists", new object[] { null });
            Check(SettingsService.Instance.LoadServerSettings().SystemPrompts.Count == 0, "catalog removal persisted");
            task.SystemPrompt = "IMPORTED"; Call(form, "LoadSystemPromptSelection"); Call(form, "ApplySystemPromptSelection");
            Check(task.SystemPrompt == "IMPORTED" && task.SystemPromptId == null, "legacy imported text preserved");
            picker.SelectedIndex = 0; Call(form, "ApplySystemPromptSelection");
            Check(Resolve(task, SettingsService.Instance.LoadServerSettings()) == "GLOBAL", "explicit default clears legacy override");
        }
    }

    private static void PopupChecks()
    {
        PopupArgumentChecks();
        using (var popup = new PopupForm())
        {
            var source = Field<TextBox>(popup, "txtAfter"); var preview = Field<RichTextBox>(popup, "_markdownPreview"); var button = Field<Button>(popup, "btnMD");
            string raw = "# Title\r\n**bold** and *italic*\r\n- item\r\n> quote\r\n```csharp\r\n**literal**\r\n```\r\n<script>alert('x')</script>";
            raw += "\r\nArrow: $\\rightarrow$";
            source.Text = raw; Click(button);
            Check(Field<bool>(popup, "_showMarkdown") && button.Text == "일반 텍스트", "wired Markdown toggle");
            Check(preview.Text.Contains("Title") && !preview.Text.Contains("# Title") && preview.Text.Contains("**literal**"), "heading render and literal code block");
            preview.Select(preview.Text.IndexOf("bold"), 4); Check(preview.SelectionFont.Bold, "bold style");
            Check(preview.Text.Contains("<script>alert('x')</script>"), "HTML is inert literal text");
            Check(source.Text == raw, "source retained for copy/insertion");
            Check(preview.Rtf.Contains("\\pict"), "popup result renders math without altering copy/insertion source");
            source.Text = "## New result\r\n**changed**";
            Check(preview.Text.Contains("New result") && !preview.Text.Contains("#"), "result change refreshes renderer");
            for (int i = 0; i < 4; i++) Click(button);
            Check(source.Text == "## New result\r\n**changed**", "repeated toggles retain source");
            source.Text = ""; Check(preview.Text == "", "empty output");
            Click(button); Check(!Field<bool>(popup, "_showMarkdown") && button.Text == "마크다운", "return to plain mode");
        }
    }

    private static void PopupArgumentChecks()
    {
        AssertArgumentDisplay(null, " ", null, "");
        AssertArgumentDisplay(null, "한글\nline\r\nend", null, "{text}\r\n\r\n한글\r\nline\r\nend");
        AssertArgumentDisplay(new PromptItem { Prompt = "literal", Arguments = null }, "not used", null, "");
        AssertArgumentDisplay(new PromptItem { Prompt = "{text}" }, null, null, "{text}\r\n\r\n");
        var prompt = new PromptItem { Prompt = "{text} {clipboard} {red} {green} {blue} {rag} {speech} {full text} {custom}", RagContent = "RAG\nline" };
        var values = new Dictionary<string, string> {
            { "CLIPBOARD", "clip" }, { "RED", "red" }, { "green", "green" }, { "Blue", "blue" },
            { "custom", "custom\nline" }, { "full text", "PRIVATE FULL" }, { "speech", "PRIVATE SPEECH" },
            { "text", "IGNORED OVERRIDE" }, { "rag", "IGNORED RAG" }, { " extra ", "extra" }, { " ", "empty key" }
        };
        string separator = "\r\n\r\n---------------------------\r\n";
        string expected = string.Join(separator, new[] {
            "{text}\r\n\r\nsource", "{clipboard}\r\n\r\nclip", "{red}\r\n\r\nred", "{green}\r\n\r\ngreen", "{blue}\r\n\r\nblue",
            "{rag}\r\n\r\nRAG\r\nline", "{custom}\r\n\r\ncustom\r\nline", "{extra}\r\n\r\nextra"
        });
        AssertArgumentDisplay(prompt, "source", values, expected);
        AssertArgumentDisplay(new PromptItem { Prompt = "{clipboard} {red} {custom}" }, "unused", null, "");
        AssertArgumentDisplay(new PromptItem { Prompt = "{custom}" }, "unused", new Dictionary<string, string> { { "CUSTOM", null } }, "{custom}\r\n\r\n");
        AssertArgumentDisplay(new PromptItem { Prompt = "{text}" }, "literal {extra}", new Dictionary<string, string> { { "extra", "suppressed" } }, "{text}\r\n\r\nliteral {extra}");
        AssertArgumentDisplay(new PromptItem { Prompt = "", Arguments = new List<string> { "Custom", "custom" } }, "unused", new Dictionary<string, string> { { "custom", "same" } }, "{Custom}\r\n\r\nsame" + separator + "{custom}\r\n\r\nsame");
        string large = new string('x', 16000);
        AssertArgumentDisplay(new PromptItem { Prompt = "{text}" }, large, null, "{text}\r\n\r\n" + large);
    }

    private static void AssertArgumentDisplay(PromptItem prompt, string text, IDictionary<string, string> values, string expected)
    {
        using (var popup = new PopupForm { PendingPrompt = prompt, OriginalText = text, OriginalFullText = "PRIVATE FULL" })
        {
            popup.SetArgumentValues(values ?? new Dictionary<string, string>());
            var before = Field<TextBox>(popup, "txtBefore");
            Check(before.Text == expected, "exact argument display: " + (prompt == null ? "null prompt" : prompt.Prompt));
            popup.SetArgumentValues(values ?? new Dictionary<string, string>());
            Check(before.Text == expected, "repeated argument display retains exact output");
        }
    }

    private static void ReasoningHistoryChecks()
    {
        string separator = Environment.NewLine + Environment.NewLine;
        var samples = new[] {
            Tuple.Create<string, string>(null, "old reasoning"),
            Tuple.Create("null", "old reasoning"),
            Tuple.Create("{}", (string)null),
            Tuple.Create("{\"choices\":[{\"message\":{\"reasoning_content\":\" primary \",\"reasoning\":\"legacy\"}}],\"output\":[{\"reasoning\":\"output\"}]}", "primary"),
            Tuple.Create("{\"choices\":[{\"message\":{\"reasoning_content\":\" \",\"reasoning\":\" legacy \"}}]}", "legacy"),
            Tuple.Create("{\"choices\":[null,{\"message\":{\"reasoning\":\"ignored second choice\"}}],\"output\":[{\"reasoning\":\" fallback \"}]}", "fallback"),
            Tuple.Create("{\"choices\":[],\"response\":{\"output\":[{\"type\":\"reasoning\",\"text\":\" nested \"}]}}", "nested"),
            Tuple.Create("{\"output\":[null,{\"type\":\"message\",\"text\":\"ignored\",\"reasoning\":\" direct \"},{\"type\":\"ReAsOnInG\",\"text\":\" first \",\"content\":[null,{\"type\":\"reasoning_text\",\"text\":\" second \"},{\"type\":\"output_text\",\"text\":\"ignored\"}]},{\"reasoning\":\"direct\"}],\"response\":{\"output\":[{\"reasoning\":\"third\",\"content\":[{\"type\":\"ReAsOnInG_TeXt\",\"text\":\"second\"},{\"type\":\"reasoning_text\",\"text\":\"SECOND\"}]}]}}", string.Join(separator, new[] { "direct", "first", "second", "third", "SECOND" })),
            Tuple.Create("{\"output\":[{\"type\":\"message\",\"text\":\"not reasoning\",\"content\":[{\"type\":\"output_text\",\"text\":\"not reasoning\"}]}]}", (string)null),
            Tuple.Create("{\"output\":[{\"reasoning\":\"same\"}],\"response\":{\"output\":[{\"reasoning\":\" same \"}]}}", "same"),
            Tuple.Create("{\"output\":[null,{\"type\":\"reasoning\",\"text\":null,\"content\":[null,{\"type\":\"reasoning_text\",\"text\":\" \"}]}]}", (string)null),
            Tuple.Create("{\"choices\":[{\"message\":{\"reasoning_content\":\" first\\nsecond \"}}]}", "first\nsecond"),
            Tuple.Create(JsonConvert.SerializeObject(new OpenAiApiResponse { Output = new List<ResponseOutput> { new ResponseOutput { Reasoning = new string('x', 16000) } } }), new string('x', 16000))
        };
        using (var popup = new PopupForm())
        foreach (var sample in samples)
        {
            var response = sample.Item1 == null ? null : JsonConvert.DeserializeObject<OpenAiApiResponse>(sample.Item1);
            string originalResponse = JsonConvert.SerializeObject(response);
            var entry = new HistoryItem { ExecutedPrompt_ReasoningContent = "old reasoning" };
            Action apply = () => Call(popup, "PopulateResponseEntry", entry, "result\ntext", "raw", null, null, null, response, -1L);
            apply();
            Check(entry.ExecutedPrompt_ReasoningContent == sample.Item2, "history reasoning precedence/order/case/optional content");
            Check(entry.ReplacementText == "result\r\ntext", "reasoning projection preserves result text normalization");
            Check(JsonConvert.SerializeObject(response) == originalResponse, "reasoning projection leaves response JSON unchanged");
            string saved = JsonConvert.SerializeObject(entry);
            apply();
            Check(JsonConvert.SerializeObject(entry) == saved, "repeated reasoning projection retains history output");
        }
    }

    private static void RenderMath(RichTextBox target, string content)
    {
        try { typeof(ServerSettings).Assembly.GetType("LMReplacer.MarkdownTextRenderer").GetMethod("RenderInto", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { target, content }); }
        catch (TargetInvocationException ex) { throw ex.InnerException; }
    }

    private static void MathChecks()
    {
        using (var box = new RichTextBox { Width = 900, Height = 500, BackColor = System.Drawing.Color.White, Font = new System.Drawing.Font("Segoe UI", 12) })
        {
            foreach (string formula in new[] { @"$\rightarrow$", @"\(\frac{a^2+b^2}{\sqrt{c}}\)", @"$$\sum_{i=1}^{n} i = \frac{n(n+1)}{2}$$", "\\[\r\n\\alpha + \\beta = \\infty\r\n\\]" })
            {
                RenderMath(box, formula);
                if (!box.Rtf.Contains("\\pict") && !box.Rtf.Contains("\\object"))
                    Console.WriteLine("Math diagnostic: text=" + box.Text + "; RTF=" + box.Rtf.Substring(0, Math.Min(240, box.Rtf.Length)));
                Check(box.Rtf.Contains("\\pict") || box.Rtf.Contains("\\object"), "formula is an embedded image: " + formula);
                Check(!box.Text.Contains("\\"), "formula commands are rendered, not displayed literally");
            }
            RenderMath(box, @"**Value $\alpha$** and $\rightarrow$ next.");
            Check(box.Text.Contains("Value") && box.Text.Contains("next."), "math and formatted surrounding text coexist");
            RenderMath(box, "```latex\r\n$\\rightarrow$\r\n$$\\frac{a}{b}$$\r\n```\r\n`$\\alpha$` and `$$\\beta$$`");
            Check(box.Text.Contains(@"$\rightarrow$") && box.Text.Contains(@"$$\frac{a}{b}$$") && box.Text.Contains(@"$$\beta$$"), "fenced and inline code remain literal");
            Check(!box.Rtf.Contains("\\pict"), "code is not converted into equation images");
            RenderMath(box, @"cost $5 and $10; escaped \$price\$; unfinished $math");
            Check(box.Text.Contains("$5 and $10") && !box.Rtf.Contains("\\pict"), "currency and unmatched/escaped dollars preserved");
            RenderMath(box, @"$\notARealMathCommand{a}$ and $\rightarrow$");
            Check(box.Text.Contains(@"$\notARealMathCommand{a}$") && box.Rtf.Contains("\\pict"), "invalid math remains visible while valid math recovers");
            box.Select(0, 1);
            Check(box.SelectionColor == System.Drawing.Color.Firebrick, "unsupported equation has visible error style");
            string large = "$" + new string('x', 4097) + "$";
            RenderMath(box, large);
            Check(box.Text.Contains(large), "oversized formula retained without image allocation");
            string nested = "$" + new string('{', 33) + "x" + new string('}', 33) + "$";
            RenderMath(box, nested);
            Check(box.Text.Contains(nested), "over-nested formula retained safely");
            RenderMath(box, "# Math preview\r\nArrow: $\\rightarrow$\r\nFraction: $\\frac{a^2+b^2}{\\sqrt{c}}$\r\n$$\\sum_{i=1}^{n} i = \\frac{n(n+1)}{2}$$\r\n\\[\\alpha+\\beta=\\infty\\]\r\n`$\\rightarrow$` remains code.");
            box.Select(0, 4);
            Check(box.SelectionAlignment == HorizontalAlignment.Left, "display math does not center preceding Markdown");
            box.Select(box.Text.IndexOf("remains code."), 2);
            Check(box.SelectionAlignment == HorizontalAlignment.Left, "paragraph alignment restored after display math");
            using (var bitmap = PaintRichText(box))
            {
                bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "math-preview.png"));
            }
            RenderMath(box, @"$\rightarrow$");
            using (var bitmap = PaintRichText(box))
            {
                int ink = 0;
                for (int x = 3; x < bitmap.Width-3; x++)
                    for (int y = 3; y < bitmap.Height-3; y++)
                    {
                        var pixel = bitmap.GetPixel(x, y);
                        if (pixel.R < 150 && pixel.G < 150 && pixel.B < 150) ink++;
                    }
                Check(ink > 5 && ink < bitmap.Width * bitmap.Height / 10, "arrow image actually paints visible ink on a white page");
            }
        }
    }

    private static System.Drawing.Bitmap PaintRichText(RichTextBox box)
    {
        var bitmap = new System.Drawing.Bitmap(box.Width, box.Height);
        using (var graphics = System.Drawing.Graphics.FromImage(bitmap))
        {
            graphics.Clear(System.Drawing.Color.White);
            var area = new PrintRect { Right = (int)(box.Width * 1440 / graphics.DpiX), Bottom = (int)(box.Height * 1440 / graphics.DpiY) };
            var range = new PrintRange { Area = area, Page = area, Chars = new PrintChars { Start = 0, End = -1 } };
            IntPtr data = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(PrintRange)));
            IntPtr device = graphics.GetHdc();
            try
            {
                range.Hdc = range.Target = device;
                Marshal.StructureToPtr(range, data, false);
                SendMessage(box.Handle, 0x400 + 57, new IntPtr(1), data);
                SendMessage(box.Handle, 0x400 + 57, IntPtr.Zero, IntPtr.Zero);
            }
            finally { graphics.ReleaseHdc(device); Marshal.FreeHGlobal(data); }
        }
        return bitmap;
    }

    private static void ModeChecks(string sandbox, string sandboxRoot)
    {
        var service = PopupUiStateService.Instance;
        service.SetShowMarkdown(false);
        service.SavePopupLocation(123, 456);
        service.SetZOrderMode(PopupZOrderMode.AlwaysOff);
        using (var popup = new PopupForm())
        {
            Click(Field<Button>(popup, "btnMD"));
            Check(Field<bool>(popup, "_showMarkdown"), "Markdown chosen in popup");
            popup.Close();
        }
        Set(service, "_cachedState", null);
        using (var reopened = new PopupForm())
        {
            Check(Field<bool>(reopened, "_showMarkdown"), "Markdown restored after close and cache/disk reload");
            Check(Field<Button>(reopened, "btnMD").Text == "일반 텍스트", "restored toggle label");
            Field<TextBox>(reopened, "txtAfter").Text = @"$\rightarrow$";
            Check(Field<RichTextBox>(reopened, "_markdownPreview").Rtf.Contains("\\pict"), "restored Markdown renders new results with math");
        }
        ChildMode(sandbox, sandboxRoot, true);
        Check(service.Load().PopupLocationX == 123 && service.Load().PopupLocationY == 456 && service.Load().ZOrderMode == PopupZOrderMode.AlwaysOff, "mode toggle preserves position and z-order");
        using (var locked = File.Open(PopupUiStateService.StateFilePath, FileMode.Open, FileAccess.Read, FileShare.None))
            Fails<IOException>(() => service.SetShowMarkdown(false));
        Check(service.Load().ShowMarkdown, "failed save does not change cached mode");
        Check(JObject.Parse(File.ReadAllText(PopupUiStateService.StateFilePath)).Value<bool>("ShowMarkdown"), "failed save preserves disk mode");
        using (var popup = new PopupForm())
        {
            Click(Field<Button>(popup, "btnMD"));
            Check(!Field<bool>(popup, "_showMarkdown"), "plain selection succeeds after lock released");
            popup.Close();
        }
        ChildMode(sandbox, sandboxRoot, false);
        Set(service, "_cachedState", null);
        using (var reopened = new PopupForm()) Check(!Field<bool>(reopened, "_showMarkdown"), "plain restored after closing");
        File.WriteAllText(PopupUiStateService.StateFilePath, "{\"ZOrderMode\":2,\"PopupLocationX\":321,\"PopupLocationY\":654}");
        Set(service, "_cachedState", null);
        Check(!service.Load().ShowMarkdown && service.Load().PopupLocationX == 321, "older settings without mode preserve plain default and location");
        service.SetShowMarkdown(true); service.SavePopupLocation(8, 9); service.SetZOrderMode(PopupZOrderMode.BehindActive);
        Set(service, "_cachedState", null);
        Check(service.Load().ShowMarkdown && service.Load().PopupLocationX == 8, "other popup settings retain Markdown selection");
        service.SetShowMarkdown(false);
    }

    private static void ChildMode(string sandbox, string sandboxRoot, bool expected)
    {
        var start = new System.Diagnostics.ProcessStartInfo
        {
            FileName = Assembly.GetExecutingAssembly().Location,
            Arguments = "\"" + sandbox.TrimEnd('\\') + "\" \"" + sandboxRoot.TrimEnd('\\') + "\" " + expected,
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden
        };
        using (var child = System.Diagnostics.Process.Start(start))
        {
            if (!child.WaitForExit(10000)) { child.Kill(); throw new TimeoutException("Mode reload child timed out"); }
            Check(child.ExitCode == 0, "fresh process restores saved mode " + expected);
        }
    }
}
