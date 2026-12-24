using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using System.Linq;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Polly;
using Polly.Retry;
namespace LMReplacer
{
    public class OpenAiApiService
    {
        private static readonly HttpClient client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        private readonly ServerSettings _settings;
        private readonly HttpClient _apiClient;
        private readonly AsyncRetryPolicy<OpenAiHttpResult> _retryPolicy;
        private readonly Func<List<ToolItem>> _loadTools;

        public OpenAiApiService(ServerSettings settings)
            : this(settings, null)
        {
        }

        internal OpenAiApiService(
            ServerSettings settings,
            Func<List<ToolItem>> loadTools)
            : this(settings, loadTools, client)
        {
        }

        internal OpenAiApiService(
            ServerSettings settings,
            Func<List<ToolItem>> loadTools,
            HttpClient apiClient)
        {
            _settings = settings;
            _apiClient = apiClient ?? throw new ArgumentNullException(nameof(apiClient));
            _loadTools = loadTools ?? SettingsService.Instance.LoadTools;
            // Polly Retry Policy: 429 (Too Many Requests), 5xx (Server Errors), or specific error messages
            _retryPolicy = Policy
                .HandleResult<OpenAiHttpResult>(r =>
                    r.StatusCode == (System.Net.HttpStatusCode)429 ||
                    (int)r.StatusCode >= 500 ||
                    r.Body.Contains("Unknown channel: None"))
                .WaitAndRetryAsync(3,
                    sleepDurationProvider: (retryCount, result, context) =>
                    {
                        double delaySeconds = Math.Pow(2, retryCount);
                        if (result.Result.StatusCode == (System.Net.HttpStatusCode)429)
                        {
                            var response = result.Result;
                            var responseBody = result.Result.Body;
                            if (response.Headers.RetryAfter != null)
                            {
                                if (response.Headers.RetryAfter.Delta.HasValue)
                                    delaySeconds = Math.Max(delaySeconds, response.Headers.RetryAfter.Delta.Value.TotalSeconds);
                                else if (response.Headers.RetryAfter.Date.HasValue)
                                    delaySeconds = Math.Max(delaySeconds, (response.Headers.RetryAfter.Date.Value - DateTimeOffset.Now).TotalSeconds);
                            }
                            try {
                                if (responseBody.Contains("try again in")) {
                                    int idx = responseBody.IndexOf("try again in");
                                    string part = responseBody.Substring(idx + 12).Trim();
                                    int spaceIdx = part.IndexOf("s");
                                    if (spaceIdx > 0 && double.TryParse(part.Substring(0, spaceIdx), out double parsed))
                                        delaySeconds = Math.Max(delaySeconds, parsed);
                                }
                            } catch (Exception ex) { LoggingService.AppendToLog("Retry Delay Parse Error", ex.Message); /* Ignore expected exception */ }
                        }
                        return TimeSpan.FromSeconds(Math.Max(0.5, delaySeconds + 0.5));
                    },
                    onRetryAsync: (result, timespan, retryCount, context) =>
                    {
                        LoggingService.AppendToLog("API Retry", $"Retry {retryCount} due to {result.Result.StatusCode}");
                        return Task.CompletedTask;
                    });
        }

        public static bool ResolveEnableThinking(bool? enableThinking)
        {
            return OpenAiModelRequestOptions.ResolveEnableThinking(enableThinking);
        }

        internal static void ApplyModelSpecificRequestOptions(
            IDictionary<string, object> requestPayload,
            string modelName,
            string serviceProvider,
            bool? enableThinking)
        {
            OpenAiModelRequestOptions.Apply(requestPayload, modelName, serviceProvider, enableThinking);
        }

        public Task<OpenAiApiResponse> GetCompletionAsync(string promptMessage, string systemPrompt = null, bool useStructuredOutput = false, bool? enableThinking = null, double? temperature = null, bool disableToolsOverride = false, IEnumerable<string> allowedTools = null)
        {
            return GetCompletionAsync(
                promptMessage,
                systemPrompt,
                useStructuredOutput,
                enableThinking,
                temperature,
                disableToolsOverride,
                allowedTools,
                CancellationToken.None);
        }

