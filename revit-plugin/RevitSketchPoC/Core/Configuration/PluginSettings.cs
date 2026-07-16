using System.IO;
using Newtonsoft.Json;

namespace RevitSketchPoC.Core.Configuration
{
    public sealed class PluginSettings
    {
        public int TcpPort { get; set; } = 8081;

        /// <summary><c>Ollama</c>, <c>Gemini</c>, <c>Nvidia</c>, ou <c>OpenAI</c> (api.openai.com, ex. gpt-4o).</summary>
        public string LlmProvider { get; set; } = "Ollama";

        public string OllamaBaseUrl { get; set; } = "http://localhost:11434";
        public string OllamaModel { get; set; } = "llava";

        public string GeminiApiKey { get; set; } = string.Empty;
        public string GeminiModel { get; set; } = "gemini-2.0-flash";

        /// <summary>Bearer token (ex. <c>nvapi-...</c>). Não commits este valor.</summary>
        public string NvidiaApiKey { get; set; } = string.Empty;

        /// <summary>Model id on NVIDIA API (ex. <c>google/gemma-3n-e4b-it</c>).</summary>
        public string NvidiaModel { get; set; } = "google/gemma-3n-e4b-it";

        /// <summary>Full chat-completions URL; vazio = <c>https://integrate.api.nvidia.com/v1/chat/completions</c>.</summary>
        public string NvidiaChatCompletionsUrl { get; set; } = string.Empty;

        /// <summary>OpenAI API key (sk-…). Não commits este valor.</summary>
        public string OpenAiApiKey { get; set; } = string.Empty;

        /// <summary>OpenAI model id (ex. <c>gpt-4o</c>, <c>gpt-4o-mini</c>).</summary>
        public string OpenAiModel { get; set; } = "gpt-4o";

        /// <summary>OpenAI chat-completions URL; vazio = <c>https://api.openai.com/v1/chat/completions</c>.</summary>
        public string OpenAiChatCompletionsUrl { get; set; } = string.Empty;

        public double DefaultWallHeightMeters { get; set; } = 3.0;

        /// <summary>Default railing type display name when <c>create_guardrail</c> omits <c>railingTypeName</c> (must still resolve uniquely in the project).</summary>
        public string DefaultRailingTypeName { get; set; } = string.Empty;

        /// <summary>Default vertical drop (m) for false ceilings when JSON omits <c>falseCeilingDropMeters</c>.</summary>
        public double DefaultFalseCeilingDropMeters { get; set; } = 0.30;

        /// <summary>
        /// Caminho para python.exe (ex. Python 3.11). Vazio = <c>python</c> no PATH (pode ser 3.14 sem paddlepaddle).
        /// </summary>
        public string PythonExecutablePath { get; set; } = string.Empty;

        /// <summary>
        /// Opcional: Python só para PaddleOCR. Se vazio, usa <see cref="PythonExecutablePath"/>.
        /// </summary>
        public string PythonOcrExecutablePath { get; set; } = string.Empty;

        /// <summary>Tipo de coluna por defeito (legado — use DefaultStructuralColumnFamilyName).</summary>
        public string DefaultStructuralColumnTypeName { get; set; } = string.Empty;

        /// <summary>Família de coluna rectangular por defeito no import JSON pilares.</summary>
        public string DefaultStructuralColumnFamilyName { get; set; } = string.Empty;

        /// <summary>Tipo circular por defeito (legado — use DefaultCircularColumnFamilyName).</summary>
        public string DefaultCircularColumnTypeName { get; set; } = string.Empty;

        /// <summary>Família de coluna circular por defeito no import JSON pilares.</summary>
        public string DefaultCircularColumnFamilyName { get; set; } = string.Empty;

        /// <summary>Família de coluna para formas especiais (shape=special) no import JSON pilares.</summary>
        public string DefaultSpecialColumnFamilyName { get; set; } = string.Empty;

        /// <summary>Escala por defeito: metros por pixel na planta raster (import JSON pilares).</summary>
        public double StructuralImportMetersPerPixel { get; set; } = 0.01;

        /// <summary>Escala PDF por defeito (1:N) quando o JSON só traz DPI.</summary>
        public int StructuralImportScaleDenominator { get; set; } = 100;

        /// <summary>Confiança mínima ao importar pilares do JSON.</summary>
        public double StructuralImportMinConfidence { get; set; } = 0.5;
    }

    public static class PluginSettingsLoader
    {
        public static PluginSettings Load(string assemblyDirectory)
        {
            var filePath = Path.Combine(assemblyDirectory, "pluginsettings.json");
            if (!File.Exists(filePath))
            {
                return new PluginSettings();
            }

            var json = File.ReadAllText(filePath);
            var settings = JsonConvert.DeserializeObject<PluginSettings>(json);
            return settings ?? new PluginSettings();
        }
    }
}
