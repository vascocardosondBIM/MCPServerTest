namespace RevitSketchPoC.Core
{
    public sealed class OpenAiCompletionOptions
    {
        public int MaxTokens { get; set; } = 8192;

        /// <summary>Retry on HTTP 429 / 503 with backoff (OpenAI rate limits).</summary>
        public bool RetryOnRateLimit { get; set; } = true;

        public int MaxRetries { get; set; } = 3;

        public static OpenAiCompletionOptions Default { get; } = new OpenAiCompletionOptions();

        public static OpenAiCompletionOptions ForVisionAnalysis { get; } = new OpenAiCompletionOptions
        {
            MaxTokens = 4096,
            RetryOnRateLimit = true,
            MaxRetries = 3
        };
    }
}
