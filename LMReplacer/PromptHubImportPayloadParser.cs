using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using Newtonsoft.Json.Linq;

namespace LMReplacer
{
    internal static class PromptHubImportPayloadParser
    {
        public static PromptHubImportPreparation BuildPreparation(
            JObject hubItem,
            string hubUrl,
            string creatorId,
            string promptId,
            IEnumerable<PromptItem> allPrompts,
            IEnumerable<ToolItem> localTools)
        {
            if (hubItem == null)
            {
                return null;
            }

            Guid guid = Guid.Parse(promptId);
            var localToolList = (localTools ?? Enumerable.Empty<ToolItem>())
                .Where(tool => tool != null)
                .ToList();

            string description = ReadString(hubItem["description"]) ?? string.Empty;
            var importedPrompt = new PromptItem
            {
                Id = guid,
                CreatorId =
                    ReadString(hubItem["creator_id"]) ??
                    creatorId ??
                    string.Empty,
                Title = ReadString(hubItem["title"]) ?? string.Empty,
                Prompt = ReadString(hubItem["prompt_content"]) ?? string.Empty,
                Description = description,
                Department = ReadString(hubItem["department"]) ?? "일반",
                Arguments = ReadStringArray(hubItem["arguments"]),
                Keywords = ReadStringArray(hubItem["keywords"]),
                IsShared = true,
                CreatedDate = DateTime.Now,
                ExampleInput =
                    ReadString(hubItem["example_input"]) ??
                    string.Empty,
                EnableThinking = ReadNullableBool(hubItem["enable_thinking"]),
                ToolNone = ReadNullableBool(hubItem["tool_none"]) ?? true,
                ReasoningEffort = ReadString(hubItem["reasoning_effort"]),
                Tools = new List<string>(),
                RagContent =
                    ReadString(hubItem["rag_content"]) ??
                    string.Empty
            };

            JArray toolArray = hubItem["tools"] as JArray;
            var toolReviews = new List<PromptHubImportedToolReview>();
            var toolReviewByName =
                new Dictionary<string, PromptHubImportedToolReview>(
                    StringComparer.OrdinalIgnoreCase);
            if (toolArray != null)
            {
                foreach (JToken toolToken in toolArray)
                {
                    string toolName = null;
                    ToolItem remoteDefinition = null;
                    if (toolToken.Type == JTokenType.Object)
                    {
                        toolName = ReadString(toolToken["name"]);
                        remoteDefinition = CreateImportedTool(
                            toolToken,
                            hubUrl,
                            importedPrompt.CreatorId,
                            promptId);
                    }
                    else if (toolToken.Type == JTokenType.String)
                    {
                        toolName = ReadString(toolToken);
                    }

                    toolName = (toolName ?? string.Empty).Trim();
                    if (toolName.Length == 0)
                    {
                        continue;
                    }

                    PromptHubImportedToolReview review;
                    if (!toolReviewByName.TryGetValue(toolName, out review))
                    {
                        ToolItem existingLocalTool =
                            localToolList.FirstOrDefault(tool =>
                                string.Equals(
                                    tool.Name,
                                    toolName,
                                    StringComparison.OrdinalIgnoreCase));
                        review = new PromptHubImportedToolReview
                        {
                            Name = toolName,
                            ExistingLocalTool = existingLocalTool,
                            IsBuiltInCapability =
                                PromptHubImportPolicy.IsBuiltInCapability(
                                    toolName),
                            BuiltInCapabilityDescription =
                                PromptHubImportPolicy
                                    .GetBuiltInCapabilityDescription(toolName)
                        };
                        toolReviewByName.Add(toolName, review);
                        toolReviews.Add(review);
                        importedPrompt.Tools.Add(toolName);
                    }

                    if (remoteDefinition != null &&
                        review.RemoteDefinition == null)
                    {
                        review.RemoteDefinition = remoteDefinition;
                    }
                }
            }

            importedPrompt.ActionType = ReadActionType(
                hubItem["operation_method"],
                PromptActionType.Replace);

            importedPrompt.PostActionDelaySeconds = ReadDecimal(
                hubItem["post_action_delay_seconds"],
                0m);
            importedPrompt.PostActionHotkey = ReadKeys(
                hubItem["post_action_hotkey"]);
            importedPrompt.PostActionHotkeyModifiers = ReadUInt(
                hubItem["post_action_hotkey_modifiers"],
                0);
            importedPrompt.FollowingActionPresets =
                ReadFollowingActionPresets(
                    hubItem["following_action_presets"]);
            importedPrompt.UseAiFollowingAction = ReadBool(
                hubItem["use_ai_following_action"],
                false);
            importedPrompt.SelectedFollowingActionPresetId = ReadGuid(
                hubItem["selected_following_action_preset_id"]);
            if (importedPrompt.SelectedFollowingActionPresetId.HasValue &&
                !importedPrompt.FollowingActionPresets.Any(
                    preset =>
                        preset.Id ==
                        importedPrompt.SelectedFollowingActionPresetId.Value))
            {
                importedPrompt.SelectedFollowingActionPresetId = null;
            }

            return new PromptHubImportPreparation
            {
                ImportedPrompt = importedPrompt,
                ExistingPrompt =
                    (allPrompts ?? Enumerable.Empty<PromptItem>())
                    .FirstOrDefault(prompt =>
                        prompt != null &&
                        prompt.Id == guid),
                SourceHubUrl = hubUrl ?? string.Empty,
                SourceCreatorId = importedPrompt.CreatorId,
                SourcePromptId = promptId ?? string.Empty,
                ToolReviews = toolReviews
            };
        }

