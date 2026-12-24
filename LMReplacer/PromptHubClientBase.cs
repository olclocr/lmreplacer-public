using System;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Polly;
using Polly.Retry;

namespace LMReplacer
{
    public abstract class PromptHubClientBase
    {
        protected static readonly HttpClient Client = new HttpClient();
        protected readonly string BaseUrl;
        protected readonly AsyncRetryPolicy<HttpResponseMessage> RetryPolicy;

        protected PromptHubClientBase(string baseUrl)
        {
            BaseUrl = (baseUrl ?? string.Empty).TrimEnd('/');
            RetryPolicy = Policy
                .Handle<HttpRequestException>()
                .OrResult<HttpResponseMessage>(r => (int)r.StatusCode >= 500)
                .WaitAndRetryAsync(
                    2,
                    retryAttempt => TimeSpan.FromSeconds(Math.Pow(2, retryAttempt)),
                    (outcome, _) => outcome.Result?.Dispose());
        }

        protected bool CanUseHub()
        {
            return !string.IsNullOrWhiteSpace(BaseUrl);
        }

        protected PromptHubResult DisabledResult()
        {
            return PromptHubResults.Failure(
                PromptHubFailureKind.Disabled,
                "Prompt Hub URL is not configured.");
        }

        protected PromptHubResult InvalidRequestResult(string message)
        {
            return PromptHubResults.Failure(
                PromptHubFailureKind.InvalidRequest,
                message);
        }

        protected string BuildPromptByIdUrl(
            Guid promptId,
            string creatorId,
            string suffix = null)
        {
            return BuildPromptByIdUrl(
                promptId.ToString("D"),
                creatorId,
                suffix);
        }

        protected string BuildPromptByIdUrl(
            string promptId,
            string creatorId,
            string suffix = null)
        {
            string normalizedSuffix = string.IsNullOrWhiteSpace(suffix)
                ? string.Empty
                : "/" + suffix.TrimStart('/');
            return string.Format(
                "{0}/api/prompts/by-id/{1}{2}?creator_id={3}",
                BaseUrl,
                EscapeUrlComponent(promptId),
                normalizedSuffix,
                EscapeUrlComponent(creatorId));
        }

        protected static string AppendQueryParameter(
            string url,
            string name,
            string value)
        {
            char separator = url != null && url.Contains("?") ? '&' : '?';
            return string.Format(
                "{0}{1}{2}={3}",
                url ?? string.Empty,
                separator,
                EscapeUrlComponent(name),
                EscapeUrlComponent(value));
        }

        protected static string EscapeUrlComponent(string value)
        {
            return Uri.EscapeDataString(value ?? string.Empty);
        }

        protected async Task<PromptHubResult<string>> SendForTextAsync(
            string operationName,
            Func<CancellationToken, Task<HttpResponseMessage>> sendAsync,
            CancellationToken cancellationToken)
        {
            try
            {
                using (HttpResponseMessage response =
                    await RetryPolicy.ExecuteAsync(
                        async token => await sendAsync(token).ConfigureAwait(false),
                        cancellationToken).ConfigureAwait(false))
                {
                    if (response == null)
                    {
                        return PromptHubResults.Failure<string>(
                            PromptHubFailureKind.Transport,
                            "Prompt Hub returned no HTTP response.");
                    }

                    string responseBody = response.Content == null
                        ? string.Empty
                        : await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode)
                    {
                        string detail = ExtractResponseError(responseBody);
                        string message = string.Format(
                            "Prompt Hub {0} failed with HTTP {1} ({2}){3}",
                            operationName,
                            (int)response.StatusCode,
                            response.ReasonPhrase,
                            string.IsNullOrWhiteSpace(detail)
                                ? "."
                                : ": " + detail);
                        return PromptHubResults.Failure<string>(
                            PromptHubFailureKind.HttpStatus,
                            message,
                            response.StatusCode);
                    }

                    return PromptHubResults.Success(responseBody);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException ex)
            {
                return PromptHubResults.Failure<string>(
                    PromptHubFailureKind.Transport,
                    "Prompt Hub " + operationName + " timed out.",
                    null,
                    ex);
            }
            catch (HttpRequestException ex)
            {
                return PromptHubResults.Failure<string>(
                    PromptHubFailureKind.Transport,
                    "Prompt Hub " + operationName + " could not reach the server: " + ex.Message,
                    null,
                    ex);
            }
            catch (Exception ex)
            {
                return PromptHubResults.Failure<string>(
                    PromptHubFailureKind.Unexpected,
                    "Prompt Hub " + operationName + " failed unexpectedly: " + ex.Message,
                    null,
                    ex);
            }
        }

        protected StringContent CreateJsonContent(object payload, bool ignoreNulls = false)
        {
            var settings = ignoreNulls
                ? new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore }
                : null;

            string json = JsonConvert.SerializeObject(payload, settings);
            return new StringContent(json, Encoding.UTF8, "application/json");
        }

        private static string ExtractResponseError(string responseBody)
        {
            if (string.IsNullOrWhiteSpace(responseBody))
            {
                return string.Empty;
            }

            try
            {
                JObject payload = JObject.Parse(responseBody);
                string message =
                    (string)payload["detail"] ??
                    (string)payload["message"] ??
                    (string)payload["error"];
                if (!string.IsNullOrWhiteSpace(message))
                {
                    return Truncate(message.Trim(), 500);
                }
            }
            catch (JsonException)
            {
                return Truncate(responseBody.Trim(), 500);
            }

            return Truncate(responseBody.Trim(), 500);
        }

        private static string Truncate(string value, int maximumLength)
        {
            return value.Length <= maximumLength
                ? value
                : value.Substring(0, maximumLength) + "...";
        }
    }
}
