using System;

namespace LMReplacer
{
    /// <summary>
    
    /// </summary>
    public class HistoryItem
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string SelectedText { get; set; }
        public string FullText { get; set; }
        public string ReplacementText { get; set; }
        public string ExecutedPrompt_Id { get; set; }
        public string ExecutedPrompt_CreatorId { get; set; }
        public string ExecutedPrompt_Title { get; set; }
        public string ExecutedPrompt_Template { get; set; }
        public string ExecutedPrompt_Content { get; set; }
        public string ExecutedPrompt_ReasoningContent { get; set; }
        public System.Collections.Generic.Dictionary<string, string> ArgumentValues { get; set; } = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public bool IsAutoMode { get; set; }

        public string RawJsonResponse { get; set; }
        public string RawJsonResponse1 { get; set; }
        public string FullTranscript { get; set; }
        public string FullTranscript1 { get; set; }

        public long TotalExecutionTimeMs { get; set; }
        public int PromptTokens { get; set; }
        public int CompletionTokens { get; set; }
        public int TotalTokens { get; set; }
        public string UsedModel { get; set; }
        public string SystemPrompt { get; set; }
        public string ReasoningEffort { get; set; }
        public bool? EnableThinking { get; set; }
        public double? Temperature { get; set; }
        public bool ExecutedPrompt_ToolPolicyCaptured { get; set; }
        public System.Collections.Generic.List<string> ExecutedPrompt_AllowedTools { get; set; } = new System.Collections.Generic.List<string>();
        public System.Collections.Generic.List<ToolExecutionRecord> ToolExecutionHistory { get; set; } = new System.Collections.Generic.List<ToolExecutionRecord>();
        public string FollowingActionSelectionMode { get; set; }
        public bool FollowingActionPopupSkip { get; set; }
        public string FollowingActionPresetName { get; set; }
        public string FollowingActionDescription { get; set; }
        public string FollowingActionActionType { get; set; }
        public string FollowingActionShortcut { get; set; }
        public decimal FollowingActionDelaySeconds { get; set; }
        public bool FollowingActionPostActionExecuted { get; set; }
        public string FollowingActionSelectionError { get; set; }

        public DateTime Timestamp { get; set; } = DateTime.Now;
    }
}
