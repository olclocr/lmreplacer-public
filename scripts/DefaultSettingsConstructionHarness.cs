using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using LMReplacer;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static class DefaultSettingsConstructionHarness
{
    private static readonly Assembly App = typeof(ServerSettings).Assembly;
    private static readonly Type BundleType = App.GetType("LMReplacer.DefaultSettingsBundle");
    private static readonly object Provider = App.GetType("LMReplacer.DefaultSettingsProvider").GetProperty("Instance").GetValue(null);
    private static int checks;
    private static string LocalPath => Path.Combine(SettingsService.AppFolderPath, "default_settings.local.json");

    private static void Check(bool valid, string message)
    {
        if (!valid) throw new Exception(message);
        checks++;
    }

    private static object Call(string method, params object[] args)
    {
        try { return Provider.GetType().GetMethod(method).Invoke(Provider, args); }
        catch (TargetInvocationException ex) { throw ex.InnerException; }
    }

    private static object Bundle(string json) => JsonConvert.DeserializeObject(json, BundleType);

    private static void WriteLocal()
    {
        var local = JObject.Parse(@"{
            'schema_version':1,
            'server_settings':{'base_url':'http://127.0.0.1:1/local','model_name':'local','api_key':'LOCAL TEST KEY','ocr_api_url':'http://127.0.0.1:1/ocr','ocr_model_name':'local-ocr','prompt_hub_url':'http://127.0.0.1:1/local-hub','temperature':0.7},
            'stt_settings':{'web_socket_url':'ws://127.0.0.1:1/local','chunk_milliseconds':90,'main_panel_manual_prompt_count':3,'manual_prompt_ids':['local-one','local-two','local-three']},
            'main_panel_settings':{'manual_prompt_count':2,'capture_overlay_red_width':222},
            'axis1_ui_state':{'popup_location_x':12,'popup_location_y':34},
            'prompts':[{'Title':'local prompt','Prompt':'{text}'}]
        }");
        local["tools"] = JArray.FromObject(new[] { new ToolItem { Name = "local_tool", ParametersJson = "{\"type\":\"object\"}", ScriptBody = "var result = {};" } });
        File.WriteAllText(LocalPath, local.ToString());
    }

    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify();
            string root = Path.GetFullPath(args[0]).TrimEnd('\\') + "\\";
            string sandbox = Path.GetFullPath(args[1]).TrimEnd('\\') + "\\";
            Check(root.StartsWith(sandbox, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("default-construction-"), "test-owned directory required");
            Check(string.Equals(root, AppDomain.CurrentDomain.BaseDirectory, StringComparison.OrdinalIgnoreCase), "assembly base directory is isolated");
            Check(Path.GetFullPath(SettingsService.AppFolderPath).StartsWith(root, StringComparison.OrdinalIgnoreCase), "settings writes stay isolated");
            WriteLocal();
            ServerConstruction();
            SttAndPanelConstruction();
            CatalogConstruction();
            FailureAndRecovery();
            Console.WriteLine("Default settings construction passed: " + checks + " checks against production assembly.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static void ServerConstruction()
    {
        var bundle = Bundle(@"{'bootstrap_webhub_url':'http://bootstrap.test','server_settings':{'base_url':'','model_name':'remote','api_key':'REMOTE TEST KEY','ocr_api_key':'REMOTE OCR KEY','temperature':0,'use_system_tools':false}}");
        foreach (string user in new[] { null, "", " GUEST ", " user 한글 " })
        {
            var preserved = new ServerSettings { ApiKey = "PRIVATE TEST KEY", OcrApiKey = null, UserId = user };
            var preset = new SystemPromptPreset { Name = "local", Content = "instructions" };
            preserved.SystemPrompts.Add(preset);
            var result = (ServerSettings)Call("CreateServerSettings", bundle, preserved, "http://effective.test");
            Check(result.BaseUrl == "" && result.ModelName == "remote" && result.OcrModelName == "local-ocr", "remote override and missing local-field fallback");
            Check(result.ApiKey == "PRIVATE TEST KEY" && result.OcrApiKey == null, "preserved credentials including explicit null win over bundle defaults");
            Check(result.UserId == (user == " user 한글 " ? "user 한글" : "guest"), "user identity normalization retained");
            Check(ReferenceEquals(result.SystemPrompts, preserved.SystemPrompts) && ReferenceEquals(result.SystemPrompts[0], preset), "saved system catalog identity retained");
            Check(result.PromptHubUrl == "http://effective.test" && result.Temperature == 0 && !result.UseSystemTools, "effective Hub and explicit zero/false overrides");
        }
        var defaults = (ServerSettings)Call("CreateServerSettings", bundle, null, null);
        Check(defaults.PromptHubUrl == "http://bootstrap.test" && defaults.ApiKey == "REMOTE TEST KEY", "bootstrap Hub fallback without preserved settings");
        var direct = Bundle(@"{'server_settings':{'prompt_hub_url':' http://remote.test '}}");
        Check(((ServerSettings)Call("CreateServerSettings", direct, null, "http://effective.test")).PromptHubUrl == "http://remote.test", "explicit Hub takes precedence and is trimmed");
        var partial = Bundle(@"{'server_settings':{}}");
        Check(((ServerSettings)Call("CreateServerSettings", partial, null, null)).PromptHubUrl == "http://127.0.0.1:1/local-hub", "local Hub is retained when remote Hub is missing");
        var blank = Bundle(@"{'server_settings':{'prompt_hub_url':' '}}");
        Check(((ServerSettings)Call("CreateServerSettings", blank, null, null)).PromptHubUrl == " ", "explicit blank Hub retains existing clearing semantics");
    }

    private static void SttAndPanelConstruction()
    {
        var bundle = Bundle(@"{'stt_settings':{'web_socket_url':'','chunk_milliseconds':17,'mode':0,'window_width':999,'main_panel_manual_prompt_count':3,'manual_prompt_ids':[' remote-one ','remote-two','remote-three']},'main_panel_settings':{'manual_prompt_count':2,'capture_overlay_red_width':444},'axis1_ui_state':{'popup_location_y':56}}");
        var stt = (SttSettings)Call("CreateSttSettings", bundle, new SttSettings { WindowWidth = 311, WindowHeight = 322, WindowX = -12, WindowY = 42, AlwaysOnTop = false });
        Check(stt.WebSocketUrl == "" && stt.ChunkMilliseconds == 50 && stt.Mode == SttInteractionMode.StandAlone, "STT blank/zero and minimum chunk semantics");
        Check(stt.WindowWidth == 311 && stt.WindowHeight == 322 && stt.WindowX == -12 && stt.WindowY == 42 && !stt.AlwaysOnTop, "STT saved window geometry and z-order retained");
        var panel = (MainPanelSettings)Call("CreateMainPanelSettings", bundle, null);
        Check(panel.CaptureOverlayRedWidth == 444 && panel.ManualPromptCount == 2 && panel.ManualPromptIds.SequenceEqual(new[] { "remote-one", "remote-two" }), "modern panel defaults override legacy STT fields and normalize IDs");
        var preserved = new MainPanelSettings { CapturePanelPinned = true, LayoutLocked = false, CaptureOverlayRedWidth = 777, CaptureOverlayThickness = 99, ManualPromptCount = 3, ManualPromptIds = new List<string> { " saved " }, ManualPromptId = "primary", LastPromptId = "last", ShowRed = false, PinnedTargetProcessName = "target", MenuButtonOrder = new List<MainPanelMenuButton> { MainPanelMenuButton.Stt }, DetachedButtons = new List<MainPanelDetachedButton> { new MainPanelDetachedButton { Button = MainPanelMenuButton.Ocr, X = 23, Y = 45 } } };
        panel = (MainPanelSettings)Call("CreateMainPanelSettings", bundle, preserved);
        Check(panel.CapturePanelPinned && !panel.LayoutLocked && panel.CaptureOverlayRedWidth == 777 && panel.CaptureOverlayThickness == 5, "panel saved geometry, pin and lock retained with existing bounds normalization");
        Check(panel.ManualPromptCount == 3 && panel.ManualPromptIds.SequenceEqual(new[] { "saved", "primary", "primary" }) && panel.ShowRed == false && panel.PinnedTargetProcessName == "target", "saved selection and local visibility win over remote values");
        Check(panel.MenuButtonOrder[0] == MainPanelMenuButton.Stt && panel.DetachedButtons.Single().X == 23 && !ReferenceEquals(panel.DetachedButtons[0], preserved.DetachedButtons[0]), "layout order retained and detached positions cloned");
        Check(preserved.ManualPromptIds.Single() == " saved " && preserved.CaptureOverlayThickness == 99, "construction does not normalize the saved source in place");
        var popup = JObject.FromObject(Call("CreatePopupUiState", bundle));
        Check((int)popup["PopupLocationX"] == 12 && (int)popup["PopupLocationY"] == 56, "popup local/remote field precedence");
        var localStt = (SttSettings)Call("CreateSttSettings", null, null);
        Check(localStt.ChunkMilliseconds == 90 && localStt.WebSocketUrl == "ws://127.0.0.1:1/local", "null STT bundle uses local defaults");
        Check(((MainPanelSettings)Call("CreateMainPanelSettings", null, null)).CaptureOverlayRedWidth == 222, "null panel bundle uses local defaults");
    }

    private static void CatalogConstruction()
    {
        var sourcePrompt = new PromptItem { Title = "source", Prompt = "{custom}", Arguments = new List<string> { "custom" } };
        var valid = new ToolItem { Name = "valid_tool", ParametersJson = "{\"type\":\"object\"}", ScriptBody = "var result = {};" };
        var invalid = new ToolItem { Name = "invalid_tool", ParametersJson = "bad JSON", ScriptBody = "var result = {};" };
        object bundle = Bundle("{}");
        BundleType.GetProperty("Prompts").SetValue(bundle, new List<PromptItem> { sourcePrompt });
        BundleType.GetProperty("Tools").SetValue(bundle, new List<ToolItem> { valid, invalid });
        var prompts = (List<PromptItem>)Call("CreatePrompts", bundle);
        Check(prompts.Single().Id == sourcePrompt.Id && !ReferenceEquals(prompts[0], sourcePrompt), "prompt clone retains ID with independent object");
        prompts[0].Arguments.Add("extra");
        Check(sourcePrompt.Arguments.SequenceEqual(new[] { "custom" }), "prompt nested arguments are isolated");
        var tools = (List<ToolItem>)Call("CreateTools", bundle);
        Check(tools[0].IsActive && !tools[1].IsActive && !string.IsNullOrWhiteSpace(tools[1].ValidationError), "real tool validation disables invalid cloned definitions visibly");
        Check(invalid.IsActive && invalid.ValidationError == null && !ReferenceEquals(tools[0], valid), "tool validation does not mutate the source catalog");
        foreach (object fallback in new[] { null, Bundle("{'prompts':[],'tools':[]}") })
        {
            Check(((List<PromptItem>)Call("CreatePrompts", fallback)).Single().Title == "local prompt", "empty or missing prompt catalog falls back to local");
            Check(((List<ToolItem>)Call("CreateTools", fallback)).Single().Name == "local_tool", "empty or missing tool catalog falls back to local");
        }
    }

    private static void FailureAndRecovery()
    {
        foreach (object invalid in new[] { null, Bundle("{}") })
        {
            try { Call("CreateServerSettings", invalid, null, null); throw new Exception("Missing server defaults accepted"); }
            catch (InvalidOperationException ex) { Check(ex.Message == "Default settings bundle must include server_settings.", "missing server defaults retain explicit failure"); }
        }
        File.WriteAllText(LocalPath, "{ malformed JSON");
        Check(((List<PromptItem>)Call("CreatePrompts", (object)null)).Count == 0, "unavailable optional prompt catalog retains current empty result");
        Check(((List<ToolItem>)Call("CreateTools", (object)null)).Count == 0, "unavailable optional tool catalog retains current empty result");
        WriteLocal();
        Check(((List<PromptItem>)Call("CreatePrompts", (object)null)).Single().Title == "local prompt", "construction recovers after local bundle repair");
    }
}