        public async Task<OpenAiApiResponse> GetCompletionAsync(string promptMessage, string systemPrompt, bool useStructuredOutput, bool? enableThinking, double? temperature, bool disableToolsOverride, IEnumerable<string> allowedTools, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string jsonPayload;
            var transcript = new StringBuilder();
            try
            {
                if (string.IsNullOrEmpty(_settings.BaseUrl))
                {
                    LogPromptExecutionFailure("Build request payload", "Settings error: Base URL is required.");
                    return CreateErrorResponse("설정 오류: 서버 주소(Base URL)를 입력해야 합니다.");
                }
                var requestPayload = OpenAiRequestBuilder.CreateCompletion(
                    _settings, promptMessage, systemPrompt, enableThinking, temperature);

                if (_settings.UseSystemTools && !disableToolsOverride)
                {
                    var toolsList = BuildFilteredToolsPayload(allowedTools);
                    if (toolsList != null && toolsList.Count > 0)
                    {
                        requestPayload["tools"] = toolsList;
                        requestPayload["tool_choice"] = "auto";
                    }
                }
                jsonPayload = OpenAiRequestBuilder.Serialize(requestPayload, useStructuredOutput);
                transcript.AppendLine(">>> [REQUEST] >>>");
                transcript.AppendLine(jsonPayload);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogPromptExecutionFailure("Build request payload", "The prompt request payload could not be created.", ex);
                return CreateErrorResponse($"Request payload build failed: {ex.Message}");
            }

            try
            {
                var retryResult = await _retryPolicy.ExecuteAsync(async token =>
                {
                    return await SendJsonPayloadAsync(jsonPayload, "Send request", token);
                }, cancellationToken);
                OpenAiHttpResult response = retryResult;
                string responseBody = retryResult.Body;
                transcript.AppendLine("<<< [RESPONSE] <<<");
                transcript.AppendLine(responseBody);
                if (!response.IsSuccessStatusCode)
                {
                    LogPromptExecutionFailure(
                        "Receive response",
                        $"The prompt request returned {FormatHttpStatus(response)}.\nResponse body:\n{responseBody}",
                        null,
                        transcript.ToString());
                    var err = CreateErrorResponse($"[API 오류 {response.StatusCode}] {responseBody}", responseBody);
                    err.FullTranscript = transcript.ToString();
                    return err;
                }
                var apiResponse = DeserializeApiResponseOrError(
                    responseBody,
                    transcript,
                    "API Communication",
                    "Apply response");
                DetectAndFixPseudoToolCall(apiResponse, allowedTools);
                return apiResponse;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogPromptExecutionFailure(
                    "Send or receive request",
                    "The prompt request failed before a usable response was received.",
                    ex,
                    transcript.ToString());
                return CreateErrorResponse($"HTTP 요청 실패: {ex.Message}");
            }
        }
        /// <summary>
        /// </summary>
        public Task<OpenAiApiResponse> GetIsolatedClassificationAsync(string promptMessage)
        {
            return GetIsolatedClassificationAsync(promptMessage, CancellationToken.None);
        }

        public async Task<OpenAiApiResponse> GetIsolatedClassificationAsync(string promptMessage, CancellationToken cancellationToken)
        {
            // Classification usually doesn't need thinking
            return await GetCompletionAsync(promptMessage, null, false, false, 0.0, true, null, cancellationToken);
        }

        public Task<OpenAiApiResponse> GetCompletionWithSingleToolChoiceAsync(string promptMessage, object toolDefinition, string toolName, string systemPrompt = null, bool? enableThinking = null, double? temperature = null)
        {
            return GetCompletionWithSingleToolChoiceAsync(
                promptMessage,
                toolDefinition,
                toolName,
                systemPrompt,
                enableThinking,
                temperature,
                CancellationToken.None);
        }

