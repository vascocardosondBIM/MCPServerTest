using System;

namespace RevitSketchPoC.Core
{
    public static class LlmProviderNames
    {
        public const string SupportedList =
            "\"Ollama\", \"Gemini\", \"Nvidia\", or \"OpenAI\" (aliases: OpenAi, GPT, ChatGPT, GPT4o).";

        public static bool IsOpenAi(string provider)
        {
            return string.Equals(provider, "OpenAI", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(provider, "OpenAi", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(provider, "GPT", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(provider, "ChatGPT", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(provider, "GPT4o", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(provider, "GPT-4o", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsNvidia(string provider) =>
            string.Equals(provider, "Nvidia", StringComparison.OrdinalIgnoreCase);

        public static bool IsGemini(string provider) =>
            string.Equals(provider, "Gemini", StringComparison.OrdinalIgnoreCase);

        public static bool IsOllama(string provider) =>
            string.Equals(provider, "Ollama", StringComparison.OrdinalIgnoreCase);
    }
}
