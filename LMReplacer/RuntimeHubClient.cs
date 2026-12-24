using System;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace LMReplacer
{
    public sealed class RuntimeHubClient : PromptHubClientBase
    {
        public sealed class LikeToggleState
        {
            public bool IsLiked { get; set; }
            public int LikeCount { get; set; }
        }

        public sealed class PromptLikeState
        {
            public bool IsLiked { get; set; }
            public int LikeCount { get; set; }
        }

        public RuntimeHubClient(string baseUrl) : base(baseUrl)
        {
        }

        public Task<PromptHubResult> RecordUsageAsync(
            Guid promptId,
            string creatorId,
            string userId)
        {
            return RecordUsageAsync(promptId, creatorId, userId, CancellationToken.None);
        }

        public void RecordUsageInBackground(
            Guid promptId,
            string creatorId,
            string userId,
            CancellationToken cancellationToken)
        {
            _ = RecordUsageAndLogAsync(
                promptId,
                creatorId,
                userId,
                cancellationToken);
        }

        public async Task<PromptHubResult> RecordUsageAsync(
            Guid promptId,
            string creatorId,
            string userId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!CanUseHub())
            {
                return DisabledResult();
            }

            if (promptId == Guid.Empty || string.IsNullOrWhiteSpace(creatorId))
            {
                return InvalidRequestResult(
                    "A prompt ID and creator ID are required to record usage.");
            }

            var payload = new
            {
                prompt_id = promptId.ToString(),
                creator_id = creatorId,
                user_id = userId
            };
            PromptHubResult<string> response = await SendForTextAsync(
                "usage request",
                token => Client.PostAsync(
                    $"{BaseUrl}/api/prompts/usage",
                    CreateJsonContent(payload),
                    token),
                cancellationToken).ConfigureAwait(false);
            return response.Success
                ? PromptHubResults.Success()
                : PromptHubResults.CopyFailure(response);
        }

        private async Task RecordUsageAndLogAsync(
            Guid promptId,
            string creatorId,
            string userId,
            CancellationToken cancellationToken)
        {
            try
            {
                PromptHubResult result = await RecordUsageAsync(
                    promptId,
                    creatorId,
                    userId,
                    cancellationToken).ConfigureAwait(false);
                if (!result.Success)
                {
                    LoggingService.AppendToLog(
                        "Prompt Hub Usage Recording Failed",
                        result.ToDiagnosticString());
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog(
                    "Prompt Hub Usage Recording Failed",
                    ex.ToString());
            }
        }

        public async Task<PromptHubResult<PromptLikeState>> GetLikeStateAsync(
            Guid promptId,
            string creatorId,
            string userId,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!CanUseHub())
            {
                return PromptHubResults.CopyFailure<PromptLikeState>(DisabledResult());
            }

            if (promptId == Guid.Empty ||
                string.IsNullOrWhiteSpace(creatorId) ||
                string.IsNullOrWhiteSpace(userId))
            {
                return PromptHubResults.CopyFailure<PromptLikeState>(
                    InvalidRequestResult(
                        "A prompt ID, creator ID, and user ID are required to load like state."));
            }

            string url = AppendQueryParameter(
                BuildPromptByIdUrl(promptId, creatorId, "like-state"),
                "user_id",
                userId);
            PromptHubResult<string> response = await SendForTextAsync(
                "like-state request",
                token => Client.GetAsync(url, token),
                cancellationToken).ConfigureAwait(false);
            if (!response.Success)
            {
                return PromptHubResults.CopyFailure<PromptLikeState>(response);
            }

            try
            {
                JObject data = JObject.Parse(response.Value);
                EnsureSuccessPayload(data, "like-state");
                if (data["is_liked"] == null ||
                    data["is_liked"].Type != JTokenType.Boolean ||
                    data["like_count"] == null ||
                    data["like_count"].Type != JTokenType.Integer)
                {
                    throw new JsonException(
                        "The like-state response is missing is_liked or like_count.");
                }

                return PromptHubResults.Success(
                    new PromptLikeState
                    {
                        IsLiked = (bool)data["is_liked"],
                        LikeCount = (int)data["like_count"]
                    });
            }
            catch (Exception ex)
            {
                return PromptHubResults.Failure<PromptLikeState>(
                    PromptHubFailureKind.InvalidPayload,
                    "Prompt Hub returned invalid like-state data: " + ex.Message,
                    null,
                    ex);
            }
        }

        public async Task<PromptHubResult<LikeToggleState>> SetLikeStateAsync(
            Guid promptId,
            string creatorId,
            string userId,
            bool isLiked,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!CanUseHub())
            {
                return PromptHubResults.CopyFailure<LikeToggleState>(DisabledResult());
            }

            if (promptId == Guid.Empty ||
                string.IsNullOrWhiteSpace(creatorId) ||
                string.IsNullOrWhiteSpace(userId))
            {
                return PromptHubResults.CopyFailure<LikeToggleState>(
                    InvalidRequestResult(
                        "A prompt ID, creator ID, and user ID are required to update like state."));
            }

            var payload = new
            {
                prompt_id = promptId.ToString(),
                creator_id = creatorId,
                user_id = userId,
                is_liked = isLiked
            };
            PromptHubResult<string> response = await SendForTextAsync(
                "like update request",
                token => Client.PostAsync(
                    $"{BaseUrl}/api/prompts/like",
                    CreateJsonContent(payload),
                    token),
                cancellationToken).ConfigureAwait(false);
            if (!response.Success)
            {
                return PromptHubResults.CopyFailure<LikeToggleState>(response);
            }

            try
            {
                JObject data = JObject.Parse(response.Value);
                EnsureSuccessPayload(data, "like update");
                string action = (string)data["action"];
                if (!string.Equals(action, "liked", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(action, "unliked", StringComparison.OrdinalIgnoreCase))
                {
                    throw new JsonException(
                        "The like update response has an invalid action.");
                }

                if (data["like_count"] == null ||
                    data["like_count"].Type != JTokenType.Integer)
                {
                    throw new JsonException(
                        "The like update response is missing like_count.");
                }

                return PromptHubResults.Success(
                    new LikeToggleState
                    {
                        IsLiked = string.Equals(
                            action,
                            "liked",
                            StringComparison.OrdinalIgnoreCase),
                        LikeCount = (int)data["like_count"]
                    });
            }
            catch (Exception ex)
            {
                return PromptHubResults.Failure<LikeToggleState>(
                    PromptHubFailureKind.InvalidPayload,
                    "Prompt Hub returned invalid like update data: " + ex.Message,
                    null,
                    ex);
            }
        }

        private static void EnsureSuccessPayload(JObject data, string operationName)
        {
            if (data == null ||
                !string.Equals(
                    (string)data["status"],
                    "success",
                    StringComparison.OrdinalIgnoreCase))
            {
                string message = data == null
                    ? "The response object is missing."
                    : (string)data["message"] ?? "The status is not success.";
                throw new JsonException(
                    "The " + operationName + " response is invalid: " + message);
            }
        }
    }
}