        private static string ReadString(JToken token)
        {
            return token == null || token.Type == JTokenType.Null
                ? null
                : token.ToString();
        }

        private static List<string> ReadStringArray(JToken token)
        {
            var array = token as JArray;
            return array == null
                ? new List<string>()
                : array
                    .Select(ReadString)
                    .Where(value => !string.IsNullOrWhiteSpace(value))
                    .ToList();
        }

        private static decimal ReadDecimal(
            JToken token,
            decimal fallback)
        {
            if (token == null || token.Type == JTokenType.Null)
            {
                return fallback;
            }

            try
            {
                if (token.Type == JTokenType.Float ||
                    token.Type == JTokenType.Integer)
                {
                    return token.Value<decimal>();
                }

                decimal parsed;
                if (decimal.TryParse(
                    token.ToString(),
                    NumberStyles.Number,
                    CultureInfo.InvariantCulture,
                    out parsed))
                {
                    return parsed;
                }
            }
            catch
            {
                // Keep backward-compatible defaults for malformed hub payloads.
            }

            return fallback;
        }

        private static uint ReadUInt(
            JToken token,
            uint fallback)
        {
            if (token == null || token.Type == JTokenType.Null)
            {
                return fallback;
            }

            try
            {
                if (token.Type == JTokenType.Integer)
                {
                    return token.Value<uint>();
                }

                uint parsed;
                if (uint.TryParse(
                    token.ToString(),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out parsed))
                {
                    return parsed;
                }
            }
            catch
            {
            }

            return fallback;
        }

        private static Guid? ReadGuid(JToken token)
        {
            string value = ReadString(token);
            Guid parsed;
            return Guid.TryParse(value, out parsed)
                ? parsed
                : (Guid?)null;
        }

        private static bool? ReadNullableBool(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null)
            {
                return null;
            }

            try
            {
                if (token.Type == JTokenType.Boolean)
                {
                    return token.Value<bool>();
                }

                if (token.Type == JTokenType.Integer)
                {
                    return token.Value<int>() != 0;
                }

                string value = token.ToString();
                bool boolValue;
                if (bool.TryParse(value, out boolValue))
                {
                    return boolValue;
                }

                int numericValue;
                if (int.TryParse(
                    value,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out numericValue))
                {
                    return numericValue != 0;
                }
            }
            catch
            {
            }

            return null;
        }

