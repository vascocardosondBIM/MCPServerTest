using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace RevitSketchPoC.Core
{
    /// <summary>POST to OpenAI-compatible <c>/v1/chat/completions</c> (OpenAI, NVIDIA NIM, Azure OpenAI, etc.).</summary>
    public static class OpenAiCompatibleHttpChat
    {
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromMinutes(8) };

        private static readonly int[] RetryDelaysSeconds = { 5, 15, 30 };

        public static string NormalizeChatCompletionsUrl(string? url, string defaultUrl)
        {
            var u = string.IsNullOrWhiteSpace(url) ? defaultUrl : url.Trim();
            if (!u.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !u.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                u = "https://" + u;
            }

            return u;
        }

        public static Task<string> CompleteAsync(
            string apiKey,
            string chatCompletionsUrl,
            string model,
            IReadOnlyList<object> messages,
            CancellationToken cancellationToken = default,
            string apiErrorLabel = "API",
            OpenAiCompletionOptions? options = null)
        {
            options ??= OpenAiCompletionOptions.Default;
            return CompleteAsync(
                apiKey,
                chatCompletionsUrl,
                model,
                messages,
                options.MaxTokens,
                options.RetryOnRateLimit,
                options.MaxRetries,
                cancellationToken,
                apiErrorLabel);
        }

        public static async Task<string> CompleteAsync(
            string apiKey,
            string chatCompletionsUrl,
            string model,
            IReadOnlyList<object> messages,
            int maxTokens,
            bool retryOnRateLimit,
            int maxRetries,
            CancellationToken cancellationToken = default,
            string apiErrorLabel = "API")
        {
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                throw new InvalidOperationException(apiErrorLabel + " API key is empty. Set it in pluginsettings.json.");
            }

            if (messages == null || messages.Count == 0)
            {
                throw new InvalidOperationException("No messages to send to " + apiErrorLabel + ".");
            }

            var body = new
            {
                model,
                messages,
                stream = false,
                max_tokens = maxTokens,
                temperature = 0.2,
                top_p = 0.7
            };

            var json = JsonConvert.SerializeObject(body);
            var attempts = Math.Max(0, maxRetries) + 1;

            for (var attempt = 0; attempt < attempts; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                using (var req = new HttpRequestMessage(HttpMethod.Post, chatCompletionsUrl))
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
                    req.Headers.Accept.ParseAdd("application/json");
                    req.Content = new StringContent(json, Encoding.UTF8, "application/json");

                    var response = await Http.SendAsync(req, cancellationToken).ConfigureAwait(false);
                    var payload = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

                    if (response.IsSuccessStatusCode)
                    {
                        return OpenAiChatCompletionParser.ExtractAssistantContent(payload);
                    }

                    var status = (int)response.StatusCode;
                    var shouldRetry = retryOnRateLimit &&
                                      attempt < attempts - 1 &&
                                      (status == 429 || status == 503);

                    if (shouldRetry)
                    {
                        var delayIndex = Math.Min(attempt, RetryDelaysSeconds.Length - 1);
                        await Task.Delay(TimeSpan.FromSeconds(RetryDelaysSeconds[delayIndex]), cancellationToken)
                            .ConfigureAwait(false);
                        continue;
                    }

                    var summary = OpenAiApiErrorFormatter.FormatHttpFailure(status, payload, apiErrorLabel);
                    throw new InvalidOperationException(
                        OpenAiApiErrorFormatter.AppendPayloadHint(
                            summary + Environment.NewLine + "URL: " + chatCompletionsUrl,
                            payload));
                }
            }

            throw new InvalidOperationException(apiErrorLabel + ": pedido falhou após várias tentativas.");
        }
    }
}