        public async Task<OpenAiApiResponse> GetCompletionWithSingleToolChoiceAsync(string promptMessage, object toolDefinition, string toolName, string systemPrompt, bool? enableThinking, double? temperature, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string jsonPayload;
            var transcript = new StringBuilder();
            try
            {
                if (string.IsNullOrEmpty(_settings.BaseUrl))
                {
                    LogPromptExecutionFailure("Build tool-choice request payload", "Settings error: Base URL is required.");
                    return CreateErrorResponse("?ㅼ젙 ?ㅻ쪟: ?쒕쾭 二쇱냼(Base URL)瑜??낅젰?댁빞 ?⑸땲??");
                }

                var requestPayload = OpenAiRequestBuilder.CreateToolChoice(
                    _settings, promptMessage, toolDefinition, toolName, systemPrompt, enableThinking, temperature);

                jsonPayload = OpenAiRequestBuilder.Serialize(requestPayload);
                transcript.AppendLine(">>> [TOOL CHOICE REQUEST] >>>");
                transcript.AppendLine(jsonPayload);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogPromptExecutionFailure("Build tool-choice request payload", "The tool-choice request payload could not be created.", ex);
                return CreateErrorResponse($"Tool choice request payload build failed: {ex.Message}");
            }

            try
            {
                var retryResult = await _retryPolicy.ExecuteAsync(async token =>
                {
                    return await SendJsonPayloadAsync(jsonPayload, "Send tool-choice request", token);
                }, cancellationToken);

                OpenAiHttpResult response = retryResult;
                string responseBody = retryResult.Body;
                transcript.AppendLine("<<< [RESPONSE] <<<");
                transcript.AppendLine(responseBody);

                if (!response.IsSuccessStatusCode)
                {
                    LogPromptExecutionFailure(
                        "Receive tool-choice response",
                        $"The tool-choice request returned {FormatHttpStatus(response)}.\nResponse body:\n{responseBody}",
                        null,
                        transcript.ToString());
                    var err = CreateErrorResponse($"[API ?ㅻ쪟 {response.StatusCode}] {responseBody}", responseBody);
                    err.FullTranscript = transcript.ToString();
                    return err;
                }

                var apiResponse = DeserializeApiResponseOrError(
                    responseBody,
                    transcript,
                    "API Communication (Tool Choice)",
                    "Apply tool-choice response");
                return apiResponse;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogPromptExecutionFailure(
                    "Send or receive tool-choice request",
                    "The tool-choice request failed before a usable response was received.",
                    ex,
                    transcript.ToString());
                return CreateErrorResponse($"Tool choice ?붿껌 ?ㅽ뙣: {ex.Message}");
            }
        }

        public Task<OpenAiApiResponse> GetCompletionWithHistoryAsync(List<Message> history, string systemPrompt = null, bool? enableThinking = null, double? temperature = null, IEnumerable<string> allowedTools = null)
        {
            return GetCompletionWithHistoryAsync(
                history,
                systemPrompt,
                enableThinking,
                temperature,
                allowedTools,
                CancellationToken.None);
        }

        public Task<OpenAiApiResponse> GetCompletionWithHistoryAsync(List<Message> history, string systemPrompt, bool? enableThinking, double? temperature, IEnumerable<string> allowedTools, CancellationToken cancellationToken)
        {
            return GetCompletionWithHistoryAsync(
                history,
                systemPrompt,
                enableThinking,
                temperature,
                allowedTools,
                false,
                cancellationToken);
        }