        private static bool ReadBool(
            JToken token,
            bool fallback)
        {
            bool? parsed = ReadNullableBool(token);
            return parsed.HasValue ? parsed.Value : fallback;
        }

        private static PromptActionType ReadActionType(
            JToken token,
            PromptActionType fallback)
        {
            if (token == null || token.Type == JTokenType.Null)
            {
                return fallback;
            }

            try
            {
                if (token.Type == JTokenType.Integer)
                {
                    int numericValue = token.Value<int>();
                    if (Enum.IsDefined(typeof(PromptActionType), numericValue))
                    {
                        return (PromptActionType)numericValue;
                    }

                    return fallback;
                }

                PromptActionType parsed;
                if (PromptActionTypeBehavior.TryParseCompatibleString(token.ToString(), out parsed))
                {
                    return parsed;
                }
            }
            catch
            {
            }

            return fallback;
        }

        private static Keys ReadKeys(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null)
            {
                return Keys.None;
            }

            try
            {
                if (token.Type == JTokenType.Integer)
                {
                    return (Keys)token.Value<int>();
                }

                string value = token.ToString();
                int numericValue;
                if (int.TryParse(
                    value,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out numericValue))
                {
                    return (Keys)numericValue;
                }

                Keys parsed;
                if (Enum.TryParse(value, true, out parsed))
                {
                    return parsed;
                }
            }
            catch
            {
            }

            return Keys.None;
        }

        private static List<FollowingActionPreset> ReadFollowingActionPresets(
            JToken token)
        {
            var presets = new List<FollowingActionPreset>();
            var array = token as JArray;
            if (array == null)
            {
                return presets;
            }

            foreach (JObject presetToken in array.OfType<JObject>())
            {
                Guid? presetId =
                    ReadGuid(presetToken["following_action_preset_id"]) ??
                    ReadGuid(presetToken["id"]) ??
                    ReadGuid(presetToken["Id"]);

                presets.Add(new FollowingActionPreset
                {
                    Id = presetId ?? Guid.NewGuid(),
                    PopupSkip = ReadBool(presetToken["popup_skip"] ?? presetToken["PopupSkip"], false),
                    Name = ReadString(
                        presetToken["name"] ??
                        presetToken["Name"]) ?? string.Empty,
                    Description = ReadString(
                        presetToken["description"] ??
                        presetToken["Description"]) ?? string.Empty,
                    ActionType = ReadActionType(
                        presetToken["operation_method"] ??
                        presetToken["action_type"] ??
                        presetToken["ActionType"],
                        PromptActionType.Replace),
                    PostActionDelaySeconds = ReadDecimal(
                        presetToken["post_action_delay_seconds"] ??
                        presetToken["PostActionDelaySeconds"],
                        0m),
                    PostActionHotkey = ReadKeys(
                        presetToken["post_action_hotkey"] ??
                        presetToken["PostActionHotkey"]),
                    PostActionHotkeyModifiers = ReadUInt(
                        presetToken["post_action_hotkey_modifiers"] ??
                        presetToken["PostActionHotkeyModifiers"],
                        0)
                });
            }

            return presets;
        }

        private static ToolItem CreateImportedTool(
            JToken toolToken,
            string hubUrl,
            string creatorId,
            string promptId)
        {
            string name =
                (ReadString(toolToken?["name"]) ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                return null;
            }

            var tool = new ToolItem
            {
                Name = name,
                Description =
                    ReadString(toolToken["description"]) ??
                    string.Empty,
                ParametersJson =
                    ReadString(toolToken["parameters_json"]) ??
                    string.Empty,
                ScriptBody =
                    ReadString(toolToken["script_body"]) ??
                    string.Empty,
                IsActive = false,
                ImportSourceHubUrl = hubUrl ?? string.Empty,
                ImportSourceCreatorId = creatorId ?? string.Empty,
                ImportSourcePromptId = promptId ?? string.Empty,
                ImportedAtUtc = DateTime.UtcNow
            };
            ToolDefinitionValidator.ApplyValidation(tool);
            return tool;
        }
    }
}
