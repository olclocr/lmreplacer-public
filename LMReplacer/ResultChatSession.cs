using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace LMReplacer
{
    internal sealed class ResultChatDisplayEntry
    {
        public string Role { get; set; }
        public string Name { get; set; }
        public string Content { get; set; }
        public DateTime Timestamp { get; set; }
    }

    internal sealed class ResultChatSession
    {
        private const int MaxToolTurns = 5;
        private static readonly HttpClient Client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        private readonly ServerSettings _settings;
        private readonly ToolScriptExecutor _toolScriptExecutor;
        private readonly Func<List<ToolItem>> _loadTools;
        private readonly ResultChatToolPolicySnapshot _toolPolicySnapshot;
        private readonly List<Message> _history = new List<Message>();
        private readonly Dictionary<string, string> _toolCallNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public ResultChatSession(HistoryItem seed, ServerSettings settings, SettingsService settingsService)
            : this(seed, settings, settingsService, new ToolScriptExecutor())
        {
        }

        internal ResultChatSession(
            HistoryItem seed,
            ServerSettings settings,
            SettingsService settingsService,
            ToolScriptExecutor toolScriptExecutor)
            : this(seed, settings, settingsService, toolScriptExecutor, null)
        {
        }

        internal ResultChatSession(
            HistoryItem seed,
            ServerSettings settings,
            Func<List<ToolItem>> loadTools)
            : this(seed, settings, null, new ToolScriptExecutor(), loadTools)
        {
        }

        private ResultChatSession(
            HistoryItem seed,
            ServerSettings settings,
            SettingsService settingsService,
            ToolScriptExecutor toolScriptExecutor,
            Func<List<ToolItem>> loadTools)
        {
            _settings = settings ?? new ServerSettings();
            _toolScriptExecutor = toolScriptExecutor ??
                throw new ArgumentNullException(nameof(toolScriptExecutor));
            SettingsService resolvedSettingsService = settingsService;
            if (loadTools == null)
            {
                resolvedSettingsService = resolvedSettingsService ?? SettingsService.Instance;
            }

            _loadTools = loadTools ?? resolvedSettingsService.LoadTools;
            _toolPolicySnapshot = ResultChatToolPolicySnapshot.FromHistory(seed);
            DisplayEntries = new List<ResultChatDisplayEntry>();
            InitializeFromSeed(seed);
        }

        public List<ResultChatDisplayEntry> DisplayEntries { get; private set; }

        public ResultChatDisplayEntry AddUserMessage(string content)
        {
            var message = new Message { Role = "user", Content = content ?? "" };
            _history.Add(message);

            var entry = CreateDisplayEntry("User", null, message.Content);
            DisplayEntries.Add(entry);
            return entry;
        }

        public async Task<IList<ResultChatDisplayEntry>> ContinueAssistantAsync(bool enableThinking, CancellationToken cancellationToken)
        {
            var added = new List<ResultChatDisplayEntry>();
            OpenAiApiResponse response = await RequestCompletionAsync(enableThinking, cancellationToken).ConfigureAwait(false);
            int toolTurns = 0;

            while (HasToolCalls(response) && toolTurns < MaxToolTurns)
            {
                toolTurns++;
                Message assistantMessage = response.Choices[0].Message;
                _history.Add(assistantMessage);
                AddAssistantEntry(assistantMessage, added);

                foreach (var toolCall in assistantMessage.ToolCalls)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string toolName = toolCall.Function == null ? "" : toolCall.Function.Name;
                    if (!string.IsNullOrEmpty(toolCall.Id))
                    {
                        _toolCallNames[toolCall.Id] = toolName;
                    }

                    string result = await ExecuteToolAsync(
                        toolCall,
                        cancellationToken).ConfigureAwait(false);
                    var toolMessage = new Message
                    {
                        Role = "tool",
                        Content = result,
                        ToolCallId = toolCall.Id
                    };
                    _history.Add(toolMessage);

                    var toolEntry = CreateDisplayEntry("Tool", toolName, result);
                    DisplayEntries.Add(toolEntry);
                    added.Add(toolEntry);
                }

                response = await RequestCompletionAsync(enableThinking, cancellationToken).ConfigureAwait(false);
            }

            if (HasToolCalls(response))
            {
                var limitEntry = CreateDisplayEntry("System", null, "툴 호출 반복 한도에 도달했습니다. 여기까지의 툴 결과를 바탕으로 다시 질문해 주세요.");
                DisplayEntries.Add(limitEntry);
                added.Add(limitEntry);
                return added;
            }

            Message finalMessage = OpenAiApiResponse.GetFirstMessage(response);
            if (finalMessage == null)
            {
                throw new InvalidOperationException("No response from API.");
            }

            _history.Add(finalMessage);
            AddAssistantEntry(finalMessage, added);
            return added;
        }

        private void InitializeFromSeed(HistoryItem seed)
        {
            if (seed == null)
            {
                return;
            }

            _history.AddRange(ResultChatSeedBuilder.Build(
                seed,
                ex => LoggingService.AppendToLog("Result Chat Transcript Parse Error", ex.Message)));

            RebuildDisplayEntries();
        }

        private void RebuildDisplayEntries()
        {
            DisplayEntries.Clear();
            _toolCallNames.Clear();

            foreach (var message in _history)
            {
                if (message == null)
                {
                    continue;
                }

                string role = (message.Role ?? "").ToLowerInvariant();
                if (role == "assistant")
                {
                    AddAssistantEntry(message, DisplayEntries);
                }
                else if (role == "tool")
                {
                    string toolName = "";
                    if (!string.IsNullOrEmpty(message.ToolCallId))
                    {
                        _toolCallNames.TryGetValue(message.ToolCallId, out toolName);
                    }

                    DisplayEntries.Add(CreateDisplayEntry("Tool", toolName, message.Content));
                }
                else if (role == "user")
                {
                    DisplayEntries.Add(CreateDisplayEntry("User", null, message.Content));
                }
                else if (role == "system")
                {
                    DisplayEntries.Add(CreateDisplayEntry("System", null, message.Content));
                }
            }
        }

        private void AddAssistantEntry(Message message, IList<ResultChatDisplayEntry> target)
        {
            if (message == null)
            {
                return;
            }

            string content = message.Content ?? "";
            if (message.ToolCalls != null && message.ToolCalls.Count > 0)
            {
                var sb = new StringBuilder();
                if (!string.IsNullOrWhiteSpace(content))
                {
                    sb.AppendLine(content.Trim());
                    sb.AppendLine();
                }

                sb.AppendLine("툴 호출:");
                foreach (var toolCall in message.ToolCalls)
                {
                    string toolName = toolCall.Function == null ? "" : toolCall.Function.Name;
                    if (!string.IsNullOrEmpty(toolCall.Id))
                    {
                        _toolCallNames[toolCall.Id] = toolName;
                    }

                    sb.AppendLine("- " + toolName);
                    if (toolCall.Function != null && !string.IsNullOrWhiteSpace(toolCall.Function.Arguments))
                    {
                        sb.AppendLine(toolCall.Function.Arguments);
                    }
                }

                content = sb.ToString().Trim();
            }

            if (string.IsNullOrWhiteSpace(content))
            {
                content = "(응답 내용 없음)";
            }

            var entry = CreateDisplayEntry("Assistant", null, content);
            DisplayEntries.Add(entry);
            if (!object.ReferenceEquals(target, DisplayEntries))
            {
                target.Add(entry);
            }
        }

        private async Task<OpenAiApiResponse> RequestCompletionAsync(bool enableThinking, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(_settings.BaseUrl))
            {
                throw new InvalidOperationException("서버 주소(Base URL)가 비어 있습니다.");
            }
            var requestPayload = new Dictionary<string, object>
            {
                { "model", _settings.ModelName },
                { "messages", _history }
            };
            OpenAiApiService.ApplyModelSpecificRequestOptions(requestPayload, _settings.ModelName, _settings.ServiceProvider, enableThinking);

            if (!_settings.UseModelDefaultTemperature)
            {
                requestPayload["temperature"] = _settings.Temperature;
            }

            var toolsPayload = BuildAllowedToolsPayload();
            if (toolsPayload.Count > 0)
            {
                requestPayload["tools"] = toolsPayload;
                requestPayload["tool_choice"] = "auto";
            }

            string jsonPayload = JsonConvert.SerializeObject(requestPayload, Formatting.Indented, new JsonSerializerSettings
            {
                NullValueHandling = NullValueHandling.Ignore
            });

            using (var request = new HttpRequestMessage(HttpMethod.Post, _settings.BaseUrl))
            {
                request.Content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");
                if (!string.IsNullOrWhiteSpace(_settings.ApiKey))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.ApiKey.Trim());
                }

                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                using (HttpResponseMessage response = await Client.SendAsync(request, cancellationToken).ConfigureAwait(false))
                {
                    string responseBody = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode)
                    {
                        throw new InvalidOperationException("[API 오류 " + response.StatusCode + "] " + responseBody);
                    }

                    var apiResponse = JsonConvert.DeserializeObject<OpenAiApiResponse>(responseBody);
                    if (apiResponse == null)
                    {
                        throw new InvalidOperationException("API 응답을 해석할 수 없습니다.");
                    }

                    apiResponse.RawJson = responseBody;
                    apiResponse.FullTranscript = ">>> [RESULT CHAT REQUEST] >>>" + Environment.NewLine +
                                                 jsonPayload + Environment.NewLine +
                                                 "<<< [RESPONSE] <<<" + Environment.NewLine +
                                                 responseBody;
                    DetectAndFixPseudoToolCall(apiResponse);
                    LoggingService.AppendToLog("API Communication (Result Chat)", apiResponse.FullTranscript);
                    return apiResponse;
                }
            }
        }

        private List<object> BuildAllowedToolsPayload()
        {
            return ToolDefinitionValidator.BuildFunctionPayloads(
                LoadAllowedTools(),
                (tool, error) => LoggingService.AppendToLog(
                    "Result Chat Invalid Tool Definition",
                    (tool?.Name ?? "(unnamed)") + ": " + error));
        }

        private async Task<string> ExecuteToolAsync(
            ToolCall toolCall,
            CancellationToken cancellationToken)
        {
            string toolName = toolCall == null || toolCall.Function == null ? "" : toolCall.Function.Name;
            string arguments = toolCall == null || toolCall.Function == null ? "{}" : toolCall.Function.Arguments;
            var tool = LoadAllowedTools().FirstOrDefault(t =>
                string.Equals(t.Name, toolName, StringComparison.OrdinalIgnoreCase));
            if (tool == null)
            {
                return "[Error] Unknown, inactive, or not permitted tool: " + toolName;
            }

            try
            {
                ToolScriptExecutionResult executionResult =
                    await _toolScriptExecutor.ExecuteAsync(
                        tool,
                        arguments,
                        cancellationToken).ConfigureAwait(false);
                string result = executionResult.GetToolOutput(cancellationToken);
                string logTitle = executionResult.Succeeded
                    ? "[Result Chat Tool Execution '" + tool.Name + "']"
                    : "[Result Chat Tool Error '" + tool.Name + "' - " +
                      executionResult.FailureKind + "]";
                LoggingService.AppendToLog(
                    logTitle,
                    "[Args]: " + arguments + Environment.NewLine + "[Result]: " + result);
                return result;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                string result = "[Error] Script execution failed: " + ex.Message;
                LoggingService.AppendToLog("[Result Chat Tool Error '" + toolName + "']", result);
                return result;
            }
        }

        private void DetectAndFixPseudoToolCall(OpenAiApiResponse apiResponse)
        {
            Message message = OpenAiApiResponse.GetFirstMessage(apiResponse);
            if (message == null || (message.ToolCalls != null && message.ToolCalls.Count > 0))
            {
                return;
            }

            string content = message.Content == null ? "" : message.Content.Trim();
            if (string.IsNullOrEmpty(content))
            {
                return;
            }

            try
            {
                PseudoToolCallNormalizer.Apply(
                    message, content, LoadAllowedTools, StringComparison.Ordinal);
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Result Chat Pseudo Tool Parse Error", ex.Message);
            }
        }

        private List<ToolItem> LoadAllowedTools()
        {
            return _toolPolicySnapshot.Resolve(
                _settings.UseSystemTools,
                _loadTools() ?? new List<ToolItem>());
        }

        private static bool HasToolCalls(OpenAiApiResponse response)
        {
            Message message = OpenAiApiResponse.GetFirstMessage(response);
            return message != null && message.ToolCalls != null && message.ToolCalls.Count > 0;
        }

        private static ResultChatDisplayEntry CreateDisplayEntry(string role, string name, string content)
        {
            return new ResultChatDisplayEntry
            {
                Role = role,
                Name = name,
                Content = content ?? "",
                Timestamp = DateTime.Now
            };
        }
    }
}
