using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using LMReplacer;
using Newtonsoft.Json;

internal static class PromptHistoryDisplayHarness
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private static int checks;
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
        checks++;
    }
    private static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, Hidden).GetValue(target);
    private static void Set(object target, string name, object value) => target.GetType().GetField(name, Hidden).SetValue(target, value);
    private static void Refresh(PopupForm popup, HistoryItem item)
    {
        popup.ExecutedPrompt = item;
        try { typeof(PopupForm).GetMethod("DisplayExecutionMetrics", Hidden).Invoke(popup, null); }
        catch (TargetInvocationException ex) { throw ex.InnerException; }
    }
    private static string Lines(params string[] lines) => string.Join("\n", lines) + "\n";
    private static string Text(Control control) => control.Text.Replace("\r\n", "\n");
    private static string Details(string system, string reasoning, string tools) =>
        Lines("=== System Prompt ===", system, "", "=== Thinking Content ===", reasoning, "", "", "=== Tool Execution History ===") + tools;
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify();
            string root = Path.GetFullPath(args[0]).TrimEnd('\\') + "\\";
            string sandbox = Path.GetFullPath(args[1]).TrimEnd('\\') + "\\";
            Check(root.StartsWith(sandbox, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("history-display-"), "test-owned directory");
            Check(string.Equals(root, AppDomain.CurrentDomain.BaseDirectory, StringComparison.OrdinalIgnoreCase), "isolated process base");
            Check(Path.GetFullPath(SettingsService.AppFolderPath).StartsWith(root, StringComparison.OrdinalIgnoreCase), "isolated settings/history/logs");
            SettingsService.Instance.SaveServerSettings(new ServerSettings { PromptHubUrl = "" });
            CultureInfo originalCulture = Thread.CurrentThread.CurrentCulture;
            try
            {
                foreach (string culture in new[] { "en-US", "ko-KR", "fr-FR", "th-TH" })
                {
                    Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                    Projection(culture);
                }
                SelectionAndGuards();
            }
            finally { Thread.CurrentThread.CurrentCulture = originalCulture; }
            Console.WriteLine("Prompt history display passed: " + checks + " production-control checks; no window shown or clipboard/focus changed.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    private static void Projection(string culture)
    {
        using (var popup = new PopupForm())
        using (var visibilityHost = new Panel())
        {
            var config = Field<Label>(popup, "_lblConfigDisp");
            var metrics = Field<Label>(popup, "_lblMetricsDisp");
            var following = Field<Label>(popup, "_lblFollowingActionDisp");
            var logs = Field<RichTextBox>(popup, "_rtbReasoningLogs");
            // Inspect these real controls' Visible values without displaying the form.
            visibilityHost.Controls.Add(following); visibilityHost.Controls.Add(logs);
            string decimalPoint = culture == "fr-FR" ? "," : ".";
            var empty = new HistoryItem();
            Refresh(popup, empty);
            Check(config.Text == "enable_thinking = (default) | temperature: Default", "default configuration: " + culture);
            Check(metrics.Text == "N/A | 0" + decimalPoint + "00s | 0 tokens (P:0, C:0)", "default metrics: " + culture);
            Check(Text(logs) == Details("(blank)", "(none)", Lines("(none)")), "empty detail sections: " + culture);
            Check(following.Text == "" && !following.Visible && logs.Visible && logs.ReadOnly, "empty following action hidden, details visible/read-only");
            var item = new HistoryItem {
                EnableThinking = false, Temperature = 12.34, UsedModel = "model 한글", TotalExecutionTimeMs = 1234,
                PromptTokens = 3, CompletionTokens = 5, TotalTokens = 8,
                SystemPrompt = "SYSTEM", ExecutedPrompt_ReasoningContent = "THINK\nMORE",
                ToolExecutionHistory = new List<ToolExecutionRecord> {
                    new ToolExecutionRecord { ToolName = " math ", Timestamp = new DateTime(2026, 10, 31, 17, 6, 9), Arguments = " {\"a\":1} ", Result = " plain\nline \r\n" },
                    null,
                    new ToolExecutionRecord { ToolName = " ", Arguments = " [1,true] ", Result = "\t" }
                },
                FollowingActionSelectionMode = "AI 선택", FollowingActionPresetName = "preset `name`", FollowingActionActionType = "None",
                FollowingActionDelaySeconds = 0.5m, FollowingActionPostActionExecuted = true, FollowingActionShortcut = "Ctrl + K"
            };
            string original = JsonConvert.SerializeObject(item);
            string year = culture == "th-TH" ? "2569" : "2026";
            string tools = Lines("[1] Tool: math", "Time: " + year + "-10-31 17:06:09", "Arguments:", "{", "  \"a\": 1", "}", "Result:", "plain", "line", "", "[2] Tool: (unknown)", "Arguments:", "(blank)", "Result:", "(blank)", "", "[3] Tool: (unknown)", "Arguments:", "[", "  1,", "  true", "]", "Result:", "(blank)");
            string expectedFollowing = Lines("후속 액션 실행됨: `preset `name`` (자동)", "{text}처리: clipboard", "후속 단축키 실행됨 | 단축키: Ctrl + K | 지연시간: 0" + decimalPoint + "5s").TrimEnd('\n');
            for (int round = 0; round < 3; round++)
            {
                Refresh(popup, item);
                Check(config.Text == "enable_thinking = False | temperature: 12" + decimalPoint + "3", "explicit configuration: " + culture);
                Check(metrics.Text == "model 한글 | 1" + decimalPoint + "23s | 8 tokens (P:3, C:5)", "explicit usage metrics: " + culture);
                Check(Text(logs) == Details("SYSTEM", "THINK\nMORE", tools), "tool JSON/plain/null ordering and timestamp: " + culture);
                Check(Text(following) == expectedFollowing && following.Visible, "legacy None is clipboard and following status: " + culture);
                Check(JsonConvert.SerializeObject(item) == original, "display does not mutate history");
            }
            string[][] actions = { new[] { "NoAction", "none" }, new[] { "Replace", "기존 {text} 교체" }, new[] { "AppendSpace", "칸 띄우고 추가" }, new[] { "AppendNewline", "줄 바꾸고 추가" }, new[] { "Clipboard", "clipboard" }, new[] { "Future Action", "Future Action" }, new[] { " ", "none" } };
            item.FollowingActionSelectionMode = " AI 선택"; item.FollowingActionShortcut = " "; item.FollowingActionPostActionExecuted = false;
            foreach (var action in actions)
            {
                item.FollowingActionActionType = action[0]; Refresh(popup, item);
                Check(Text(following) == Lines("후속 액션 실행됨: `preset `name`` (수동)", "{text}처리: " + action[1], "후속 단축키 실행 안 됨 | 단축키: 단축키 없음 | 지연시간: 0" + decimalPoint + "5s").TrimEnd('\n'), "action aliases/unknown/default display: " + action[0]);
            }
            item.EnableThinking = true; item.UsedModel = ""; item.SystemPrompt = " \t"; item.ExecutedPrompt_ReasoningContent = "\r\n"; item.ToolExecutionHistory = null;
            item.FollowingActionPresetName = " "; Refresh(popup, item);
            Check(config.Text.StartsWith("enable_thinking = True") && metrics.Text.StartsWith(" | "), "explicit thinking true and empty model retained");
            Check(Text(logs) == Details("(blank)", "(none)", Lines("(none)")), "blank strings and null tool list");
            Check(!following.Visible && following.Text == "", "blank preset clears and hides previous action");
            item.FollowingActionPresetName = "named"; item.FollowingActionSelectionMode = null; Refresh(popup, item);
            Check(!following.Visible && following.Text == "", "missing selection mode hides following action");
        }
    }
    private static void SelectionAndGuards()
    {
        using (var popup = new PopupForm())
        {
            var selected = new HistoryItem { UsedModel = "selected", TotalTokens = 19 };
            HistoryService.Instance.AddToHistory(selected);
            Set(popup, "_currentHistoryItemId", selected.Id);
            Refresh(popup, new HistoryItem { UsedModel = "fallback" });
            var metrics = Field<Label>(popup, "_lblMetricsDisp");
            Check(metrics.Text.StartsWith("selected | ") && metrics.Text.Contains("19 tokens"), "current history identity wins over execution fallback");
            Set(popup, "_currentHistoryItemId", "missing"); Set(popup, "_historyIndex", HistoryService.Instance.GetHistoryIndex(selected.Id));
            Refresh(popup, null); Check(metrics.Text.StartsWith("selected | "), "index fallback preserved");
            Set(popup, "_historyIndex", -1); Refresh(popup, new HistoryItem { UsedModel = "fallback" });
            Check(metrics.Text.StartsWith("fallback | "), "execution fallback preserved");
            string previous = metrics.Text; Refresh(popup, null);
            Check(metrics.Text == previous, "no current item retains existing display");
            var config = Field<Label>(popup, "_lblConfigDisp");
            Set(popup, "_lblConfigDisp", null);
            try { Refresh(popup, new HistoryItem { UsedModel = "ignored" }); Check(metrics.Text == previous, "missing required control preserves early-return guard"); }
            finally { Set(popup, "_lblConfigDisp", config); }
            var following = Field<Label>(popup, "_lblFollowingActionDisp"); Set(popup, "_lblFollowingActionDisp", null);
            try { Refresh(popup, new HistoryItem { UsedModel = "optional" }); Check(metrics.Text.StartsWith("optional | "), "following label remains optional"); }
            finally { Set(popup, "_lblFollowingActionDisp", following); }
        }
    }
}
