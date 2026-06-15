using RevitSketchPoC.Core.Configuration;

namespace RevitSketchPoC.Core
{
    public static class LlmSettingsDisplay
    {
        public static string FormatProviderLine(PluginSettings settings)
        {
            var provider = string.IsNullOrWhiteSpace(settings.LlmProvider)
                ? "Ollama"
                : settings.LlmProvider.Trim();

            if (LlmProviderNames.IsOpenAi(provider))
            {
                var model = string.IsNullOrWhiteSpace(settings.OpenAiModel) ? "gpt-4o" : settings.OpenAiModel.Trim();
                return "LLM: OpenAI — " + model;
            }

            if (LlmProviderNames.IsNvidia(provider))
            {
                var model = string.IsNullOrWhiteSpace(settings.NvidiaModel)
                    ? "google/gemma-3n-e4b-it"
                    : settings.NvidiaModel.Trim();
                return "LLM: NVIDIA — " + model;
            }

            if (LlmProviderNames.IsGemini(provider))
            {
                var model = string.IsNullOrWhiteSpace(settings.GeminiModel)
                    ? "gemini-2.0-flash"
                    : settings.GeminiModel.Trim();
                return "LLM: Gemini — " + model;
            }

            var ollamaModel = string.IsNullOrWhiteSpace(settings.OllamaModel) ? "llava" : settings.OllamaModel.Trim();
            return "LLM: Ollama — " + ollamaModel + " @ " +
                   (string.IsNullOrWhiteSpace(settings.OllamaBaseUrl)
                       ? "http://localhost:11434"
                       : settings.OllamaBaseUrl.Trim());
        }
    }
}
