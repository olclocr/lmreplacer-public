using System;
using System.Collections.Generic;

namespace LMReplacer
{
    internal sealed class PromptHistoryEntryFactory
    {
        private readonly ServerSettings _settings;
        private readonly SettingsService _settingsService;

        public PromptHistoryEntryFactory(ServerSettings settings, SettingsService settingsService)
        {
            _settings = settings;
            _settingsService = settingsService;
        }

        public HistoryItem CreateInitial(PromptItem prompt, string finalPrompt, string resolvedSystemPrompt, Dictionary<string, string> argumentValues, bool isAutoMode, string selectedText, string fullText)
        {
            return new HistoryItem
            {
                ExecutedPrompt_Id = prompt.Id.ToString(),
                ExecutedPrompt_CreatorId = prompt.CreatorId,
                ExecutedPrompt_Title = prompt.Title,
                ExecutedPrompt_Template = prompt.Prompt,
                ExecutedPrompt_Content = finalPrompt,
                ArgumentValues = argumentValues,
                IsAutoMode = isAutoMode,
                SelectedText = selectedText,
                FullText = fullText,
                Timestamp = DateTime.Now,
                SystemPrompt = resolvedSystemPrompt,
                ReasoningEffort = prompt.ReasoningEffort,
                EnableThinking = prompt.EnableThinking,
                Temperature = _settings.UseModelDefaultTemperature ? (double?)null : _settings.Temperature,
                ExecutedPrompt_ToolPolicyCaptured = true,
                ExecutedPrompt_AllowedTools = ToolAccessPolicy.CaptureAllowedToolNames(
                    _settings.UseSystemTools,
                    prompt,
                    _settingsService.LoadTools())
            };
        }

        public HistoryItem CreateRetry(HistoryItem sourceItem, PromptItem prompt, string finalPrompt, string originalText, string originalFullText)
        {
            string promptId = sourceItem.ExecutedPrompt_Id;
            if (string.IsNullOrEmpty(promptId) && prompt != null)
            {
                promptId = prompt.Id.ToString();
            }

            string creatorId = sourceItem.ExecutedPrompt_CreatorId;
            if (string.IsNullOrEmpty(creatorId) && prompt != null)
            {
                creatorId = prompt.CreatorId;
            }

            string promptTitle = sourceItem.ExecutedPrompt_Title;
            if (string.IsNullOrEmpty(promptTitle) && prompt != null)
            {
                promptTitle = prompt.Title;
            }

            string template = sourceItem.ExecutedPrompt_Template;
            if (string.IsNullOrEmpty(template) && prompt != null)
            {
                template = prompt.Prompt;
            }

            string systemPrompt = null;
            if (prompt != null && (prompt.SystemPromptId.HasValue || !string.IsNullOrWhiteSpace(prompt.SystemPrompt)))
            {
                systemPrompt = SystemPromptCatalog.Resolve(prompt, _settings);
            }
            else if (!string.IsNullOrWhiteSpace(sourceItem.SystemPrompt))
            {
                systemPrompt = sourceItem.SystemPrompt;
            }
            else
            {
                systemPrompt = _settings?.BaseSystemPrompt;
            }

            return new HistoryItem
            {
                ExecutedPrompt_Id = promptId,
                ExecutedPrompt_CreatorId = creatorId,
                ExecutedPrompt_Title = promptTitle,
                ExecutedPrompt_Template = template,
                ExecutedPrompt_Content = finalPrompt,
                ArgumentValues = PromptArgumentValues.Copy(sourceItem.ArgumentValues),
                IsAutoMode = sourceItem.IsAutoMode,
                SelectedText = sourceItem.SelectedText ?? originalText,
                FullText = sourceItem.FullText ?? originalFullText,
                Timestamp = DateTime.Now,
                SystemPrompt = systemPrompt,
                ReasoningEffort = prompt?.ReasoningEffort ?? sourceItem.ReasoningEffort,
                EnableThinking = prompt?.EnableThinking ?? sourceItem.EnableThinking,
                Temperature = _settings?.UseModelDefaultTemperature == true
                    ? (double?)null
                    : (_settings?.Temperature ?? sourceItem.Temperature),
                ExecutedPrompt_ToolPolicyCaptured = true,
                ExecutedPrompt_AllowedTools = ToolAccessPolicy.CaptureAllowedToolNames(
                    _settings?.UseSystemTools == true,
                    prompt,
                    _settingsService?.LoadTools())
            };
        }

        public static HistoryItem CreateSupplemental(HistoryItem sourceEntry)
        {
            return new HistoryItem
            {
                ExecutedPrompt_Id = sourceEntry?.ExecutedPrompt_Id,
                ExecutedPrompt_CreatorId = sourceEntry?.ExecutedPrompt_CreatorId,
                ExecutedPrompt_Title = sourceEntry?.ExecutedPrompt_Title,
                ExecutedPrompt_Content = sourceEntry?.ExecutedPrompt_Content,
                ArgumentValues = PromptArgumentValues.Copy(sourceEntry?.ArgumentValues),
                IsAutoMode = sourceEntry?.IsAutoMode ?? false,
                SelectedText = sourceEntry?.SelectedText,
                FullText = sourceEntry?.FullText,
                Timestamp = DateTime.Now,
                SystemPrompt = sourceEntry?.SystemPrompt,
                ReasoningEffort = sourceEntry?.ReasoningEffort,
                Temperature = sourceEntry?.Temperature,
                ExecutedPrompt_ToolPolicyCaptured = sourceEntry?.ExecutedPrompt_ToolPolicyCaptured ?? false,
                ExecutedPrompt_AllowedTools = sourceEntry?.ExecutedPrompt_AllowedTools == null
                    ? new List<string>()
                    : new List<string>(sourceEntry.ExecutedPrompt_AllowedTools),
                FollowingActionSelectionMode = sourceEntry?.FollowingActionSelectionMode,
                FollowingActionPresetName = sourceEntry?.FollowingActionPresetName,
                FollowingActionPopupSkip = sourceEntry?.FollowingActionPopupSkip ?? false,
                FollowingActionDescription = sourceEntry?.FollowingActionDescription,
                FollowingActionActionType = sourceEntry?.FollowingActionActionType,
                FollowingActionShortcut = sourceEntry?.FollowingActionShortcut,
                FollowingActionDelaySeconds = sourceEntry?.FollowingActionDelaySeconds ?? 0m,
                FollowingActionPostActionExecuted = sourceEntry?.FollowingActionPostActionExecuted ?? false,
                FollowingActionSelectionError = sourceEntry?.FollowingActionSelectionError
            };
        }
    }
}
