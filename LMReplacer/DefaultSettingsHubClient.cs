using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace LMReplacer
{
    internal sealed class DefaultSettingsHubClient
    {
        private static readonly HttpClient Client = new HttpClient();

        public async Task<DefaultSettingsBundle> FetchDefaultsAsync(string hubUrl, TimeSpan timeout)
        {
            string baseUrl = (hubUrl ?? string.Empty).Trim().TrimEnd('/');
            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                return null;
            }

            using (var cts = new CancellationTokenSource())
            {
                if (timeout > TimeSpan.Zero)
                {
                    cts.CancelAfter(timeout);
                }

                using (var response = await Client.GetAsync(baseUrl + "/api/defaults", cts.Token).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                        throw new InvalidOperationException(
                            "WebHub default settings request failed with HTTP " +
                            (int)response.StatusCode +
                            " " +
                            response.ReasonPhrase +
                            FormatResponseBody(body));
                    }

                    string json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    return JsonConvert.DeserializeObject<DefaultSettingsBundle>(json);
                }
            }
        }

        private static string FormatResponseBody(string body)
        {
            if (string.IsNullOrWhiteSpace(body))
            {
                return string.Empty;
            }

            string trimmed = body.Trim();
            if (trimmed.Length > 300)
            {
                trimmed = trimmed.Substring(0, 300) + "...";
            }

            return ": " + trimmed;
        }
    }
}
