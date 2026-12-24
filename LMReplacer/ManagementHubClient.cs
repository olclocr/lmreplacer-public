using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace LMReplacer
{
    public sealed class ManagementHubClient : PromptHubClientBase
    {
        public ManagementHubClient(string baseUrl) : base(baseUrl)
        {
        }

        public async Task<PromptHubResult> SharePromptAsync(
            PromptItem prompt,
            ServerSettings currentSettings,
            List<ToolItem> allTools = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!CanUseHub())
            {
                return DisabledResult();
            }

            if (prompt == null || currentSettings == null)
            {
                return InvalidRequestResult(
                    "A prompt and server settings are required to share a prompt.");
            }

            try
            {
                List<object> resolvedTools = null;
                if (!prompt.ToolNone && prompt.Tools != null && prompt.Tools.Count > 0)
                {
                    resolvedTools = new List<object>();
                    foreach (string toolName in prompt.Tools.Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        var resolvedTool = allTools?.FirstOrDefault(t => string.Equals(t.Name, toolName, StringComparison.OrdinalIgnoreCase));
                        ToolDefinitionValidationResult validation =
                            ToolDefinitionValidator.ValidateDefinition(
                                resolvedTool);
                        if (resolvedTool != null && validation.IsValid)
                        {
                            resolvedTools.Add(new
                            {
                                name = resolvedTool.Name,
                                description = resolvedTool.Description,
                                parameters_json = resolvedTool.ParametersJson,
                                script_body = resolvedTool.ScriptBody
                            });
                        }
                        else
                        {
                            if (resolvedTool != null)
                            {
                                LoggingService.AppendToLog(
                                    "Prompt Share Invalid Tool Definition",
                                    toolName + ": " +
                                    validation.ErrorMessage);
                            }

                            resolvedTools.Add(toolName);
                        }
                    }
                }

                var payload = PromptHubSharePayloadBuilder.Build(prompt, currentSettings, resolvedTools);

                PromptHubResult<string> response = await SendForTextAsync(
                    "share request",
                    token => Client.PostAsync(
                        $"{BaseUrl}/api/prompts",
                        CreateJsonContent(payload, ignoreNulls: true),
                        token),
                    cancellationToken).ConfigureAwait(false);
                return response.Success
                    ? PromptHubResults.Success()
                    : PromptHubResults.CopyFailure(response);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                return PromptHubResults.Failure(
                    PromptHubFailureKind.Unexpected,
                    "Unable to prepare the Prompt Hub share request: " + ex.Message,
                    null,
                    ex);
            }
        }

        public async Task<PromptHubResult> UnsharePromptAsync(
            string creatorId,
            Guid promptId,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!CanUseHub())
            {
                return DisabledResult();
            }

            if (promptId == Guid.Empty || string.IsNullOrWhiteSpace(creatorId))
            {
                return InvalidRequestResult(
                    "A creator ID and prompt ID are required to stop sharing a prompt.");
            }

            PromptHubResult<string> response = await SendForTextAsync(
                "unshare request",
                token => Client.DeleteAsync(
                    BuildPromptByIdUrl(promptId, creatorId),
                    token),
                cancellationToken).ConfigureAwait(false);
            return response.Success
                ? PromptHubResults.Success()
                : PromptHubResults.CopyFailure(response);
        }

        public async Task<PromptHubResult<string>> FetchPromptDataForImprovementAsync(
            CancellationToken cancellationToken = default(CancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!CanUseHub())
            {
                return PromptHubResults.CopyFailure<string>(DisabledResult());
            }

            PromptHubResult<string> response = await SendForTextAsync(
                "prompt export request",
                token => Client.GetAsync(
                    $"{BaseUrl}/api/prompts/export",
                    token),
                cancellationToken).ConfigureAwait(false);
            if (!response.Success)
            {
                return response;
            }

            try
            {
                return PromptHubResults.Success(
                    FormatPromptExport(JObject.Parse(response.Value)));
            }
            catch (Exception ex)
            {
                return PromptHubResults.Failure<string>(
                    PromptHubFailureKind.InvalidPayload,
                    "Prompt Hub returned invalid prompt export data: " + ex.Message,
                    null,
                    ex);
            }
        }

        public async Task<PromptHubResult<JObject>> FetchPromptByIdAsync(
            string creatorId,
            string promptId,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!CanUseHub())
            {
                return PromptHubResults.CopyFailure<JObject>(DisabledResult());
            }

            if (string.IsNullOrWhiteSpace(creatorId) ||
                string.IsNullOrWhiteSpace(promptId))
            {
                return PromptHubResults.CopyFailure<JObject>(
                    InvalidRequestResult(
                        "A creator ID and prompt ID are required to import a prompt."));
            }

            PromptHubResult<string> response = await SendForTextAsync(
                "prompt fetch request",
                token => Client.GetAsync(
                    BuildPromptByIdUrl(promptId, creatorId),
                    token),
                cancellationToken).ConfigureAwait(false);
            if (!response.Success)
            {
                return PromptHubResults.CopyFailure<JObject>(response);
            }

            try
            {
                return PromptHubResults.Success(JObject.Parse(response.Value));
            }
            catch (Exception ex)
            {
                return PromptHubResults.Failure<JObject>(
                    PromptHubFailureKind.InvalidPayload,
                    "Prompt Hub returned invalid prompt data: " + ex.Message,
                    null,
                    ex);
            }
        }

        private static string FormatPromptExport(JObject data)
        {
            if (data == null)
            {
                throw new JsonException("The response object is missing.");
            }

            JArray prompts = data["prompts"] as JArray;
            if (prompts == null)
            {
                throw new JsonException("The prompts array is missing.");
            }

            var sb = new StringBuilder();
            sb.AppendLine((string)data["explanation"] ?? string.Empty);
            sb.AppendLine(
                string.Format(
                    "\nTotal {0} prompts | Exported at: {1}\n",
                    (string)data["total_count"] ?? prompts.Count.ToString(),
                    (string)data["exported_at"] ?? "unknown"));

            int index = 0;
            foreach (JToken promptToken in prompts)
            {
                JObject prompt = promptToken as JObject;
                if (prompt == null)
                {
                    throw new JsonException("A prompt export entry is not an object.");
                }

                index++;
                sb.AppendLine(
                    string.Format(
                        "### Prompt #{0}: {1}",
                        index,
                        (string)prompt["title"] ?? "(untitled)"));
                sb.AppendLine(
                    string.Format(
                        "- Creator: {0}\n- Department: {1}\n- Usage: {2}\n- Likes: {3}",
                        (string)prompt["creator_id"] ?? string.Empty,
                        (string)prompt["department"] ?? string.Empty,
                        (string)prompt["usage_count"] ?? "0",
                        (string)prompt["like_count"] ?? "0"));
                sb.AppendLine(
                    string.Format(
                        "- Description: {0}\n- Prompt:\n```\n{1}\n```",
                        (string)prompt["description"] ?? "(none)",
                        (string)prompt["prompt_content"] ?? string.Empty));
                string systemPrompt = (string)prompt["system_prompt"];
                if (!string.IsNullOrEmpty(systemPrompt))
                {
                    sb.AppendLine("- System Prompt: " + systemPrompt);
                }

                sb.AppendLine();
            }

            return sb.ToString();
        }

        public async Task<bool> UpdateLastRunAsync(Guid promptId, string creatorId, string prompt, string systemPrompt)
        {
            PromptHubResult result = await UpdateLastRunResultAsync(
                promptId,
                creatorId,
                prompt,
                systemPrompt).ConfigureAwait(false);
            if (!result.Success)
            {
                LogFailure("Prompt Hub Last Run Update Failed", result);
                return false;
            }

            return true;
        }

        public async Task<PromptHubResult> UpdateLastRunResultAsync(
            Guid promptId,
            string creatorId,
            string prompt,
            string systemPrompt,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!CanUseHub())
            {
                return DisabledResult();
            }

            if (promptId == Guid.Empty || string.IsNullOrWhiteSpace(creatorId))
            {
                return InvalidRequestResult(
                    "A creator ID and prompt ID are required to update last-run data.");
            }

            var payload = new
            {
                prompt_content = prompt,
                system_prompt = systemPrompt
            };

            PromptHubResult<string> response = await SendForTextAsync(
                "last-run update request",
                token => Client.PutAsync(
                    BuildPromptByIdUrl(promptId, creatorId, "lastrun"),
                    CreateJsonContent(payload),
                    token),
                cancellationToken).ConfigureAwait(false);
            return response.Success
                ? PromptHubResults.Success()
                : PromptHubResults.CopyFailure(response);
        }

        private static void LogFailure(string title, PromptHubResult result)
        {
            if (result == null || result.Success)
            {
                return;
            }

            LoggingService.AppendToLog(title, result.ToDiagnosticString());
        }
    }
}
