using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace LMReplacer
{
    internal static class ApplicationDefaultSettings
    {
        public static ServerSettings CreateServerSettings()
        {
            var settings = new ServerSettings(initializeDefaults: false);
            ApplyServerSettings(settings);
            return settings;
        }

        public static void ApplyServerSettings(ServerSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));

            settings.BaseUrl = "http://127.0.0.1:5000/v1/chat/completions";
            settings.ModelName = "google/gemma-4-26b";
            settings.ServiceProvider = ServerSettings.ProviderVllm;
            settings.ApiKey = "";
            settings.BaseSystemPrompt = "";
            settings.ExtractionRegex = @"<\|FINAL\|>\s*([\s\S]*?)\s*<\|/FINAL\|>";
            settings.RemovalRegex = "";
            settings.OcrApiUrl = "http://127.0.0.1:5000/v1/chat/completions";
            settings.OcrModelName = "google/gemma-4-26b";
            settings.OcrApiKey = "";
            settings.OcrSystemPrompt = "Read all the text in this image.";
            settings.LogPayloads = true;
            settings.OcrActionType = PromptActionType.AppendNewline;
            settings.SttHotkey = Keys.None;
            settings.SttModifiers = 0;
            settings.AutoRunHotkey = Keys.Q;
            settings.AutoRunModifiers = GlobalHotkey.MOD_CONTROL | GlobalHotkey.MOD_SHIFT;
            settings.OcrRedHotkey = Keys.W;
            settings.OcrRedModifiers = GlobalHotkey.MOD_CONTROL | GlobalHotkey.MOD_SHIFT;
            settings.OcrGreenHotkey = Keys.None;
            settings.OcrGreenModifiers = 0;
            settings.OcrBlueHotkey = Keys.None;
            settings.OcrBlueModifiers = 0;
            settings.OcrRoiHotkey = Keys.None;
            settings.OcrRoiModifiers = 0;
            settings.UserId = Program.GuestUserId;
            settings.PromptHubUrl = "http://127.0.0.1:5000";
            settings.UseSystemTools = true;
            settings.Temperature = 0.7;
            settings.UseModelDefaultTemperature = true;
        }

        public static SttSettings CreateSttSettings()
        {
            var settings = new SttSettings(initializeDefaults: false);
            ApplySttSettings(settings);
            return settings;
        }

        public static void ApplySttSettings(SttSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));

            settings.WebSocketUrl = "";
            settings.TranscriptionOptionsText = SttTranscriptionOptions.DefaultText;
            settings.AutorunPrompt = false;
            settings.AutorunPromptId = MainPanelCoordinator.PromptNoneId;
            settings.Mode = SttInteractionMode.Assist;
            settings.ChunkMilliseconds = 100;
            settings.WindowWidth = 520;
            settings.WindowHeight = 497;
            settings.WindowX = -925;
            settings.WindowY = 593;
            settings.AlwaysOnTop = true;
        }

        public static MainPanelSettings CreateMainPanelSettings()
        {
            var settings = new MainPanelSettings(initializeDefaults: false);
            ApplyMainPanelSettings(settings);
            return settings;
        }

        public static void ApplyMainPanelSettings(MainPanelSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));

            settings.LastPromptId = "d3621d96-4694-464e-9401-ff87619a4874";
            settings.ManualPromptId = "d3621d96-4694-464e-9401-ff87619a4874";
            settings.ManualPromptIds = new System.Collections.Generic.List<string> { settings.ManualPromptId };
            settings.ShowAutoSelect = true;
            settings.ManualPromptCount = MainPanelSettings.DefaultManualPromptCount;
            settings.ShowRgb = true;
            settings.ShowOcr = true;
            settings.ShowStt = true;
            settings.CapturePanelPinned = false;
            settings.CaptureOverlayRedWidth = 668;
            settings.CaptureOverlayRedHeight = 536;
            settings.CaptureOverlayRedX = 946;
            settings.CaptureOverlayRedY = 428;
            settings.CaptureOverlayGreenWidth = 668;
            settings.CaptureOverlayGreenHeight = 536;
            settings.CaptureOverlayGreenX = 982;
            settings.CaptureOverlayGreenY = 464;
            settings.CaptureOverlayBlueWidth = 668;
            settings.CaptureOverlayBlueHeight = 536;
            settings.CaptureOverlayBlueX = 1018;
            settings.CaptureOverlayBlueY = 500;
            settings.CaptureOverlayOpacityPercent = 100;
            settings.CaptureOverlayThickness = MainPanelSettings.DefaultCaptureOverlayThickness;
            settings.CaptureControlsWidth = 109;
            settings.CaptureControlsHeight = 220;
            settings.CaptureControlsX = 1626;
            settings.CaptureControlsY = 428;
            settings.PinnedTargetProcessName = "ZeTTA";
            settings.PinnedTargetWindowTitle = "ZeTTA";
        }

        public static List<ToolItem> CreateTools()
        {
            var tools = new List<ToolItem>
            {
                CreateCalculateExpressionTool(),
                CreateWorkspaceFileTool()
            };
            ToolDefinitionValidator.ApplyValidation(tools);
            return tools;
        }

        public static ToolItem CreateCalculateExpressionTool()
        {
            return new ToolItem
            {
                Name = ToolScriptExecutor.CalculatorToolName,
                Description = "Evaluates a numeric arithmetic expression using a strict parser. Only numbers, parentheses, and +, -, *, /, %, ^, or ** operators are allowed.",
                ParametersJson =
@"{
  ""type"": ""object"",
  ""properties"": {
    ""expression"": {
      ""type"": ""string"",
      ""description"": ""A valid arithmetic expression to evaluate (e.g., '10 * 20 * 0.523'). The expression must contain only numeric values and arithmetic operators.""
    }
  },
  ""required"": [""expression""]
}",
                ScriptBody =
@"// Built-in tool: LMReplacer evaluates the expression with its strict arithmetic parser.
// This script body is retained only for tool-definition compatibility.",
                IsActive = true
            };
        }

        public static ToolItem CreateWorkspaceFileTool()
        {
            return new ToolItem
            {
                Name = ToolScriptExecutor.WorkspaceFileToolName,
                Description = "Read, create, overwrite, append, delete, or list .txt and .csv files inside the local ai_workspace folder only. Delete moves files into ai_workspace/휴지통.",
                ParametersJson =
@"{
  ""type"": ""object"",
  ""properties"": {
    ""operation"": {
      ""type"": ""string"",
      ""enum"": [""read"", ""create"", ""write"", ""append"", ""delete"", ""list""],
      ""description"": ""The file operation to perform. write overwrites or creates a file. delete moves the file to the trash folder.""
    },
    ""path"": {
      ""type"": ""string"",
      ""description"": ""Relative path inside ai_workspace, including a .txt or .csv extension for file operations. Example: notes/today.txt""
    },
    ""folder"": {
      ""type"": ""string"",
      ""description"": ""Optional relative folder inside ai_workspace. Used with filename, or alone for list.""
    },
    ""filename"": {
      ""type"": ""string"",
      ""description"": ""Optional file name including .txt or .csv. Used when path is not supplied.""
    },
    ""content"": {
      ""type"": ""string"",
      ""description"": ""Text content for create, write, or append. For CSV, provide valid CSV text.""
    },
    ""prepend_newline"": {
      ""type"": ""boolean"",
      ""description"": ""For append only, add a newline before the appended content when the file already has content.""
    }
  },
  ""required"": [""operation""]
}",
                ScriptBody =
@"// Built-in tool: LMReplacer routes arguments directly to the constrained workspace service.
// This script body is retained only for tool-definition compatibility.",
                IsActive = true
            };
        }
    }
}
