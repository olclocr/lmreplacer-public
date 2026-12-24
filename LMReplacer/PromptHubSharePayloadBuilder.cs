using System.Collections.Generic;
using System.Linq;

namespace LMReplacer
{
    internal static class PromptHubSharePayloadBuilder
    {
        public static object Build(PromptItem prompt, ServerSettings currentSettings, List<object> resolvedTools)
        {
            return new
            {
                prompt_id = prompt.Id.ToString(),
                creator_id = prompt.CreatorId,
                parent_prompt_id = prompt.ParentPromptId,
                title = prompt.Title,
                description = prompt.Description ?? string.Empty,
                prompt_content = prompt.Prompt,
                system_prompt = prompt.SystemPromptId.HasValue
                    ? SystemPromptCatalog.Resolve(prompt, currentSettings) : prompt.SystemPrompt,
                arguments = prompt.Arguments,
                keywords = prompt.Keywords,
                rag_content = prompt.RagContent ?? "",
                department = prompt.Department,
                is_public = true,
                example_input = prompt.ExampleInput,
                enable_thinking = prompt.EnableThinking,
                operation_method = PromptActionTypeBehavior.ToCompatibleString(prompt.ActionType),
                post_action_delay_seconds = prompt.PostActionDelaySeconds,
                post_action_hotkey = (int)prompt.PostActionHotkey,
                post_action_hotkey_modifiers = prompt.PostActionHotkeyModifiers,
                following_action_presets = BuildFollowingActionPresetsPayload(prompt),
                use_ai_following_action = prompt.UseAiFollowingAction,
                tool_none = prompt.ToolNone,
                selected_following_action_preset_id = prompt.SelectedFollowingActionPresetId?.ToString(),
                tools = resolvedTools != null && resolvedTools.Count > 0 ? resolvedTools : null,
                shared_model_name = currentSettings.ModelName,
                shared_use_model_default_temperature = currentSettings.UseModelDefaultTemperature,
                shared_temperature = currentSettings.UseModelDefaultTemperature ? (double?)null : currentSettings.Temperature
            };
        }

        private static List<object> BuildFollowingActionPresetsPayload(PromptItem prompt)
        {
            return prompt?.FollowingActionPresets?
                .Where(preset => preset != null)
                .Select(preset => (object)new
                {
                    following_action_preset_id = preset.Id.ToString(),
                    name = preset.Name ?? string.Empty,
                    description = preset.Description ?? string.Empty,
                    popup_skip = preset.PopupSkip,
                    operation_method = PromptActionTypeBehavior.ToCompatibleString(preset.ActionType),
                    post_action_delay_seconds = preset.PostActionDelaySeconds,
                    post_action_hotkey = (int)preset.PostActionHotkey,
                    post_action_hotkey_modifiers = preset.PostActionHotkeyModifiers
                })
                .ToList() ?? new List<object>();
        }
    }
}