        public async Task<OpenAiApiResponse> GetCompletionWithHistoryAsync(List<Message> history, string systemPrompt, bool? enableThinking, double? temperature, IEnumerable<string> allowedTools, bool disableToolsOverride, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string jsonPayload;
            var transcript = new StringBuilder();
            try
            {
                if (string.IsNullOrEmpty(_settings.BaseUrl))
                {
                    LogPromptExecutionFailure("Build history request payload", "Settings error: Base URL is required.");
                    return CreateErrorResponse("Settings error: Base URL is required.");
                }

                var requestPayload = OpenAiRequestBuilder.CreateHistory(_settings, history, systemPrompt, temperature);
                if (_settings.UseSystemTools && !disableToolsOverride)
                {
                    var toolsList = BuildFilteredToolsPayload(allowedTools);
                    if (toolsList != null && toolsList.Count > 0)
                    {
                        requestPayload["tools"] = toolsList;
                        requestPayload["tool_choice"] = "auto";
                    }
                }
                ApplyModelSpecificRequestOptions(requestPayload, _settings.ModelName, _settings.ServiceProvider, enableThinking);

                jsonPayload = OpenAiRequestBuilder.Serialize(requestPayload);
                transcript.AppendLine(">>> [HISTORY REQUEST] >>>");
                transcript.AppendLine(jsonPayload);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogPromptExecutionFailure("Build history request payload", "The history request payload could not be created.", ex);
                return CreateErrorResponse($"History request payload build failed: {ex.Message}");
            }

            try
            {
                var retryResult = await _retryPolicy.ExecuteAsync(async token =>
                {
                    return await SendJsonPayloadAsync(jsonPayload, "Send history request", token);
                }, cancellationToken);
                OpenAiHttpResult response = retryResult;
                string responseBody = retryResult.Body;
                transcript.AppendLine("<<< [RESPONSE] <<<");
                transcript.AppendLine(responseBody);

                if (!response.IsSuccessStatusCode)
                {
                    LogPromptExecutionFailure(
                        "Receive history response",
                        $"The history request returned {FormatHttpStatus(response)}.\nResponse body:\n{responseBody}",
                        null,
                        transcript.ToString());
                    var err = CreateErrorResponse($"[API error {response.StatusCode}] {responseBody}", responseBody);
                    err.FullTranscript = transcript.ToString();
                    LoggingService.AppendToLog("API Communication (History)", err.FullTranscript);
                    return err;
                }

                var apiResponse = DeserializeApiResponseOrError(
                    responseBody,
                    transcript,
                    "API Communication (History)",
                    "Apply history response");
                DetectAndFixPseudoToolCall(apiResponse, allowedTools);
                return apiResponse;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                var err = CreateErrorResponse($"History request failed: {ex.Message}");
                err.FullTranscript = transcript.ToString();
                LogPromptExecutionFailure(
                    "Send or receive history request",
                    "The history request failed before a usable response was received.",
                    ex,
                    transcript.ToString());
                LoggingService.AppendToLog("API Communication (History Error)", err.FullTranscript);
                return err;
            }
        }

        private async Task<OpenAiHttpResult> SendJsonPayloadAsync(
            string jsonPayload,
            string diagnosticStage,
            CancellationToken token)
        {
            HttpResponseMessage response;
            try
            {
                using (var request = new HttpRequestMessage(HttpMethod.Post, _settings.BaseUrl))
                {
                    request.Content = new StringContent(jsonPayload, Encoding.UTF8, "application/json");
                    if (!string.IsNullOrEmpty(_settings.ApiKey))
                        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.ApiKey.Trim());
                    request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                    response = await _apiClient.SendAsync(request, token);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                LogPromptExecutionFailure(
                    diagnosticStage,
                    $"Failed while sending the HTTP request to {GetBaseUrlForLog()}.",
                    ex);
                throw;
            }

            using (response)
            {
                try
                {
                    string body = response.Content == null
                        ? string.Empty
                        : await response.Content.ReadAsStringAsync();
                    token.ThrowIfCancellationRequested();
                    return new OpenAiHttpResult(response, body);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    LogPromptExecutionFailure(
                        diagnosticStage.Replace("Send", "Receive"),
                        $"Failed while reading the HTTP response body.\nStatus: {FormatHttpStatus(response)}",
                        ex);
                    throw;
                }
            }
        }

        private OpenAiApiResponse DeserializeApiResponseOrError(
            string responseBody,
            StringBuilder transcript,
            string communicationLogTitle,
            string diagnosticStage)
        {
            try
            {
                var apiResponse = JsonConvert.DeserializeObject<OpenAiApiResponse>(responseBody);
                if (apiResponse == null)
                {
                    return CreateResponseApplyError(
                        "API response was empty or malformed.",
                        responseBody,
                        transcript,
                        communicationLogTitle,
                        diagnosticStage);
                }

                apiResponse.RawJson = responseBody;
                apiResponse.FullTranscript = transcript.ToString();
                LoggingService.AppendToLog(communicationLogTitle, apiResponse.FullTranscript);
                return apiResponse;
            }
            catch (JsonException ex)
            {
                return CreateResponseApplyError(
                    "API response JSON could not be parsed: " + ex.Message,
                    responseBody,
                    transcript,
                    communicationLogTitle,
                    diagnosticStage,
                    ex);
            }
        }

