using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace LMReplacer
{
    internal sealed class PromptRefinementPromptRequest
    {
        public string Title { get; set; }
        public string Description { get; set; }
        public string CurrentPrompt { get; set; }
        public string Arguments { get; set; }
        public string AllowedTools { get; set; }
        public string ExtractionRegex { get; set; }

        internal static string BuildArgumentsText(HistoryItem item, PromptItem promptItem)
        {
            var arguments = new List<string>();
            foreach (string argument in PromptItem.GetEffectiveArguments(promptItem))
            {
                AddUniqueTrimmed(arguments, argument);
            }

            if (arguments.Count == 0 && item?.ArgumentValues != null)
            {
                foreach (string argument in item.ArgumentValues.Keys)
                {
                    if (!PromptItem.IsReservedParameterName(argument))
                    {
                        AddUniqueTrimmed(arguments, argument);
                    }
                }
            }

            return string.Join(", ", arguments);
        }

        internal static string BuildAllowedToolsText(HistoryItem item, PromptItem promptItem)
        {
            var tools = new List<string>();
            if (item?.ExecutedPrompt_AllowedTools != null)
            {
                foreach (string tool in item.ExecutedPrompt_AllowedTools)
                {
                    AddUniqueTrimmed(tools, tool);
                }
            }


            if (item?.ExecutedPrompt_ToolPolicyCaptured == true)
            {
                return tools.Count == 0 ? "None" : string.Join(", ", tools);
            }

            if (PromptItem.IsToolUseDisabled(promptItem))
            {
                return "None";
            }

            if (tools.Count == 0 && promptItem?.Tools != null)
            {
                foreach (string tool in promptItem.Tools)
                {
                    AddUniqueTrimmed(tools, tool);
                }
            }

            return tools.Count == 0 ? "None" : string.Join(", ", tools);
        }

        private static void AddUniqueTrimmed(List<string> values, string value)
        {
            string trimmed = (value ?? string.Empty).Trim();
            if (trimmed.Length == 0 || values.Any(existing => string.Equals(existing, trimmed, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            values.Add(trimmed);
        }
    }

    internal static class PromptRefinementPromptBuilder
    {
        private const string RefinementPromptTemplate = @"# [지시] LMReplacer 전용 프롬프트 엔지니어로서 아래의 가이드와 지침 참조하여 `현재 프롬프트 설정 정보`의 'Current Prompt'를 최적화해 주세요.

## [프로그램 사용법 및 프롬프트 가이드]

{prompt_guide}

## [도구(Tool) 가이드]

{tool_guide}

## 1. 현재 프롬프트 설정 정보
- Title: {title}
- Input Text Description: {description}
- Current Prompt:
{prompt}
- Available Arguments: {argument}
- Allowed Tools: {tools}
## 2. 작성 시 지침 (Strict Rules)
1. **변수 유지**: 기존 프롬프트의 기본 매개변수 {text} 및 부가 매개변수({argument})를 반드시 포함하여 작성하세요.
2. **변수 추가**: 기존 프롬프트에 기본 매개변수 {text}가 없다면 추가해도 좋습니다. 부가 매개변수{argument}는 추가하지 않습니다. 필요시 사용자가 직접 추가합니다.
3. **중괄호 사용 금지**: 기본 매개변수 {text}와 기존의 부가 매개변수 ({argument}) 외에는 중괄호를 사용하지 마세요. 중괄호로 표시된 변수들은 lmreplacer가 매개변수로 인식, 다른 text로 변환되어 사용됩니다.
4. **Parameter Isolation**: 치환되는 매개변수는 개행·특수문자를 포함할 수 있으므로 반드시 [Input], [Source], [Data] 등 독립된 섹션에만 배치하고, 지시문이나 출력 규칙 내부에 직접 포함하지 마세요.
5. **토큰 효율화**: 불필요한 서술어는 줄이세요.
6. **출력 태그 준수**: 결과물은 반드시 {tag} 태그 내에 출력되도록 설계하세요. (예: {tag}결과{closing_tag})
7. **구조화**: 'structured report' 작성이 목표라면 가이드의 '구조화된 보고서 만들기' 설명을 참고하세요.
8. **프롬프트는 영문으로 작성**
9. **도구 제안**: 현재 허용된 도구만으로 한계가 있다면, 시스템 내의 다른 도구를 활용하거나 성능 향상을 위한 새로운 JavaScript 도구 구성을 적극적으로 제안해 주세요.
## 3. 시스템 전체 활성 도구 목록
{all_tools}

## 4. 허브 프롬프트 데이터베이스 참고 자료
{hub_data}
";

        public static async Task<string> BuildAsync(
            PromptRefinementPromptRequest request,
            SettingsService settingsService,
            ServerSettings serverSettings)
        {
            request = request ?? new PromptRefinementPromptRequest();
            settingsService = settingsService ?? SettingsService.Instance;

            string tag = ExtractTagFromRegex(request.ExtractionRegex);
            string closingTag = tag.Replace("<", "</");
            string toolsStr = string.IsNullOrWhiteSpace(request.AllowedTools) ? "None" : request.AllowedTools.Trim();
            string allActiveToolsStr = BuildAllActiveToolsText(settingsService);
            string hubDataBlock = BuildMarkdownCodeBlock(await LoadHubDataAsync(serverSettings));

            return RefinementPromptTemplate
                .Replace("{prompt_guide}", GetGuideMarkdownCodeBlock("PromptGuide.md"))
                .Replace("{tool_guide}", GetGuideMarkdownCodeBlock("ToolGuide.md"))
                .Replace("{tag}", tag)
                .Replace("{closing_tag}", closingTag)
                .Replace("{title}", request.Title ?? string.Empty)
                .Replace("{description}", request.Description ?? string.Empty)
                .Replace("{prompt}", request.CurrentPrompt ?? string.Empty)
                .Replace("{argument}", request.Arguments ?? string.Empty)
                .Replace("{tools}", toolsStr)
                .Replace("{all_tools}", allActiveToolsStr)
                .Replace("{hub_data}", hubDataBlock);
        }

        internal static string BuildOptimizationGuideContent()
        {
            try
            {
                StringBuilder sb = new StringBuilder();
                string promptPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "PromptGuide.md");
                if (File.Exists(promptPath))
                {
                    string content = File.ReadAllText(promptPath, Encoding.UTF8);
                    string shifted = Regex.Replace(content, @"^#", "###", RegexOptions.Multiline);
                    sb.AppendLine("### [프롬프트 가이드] ###");
                    sb.AppendLine(shifted);
                }

                string toolPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ToolGuide.md");
                if (File.Exists(toolPath))
                {
                    sb.AppendLine("\n### [도구(Tool) 가이드] ###");
                    sb.AppendLine(File.ReadAllText(toolPath, Encoding.UTF8));
                }
                return sb.ToString();
            }
            catch (Exception ex) { LoggingService.AppendToLog("Guide Read Error", ex.Message); return "Guide content not available."; }
        }

        private static string BuildAllActiveToolsText(SettingsService settingsService)
        {
            try
            {
                var allTools = settingsService.LoadTools();
                var activeTools = allTools.Where(t => t.IsActive).ToList();
                if (activeTools.Any())
                {
                    return string.Join("\n", activeTools.Select(t => $"- 도구: {t.Name}\n  설명: {t.Description}"));
                }
            }
            catch (Exception ex) { LoggingService.AppendToLog("Enhance Tools Parse Error", ex.Message); }
            return "None";
        }

        private static async Task<string> LoadHubDataAsync(ServerSettings serverSettings)
        {
            try
            {
                if (serverSettings?.PromptHubUrl != null)
                {
                    var hub = new ManagementHubClient(serverSettings.PromptHubUrl);
                    PromptHubResult<string> hubResult = await hub.FetchPromptDataForImprovementAsync();
                    if (hubResult.Success)
                    {
                        return hubResult.Value;
                    }

                    LoggingService.AppendToLog("Prompt Hub Export Failed", hubResult.ToDiagnosticString());
                    return "(허브 데이터 로드 실패: " + hubResult.Message + ")";
                }
            }
            catch (Exception ex) { LoggingService.AppendToLog("Enhance Arguments Parse Error", ex.Message); }
            return "(허브 데이터를 가져올 수 없습니다.)";
        }

        internal static string ExtractTagFromRegex(string regex)
        {
            if (string.IsNullOrWhiteSpace(regex)) return "<|FINAL|>";
            try
            {
                string clean = regex.Replace("(?s)", "").Replace("(.*?)", "").Replace(".*", "");
                clean = clean.Replace("\\|", "|").Replace("\\/", "/").Replace("\\<", "<").Replace("\\>", ">");
                var match = Regex.Match(clean, @"<\|?([^|()<>]+)\|?>");
                if (match.Success)
                {
                    string tagName = match.Groups[1].Value.Trim();
                    if (clean.Contains("<|")) return $"<|{tagName}|>";
                    return $"<{tagName}>";
                }
                int parenIdx = regex.IndexOf('(');
                if (parenIdx > 0) return regex.Substring(0, parenIdx).Replace("\\", "").Trim();
            }
            catch (Exception ex) { LoggingService.AppendToLog("Regex Tag Extract Error", ex.Message); }
            return "<|FINAL|>";
        }

        private static string GetGuideMarkdownCodeBlock(string fileName)
        {
            try
            {
                string path = Path.Combine(SettingsService.AppFolderPath, fileName);
                string content = File.Exists(path)
                    ? File.ReadAllText(path, Encoding.UTF8)
                    : $"({fileName} 파일을 찾을 수 없습니다.)";
                return BuildMarkdownCodeBlock(content);
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Guide Read Error", $"{fileName}: {ex.Message}");
                return BuildMarkdownCodeBlock($"{fileName} content not available.");
            }
        }

        private static string BuildMarkdownCodeBlock(string content)
        {
            string safeContent = (content ?? string.Empty).TrimEnd('\r', '\n');
            string fence = GetMarkdownFenceForContent(safeContent);
            return fence + "markdown" + Environment.NewLine +
                   safeContent + Environment.NewLine +
                   fence;
        }

        private static string GetMarkdownFenceForContent(string content)
        {
            int maxRun = 0;
            int currentRun = 0;
            foreach (char c in content ?? string.Empty)
            {
                if (c == '`')
                {
                    currentRun++;
                    if (currentRun > maxRun)
                    {
                        maxRun = currentRun;
                    }
                }
                else
                {
                    currentRun = 0;
                }
            }

            return new string('`', Math.Max(3, maxRun + 1));
        }
    }
}
