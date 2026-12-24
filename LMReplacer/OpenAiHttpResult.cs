using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace LMReplacer
{
    internal sealed class OpenAiHttpResult
    {
        internal OpenAiHttpResult(HttpResponseMessage response, string body)
        {
            StatusCode = response.StatusCode;
            ReasonPhrase = response.ReasonPhrase;
            IsSuccessStatusCode = response.IsSuccessStatusCode;
            // Retain metadata so RetryAfter parsing stays at the retry decision boundary.
            Headers = response.Headers;
            Body = body;
        }

        internal HttpStatusCode StatusCode { get; }
        internal string ReasonPhrase { get; }
        internal bool IsSuccessStatusCode { get; }
        internal HttpResponseHeaders Headers { get; }
        internal string Body { get; }
    }
}