        private OpenAiApiResponse CreateResponseApplyError(
            string errorMessage,
            string responseBody,
            StringBuilder transcript,
            string communicationLogTitle,
            string diagnosticStage,
            Exception exception = null)
        {
            LogPromptExecutionFailure(
                diagnosticStage,
                errorMessage,
                exception,
                transcript == null ? null : transcript.ToString());
            var err = CreateErrorResponse(errorMessage, responseBody);
            err.FullTranscript = transcript == null ? null : transcript.ToString();
            LoggingService.AppendToLog(communicationLogTitle, err.FullTranscript);
            return err;
        }

        private static void LogPromptExecutionFailure(
            string stage,
            string details,
            Exception exception = null,
            string transcript = null)
        {
            var builder = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(details))
            {
                builder.AppendLine(details);
            }

            if (exception != null)
            {
                if (builder.Length > 0) builder.AppendLine();
                builder.AppendLine(exception.ToString());
            }

            if (!string.IsNullOrWhiteSpace(transcript))
            {
                if (builder.Length > 0) builder.AppendLine();
                builder.AppendLine("[Transcript]");
                builder.AppendLine(transcript);
            }

            LoggingService.AppendToLog(
                "Prompt execution failed - " + stage,
                builder.ToString().TrimEnd());
        }

        private string GetBaseUrlForLog()
        {
            return string.IsNullOrWhiteSpace(_settings.BaseUrl)
                ? "(empty Base URL)"
                : _settings.BaseUrl;
        }

        private static string FormatHttpStatus(HttpResponseMessage response)
        {
            if (response == null)
            {
                return "(no HTTP response)";
            }

            return (int)response.StatusCode + " " + response.ReasonPhrase;
        }

        private static string FormatHttpStatus(OpenAiHttpResult response)
        {
            if (response == null)
            {
                return "(no HTTP response)";
            }

            return (int)response.StatusCode + " " + response.ReasonPhrase;
        }
        private void DetectAndFixPseudoToolCall(OpenAiApiResponse apiResponse, IEnumerable<string> allowedTools)
        {
            if (apiResponse?.Choices == null || apiResponse.Choices.Count == 0) return;
            var msg = apiResponse.Choices[0].Message;
            if (msg == null || (msg.ToolCalls != null && msg.ToolCalls.Count > 0)) return;
            string content = msg.Content?.Trim();
            if (string.IsNullOrEmpty(content)) return;
            try
            {
                PseudoToolCallNormalizer.Apply(
                    msg, content, () => FilterActiveTools(allowedTools), StringComparison.CurrentCulture);
            }
            catch (Exception ex) { LoggingService.AppendToLog("DetectAndFixPseudoToolCall Error", ex.Message); }
        }
        private OpenAiApiResponse CreateErrorResponse(string errorMessage, string rawJson = null)
        {
            return new OpenAiApiResponse { Choices = new List<Choice> { new Choice { Message = new Message { Role = "system", Content = errorMessage }, FinishReason = "error" } }, RawJson = rawJson };
        }
        private List<object> BuildFilteredToolsPayload(IEnumerable<string> allowedTools)
        {
            var filteredTools = FilterActiveTools(allowedTools);
            if (!filteredTools.Any()) return null;
            return ToolDefinitionValidator.BuildFunctionPayloads(
                filteredTools,
                (tool, error) => LoggingService.AppendToLog(
                    "Invalid Tool Definition",
                    (tool?.Name ?? "(unnamed)") + ": " + error));
        }

        private List<ToolItem> FilterActiveTools(
            IEnumerable<string> allowedTools)
        {
            List<ToolItem> allTools =
                _loadTools() ?? new List<ToolItem>();
            var allowedNames = new HashSet<string>(
                allowedTools ?? Enumerable.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);
            return allTools
                .Where(tool =>
                    tool != null &&
                    tool.IsActive &&
                    (allowedNames.Count == 0 ||
                     allowedNames.Contains(tool.Name ?? string.Empty)))
                .ToList();
        }
    }
}
