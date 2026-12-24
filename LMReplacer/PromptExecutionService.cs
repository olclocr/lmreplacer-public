using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace LMReplacer
{
    public class PromptExecutionException : Exception
    {
        public OpenAiApiResponse Response { get; }

        public PromptExecutionException(string message, OpenAiApiResponse response = null)
            : base(message)
        {
            Response = response;
        }
    }

    public class PromptExecutionService
    {
        private const int MaxToolTurns = 5;

        private readonly OpenAiApiService _apiService;
        private readonly SettingsService _settingsService;
        private readonly ToolScriptExecutor _toolScriptExecutor;

        public PromptExecutionService(OpenAiApiService apiService, SettingsService settingsService)
            : this(apiService, settingsService, new ToolScriptExecutor())
        {
        }

        internal PromptExecutionService(
            OpenAiApiService apiService,
            SettingsService settingsService,
            ToolScriptExecutor toolScriptExecutor)
        {
            _apiService = apiService;
            _settingsService = settingsService;
            _toolScriptExecutor = toolScriptExecutor ??
                throw new ArgumentNullException(nameof(toolScriptExecutor));
        }

        public Task<OpenAiApiResponse> ExecuteApiWithToolLoopAsync(string finalPrompt, PromptItem item, ServerSettings currentSettings)
        {
            return ExecuteApiWithToolLoopAsync(
                finalPrompt,
                item,
                currentSettings,
                CancellationToken.None);
        }

        public async Task<OpenAiApiResponse> ExecuteApiWithToolLoopAsync(string finalPrompt, PromptItem item, ServerSettings currentSettings, CancellationToken cancellationToken)
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                LoggingService.AppendToLog("API 실행 요청 (Payload)", finalPrompt);
                
                var history = new List<Message>();
                history.Add(new Message { Role = "user", Content = finalPrompt });
                var toolExecutionHistory = new List<ToolExecutionRecord>();

                double? targetTemperature = currentSettings.UseModelDefaultTemperature ? (double?)null : currentSettings.Temperature;
                string resolvedSystemPrompt = SystemPromptCatalog.Resolve(item, currentSettings);
                bool disableToolUse = PromptItem.IsToolUseDisabled(item);

                // Initial request containing the user prompt
                var response = await _apiService.GetCompletionWithHistoryAsync(history, resolvedSystemPrompt, item.EnableThinking, targetTemperature, item.Tools, disableToolUse, cancellationToken);
                
                int turnCount = 0;
                int totalPromptTokens = 0;
                int totalCompletionTokens = 0;

                if (response != null && response.Usage != null)
                {
                    totalPromptTokens += response.Usage.PromptTokens;
                    totalCompletionTokens += response.Usage.CompletionTokens;
                }

                GetValidatedMessage(response, "initial API response");

                while (HasPendingToolCalls(response) && turnCount < MaxToolTurns)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    turnCount++;
                    var msg = GetValidatedMessage(response, $"tool-call response before Turn {turnCount}");
                    LoggingService.AppendToLog($"도구 호출 감지 (Turn {turnCount})", JsonConvert.SerializeObject(msg.ToolCalls));

                    // Keep track of the assistant's tool call message in history
                    history.Add(msg); 

                    foreach (var toolCall in msg.ToolCalls)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var toolDef = _settingsService.LoadTools().FirstOrDefault(t => t.Name == toolCall.Function.Name && t.IsActive);
                        string result = "";
                        
                        if (toolDef != null)
                        {
                            try
                            {
                                ToolScriptExecutionResult executionResult =
                                    await _toolScriptExecutor.ExecuteAsync(
                                        toolDef,
                                        toolCall.Function.Arguments,
                                        cancellationToken).ConfigureAwait(false);
                                result = executionResult.GetToolOutput(cancellationToken);
                                string logTitle = executionResult.Succeeded
                                    ? $"[Tool Execution '{toolDef.Name}']"
                                    : $"[Tool Error '{toolDef.Name}' - {executionResult.FailureKind}]";
                                LoggingService.AppendToLog(
                                    logTitle,
                                    $"[Args]: {toolCall.Function.Arguments}\n[Result]: {result}");
                            }
                            catch (OperationCanceledException)
                            {
                                throw;
                            }
                            catch (Exception engineEx)
                            {
                                result = $"[Error] Script execution failed: {engineEx.Message}";
                                LoggingService.AppendToLog($"[Tool Error '{toolDef.Name}']", result);
                            }
                        }
                        else
                        {
                            result = $"[Error] Unknown or inactive tool: {toolCall.Function.Name}";
                        }

                        // [New] Record summary for UI display
                        toolExecutionHistory.Add(new ToolExecutionRecord {
                            ToolName = toolCall.Function.Name,
                            Arguments = toolCall.Function.Arguments,
                            Result = result,
                            Timestamp = DateTime.Now
                        });

                        // Add tool result to history
                        history.Add(new Message { Role = "tool", Content = result, ToolCallId = toolCall.Id });
                    }

                    // Request next completion with updated history (Turn 2, 3...)
                    response = await _apiService.GetCompletionWithHistoryAsync(history, resolvedSystemPrompt, item.EnableThinking, targetTemperature, item.Tools, disableToolUse, cancellationToken);
                    LoggingService.AppendToLog($"도구 결과 전송 후 응답 (Turn {turnCount})", JsonConvert.SerializeObject(response));

                    if (response != null && response.Usage != null)
                    {
                        totalPromptTokens += response.Usage.PromptTokens;
                        totalCompletionTokens += response.Usage.CompletionTokens;
                    }

                    GetValidatedMessage(response, $"tool result response Turn {turnCount}");
                }

                if (HasPendingToolCalls(response))
                {
                    throw new PromptExecutionException($"Tool loop exceeded {MaxToolTurns} turns without final response.", response);
                }

                if (response != null)
                {
                    response.ToolExecutionHistory = toolExecutionHistory;

                    // Aggregate final usage
                    if (response.Usage == null) response.Usage = new Usage();
                    response.Usage.PromptTokens = totalPromptTokens;
                    response.Usage.CompletionTokens = totalCompletionTokens;
                    response.Usage.TotalTokens = totalPromptTokens + totalCompletionTokens;
                }

                return response;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Prompt execution failed - Execute prompt flow", ex.ToString());
                LoggingService.AppendToLog("API 실행 오류", ex.Message);
                throw;
            }
        }

        private static Message GetValidatedMessage(OpenAiApiResponse response, string stage)
        {
            string errorMessage = GetResponseErrorMessage(response);
            if (!string.IsNullOrEmpty(errorMessage))
            {
                LogResponseApplyFailure(stage, errorMessage, response);
                throw new PromptExecutionException(errorMessage, response);
            }

            return response.Choices[0].Message;
        }

        private static void LogResponseApplyFailure(string stage, string reason, OpenAiApiResponse response)
        {
            var builder = new StringBuilder();
            builder.AppendLine("Stage: " + (stage ?? "Apply API response"));
            builder.AppendLine("Reason: " + reason);
            if (!string.IsNullOrWhiteSpace(response?.FullTranscript))
            {
                builder.AppendLine();
                builder.AppendLine("[Transcript]");
                builder.AppendLine(response.FullTranscript);
            }
            else if (!string.IsNullOrWhiteSpace(response?.RawJson))
            {
                builder.AppendLine();
                builder.AppendLine("[Raw response]");
                builder.AppendLine(response.RawJson);
            }

            LoggingService.AppendToLog(
                "Prompt execution failed - Apply API response",
                builder.ToString().TrimEnd());
        }

        private static string GetResponseErrorMessage(OpenAiApiResponse response)
        {
            if (response == null)
            {
                return "API response was empty.";
            }

            if (response.Choices == null || response.Choices.Count == 0)
            {
                return "API response did not include choices.";
            }

            Choice choice = response.Choices[0];
            if (choice == null)
            {
                return "API response choice was empty.";
            }

            if (string.Equals(choice.FinishReason, "error", StringComparison.OrdinalIgnoreCase))
            {
                string serviceMessage = choice.Message?.Content;
                return string.IsNullOrWhiteSpace(serviceMessage)
                    ? "API returned an error response."
                    : serviceMessage;
            }

            if (choice.Message == null)
            {
                return "API response did not include a message.";
            }

            return null;
        }

        private static bool HasPendingToolCalls(OpenAiApiResponse response)
        {
            Message message = response?.Choices?.FirstOrDefault()?.Message;
            return message?.ToolCalls != null && message.ToolCalls.Count > 0;
        }

        public Task<PromptItem> IdentifyPromptByAiAsync(string selectedText, List<PromptItem> autoPrompts, ServerSettings settings)
        {
            return IdentifyPromptByAiAsync(
                selectedText,
                autoPrompts,
                settings,
                CancellationToken.None);
        }

        public async Task<PromptItem> IdentifyPromptByAiAsync(string selectedText, List<PromptItem> autoPrompts, ServerSettings settings, CancellationToken cancellationToken)
        {
            AutoPromptSelectionDefinition definition = AutoPromptSelectionDefinitionBuilder.Build(autoPrompts);
            IDictionary<string, AutoPromptInputValue> inputValues =
                new Dictionary<string, AutoPromptInputValue>(StringComparer.OrdinalIgnoreCase)
                {
                    { AutoPromptInputTypeCatalog.Text, AutoPromptInputValue.FromText(AutoPromptInputTypeCatalog.Text, selectedText) }
                };
            AutoPromptSelectionDefinition usableDefinition =
                AutoPromptSelectionDefinitionBuilder.FilterForUsableInputs(definition, inputValues);
            return await IdentifyPromptByAiAsync(usableDefinition, inputValues, settings, cancellationToken);
        }

        internal async Task<PromptItem> IdentifyPromptByAiAsync(
            AutoPromptSelectionDefinition definition,
            IDictionary<string, AutoPromptInputValue> inputValues,
            ServerSettings settings,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (definition == null || definition.Candidates.Count == 0)
            {
                return null;
            }

            string startTag = "<|FINAL|>";
            string endTag = "<|/FINAL|>";

            if (!string.IsNullOrEmpty(settings.ExtractionRegex))
            {
                string[] parts = settings.ExtractionRegex.Split(new[] { "([\\s\\S]*?)" }, StringSplitOptions.None);
                if (parts.Length == 2 && !string.IsNullOrEmpty(parts[0]) && !string.IsNullOrEmpty(parts[1]))
                {
                    startTag = parts[0];
                    endTag = parts[1];
                }
            }

            string metaPrompt = AutoPromptSelectionPromptBuilder.BuildClassificationPrompt(
                definition,
                inputValues,
                startTag,
                endTag);
            LoggingService.AppendToLog("1차 분류 요청 전송", metaPrompt);

            var response = await _apiService.GetIsolatedClassificationAsync(metaPrompt, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (response == null || response.Choices == null || response.Choices.Count == 0) return null;

            string content = response.Choices[0].Message.Content;
            string processed = ApplyResponseStrategy(content, settings);

            if (string.IsNullOrEmpty(processed) || processed.StartsWith("[")) return null;
            processed = processed.Trim();
            if (string.Equals(processed, "NO_MATCH", StringComparison.OrdinalIgnoreCase)) return null;

            AutoPromptSelectionCandidate selectedCandidate = definition.Candidates.FirstOrDefault(candidate =>
                candidate != null &&
                candidate.Prompt != null &&
                string.Equals(candidate.Prompt.Title ?? string.Empty, processed, StringComparison.OrdinalIgnoreCase));
            if (selectedCandidate == null || !AreAllRequiredInputsUsable(selectedCandidate, inputValues))
            {
                return null;
            }

            return selectedCandidate.Prompt;
        }

        public Task<FollowingActionSelectionResult> SelectFollowingActionByAiAsync(PromptItem item, string selectedText, string resultText, ServerSettings settings)
        {
            return SelectFollowingActionByAiAsync(
                item,
                selectedText,
                resultText,
                settings,
                CancellationToken.None);
        }

        public async Task<FollowingActionSelectionResult> SelectFollowingActionByAiAsync(PromptItem item, string selectedText, string resultText, ServerSettings settings, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = new FollowingActionSelectionResult();
            var presets = FollowingActionSelectionProtocol.GetAvailableFollowingActionPresets(item);
            if (presets.Count == 0)
            {
                result.Error = "선택 가능한 후속 액션 프리셋이 없습니다.";
                return result;
            }

            try
            {
                string prompt = FollowingActionSelectionProtocol.BuildFollowingActionSelectionPrompt(item, selectedText, resultText, presets);
                object toolDefinition = FollowingActionSelectionProtocol.BuildFollowingActionSelectionTool(presets.Count);
                OpenAiApiResponse response = await _apiService.GetCompletionWithSingleToolChoiceAsync(
                    prompt,
                    toolDefinition,
                    "select_following_action",
                    null,
                    false,
                    0.0,
                    cancellationToken);

                ToolCall toolCall = response?.Choices?.FirstOrDefault()?.Message?.ToolCalls?
                    .FirstOrDefault(call => string.Equals(call?.Function?.Name, "select_following_action", StringComparison.OrdinalIgnoreCase));
                string arguments = toolCall?.Function?.Arguments;

                if (string.IsNullOrWhiteSpace(arguments))
                {
                    arguments = response?.Choices?.FirstOrDefault()?.Message?.Content;
                }

                result.RawArguments = arguments;
                int presetNumber;
                if (!FollowingActionSelectionProtocol.TryReadFollowingActionPresetNumber(arguments, out presetNumber))
                {
                    result.Error = "AI가 select_following_action 도구 인자를 반환하지 않았습니다.";
                    return result;
                }

                if (presetNumber < 1 || presetNumber > presets.Count)
                {
                    result.Error = $"AI가 범위를 벗어난 프리셋 번호를 선택했습니다: {presetNumber}";
                    return result;
                }

                result.Succeeded = true;
                result.PresetNumber = presetNumber;
                result.Preset = presets[presetNumber - 1];
                return result;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                result.Error = ex.Message;
                LoggingService.AppendToLog("Following Action Selection Error", ex.ToString());
                return result;
            }
        }

        public static string BuildFollowingActionSelectionPreviewPrompt(PromptItem item, string selectedTextPlaceholder = null, string resultTextPlaceholder = null)
        {
            return FollowingActionSelectionProtocol.BuildFollowingActionSelectionPreviewPrompt(item, selectedTextPlaceholder, resultTextPlaceholder);
        }

        private static bool AreAllRequiredInputsUsable(
            AutoPromptSelectionCandidate candidate,
            IDictionary<string, AutoPromptInputValue> inputValues)
        {
            foreach (string inputType in candidate == null
                ? Enumerable.Empty<string>()
                : candidate.RequiredInputTypes)
            {
                AutoPromptInputValue value;
                if (inputValues == null ||
                    !inputValues.TryGetValue(inputType, out value) ||
                    value == null ||
                    !value.IsUsable)
                {
                    return false;
                }
            }

            return true;
        }
        public string ApplyResponseStrategy(string rawText, ServerSettings settings)
        {
            if (string.IsNullOrEmpty(rawText)) return string.Empty;
            string processed = rawText;
            if (!string.IsNullOrEmpty(settings.RemovalRegex))
            {
                try { processed = System.Text.RegularExpressions.Regex.Replace(processed, "(?s)" + settings.RemovalRegex, "", System.Text.RegularExpressions.RegexOptions.IgnoreCase); }
                catch (Exception ex)
                {
                    LoggingService.AppendToLog(
                        "Prompt execution failed - Apply response strategy",
                        $"RemovalRegex: {settings.RemovalRegex}\n{ex}");
                }
            }
            if (!string.IsNullOrEmpty(settings.ExtractionRegex))
            {
                try
                {
                    var match = System.Text.RegularExpressions.Regex.Match(processed, settings.ExtractionRegex, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (match.Success && match.Groups.Count > 1) return match.Groups[1].Value.Trim();
                }
                catch (Exception ex)
                {
                    LoggingService.AppendToLog(
                        "Prompt execution failed - Apply response strategy",
                        $"ExtractionRegex: {settings.ExtractionRegex}\n{ex}");
                }
            }
            return processed.Trim();
        }
    }
}
