using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RevitSketchPoC.Chat.Contracts;
using RevitSketchPoC.Chat.Services;
using RevitSketchPoC.Core;
using RevitSketchPoC.Core.Configuration;
using RevitSketchPoC.PdfPlantaLlm.Configuration;
using RevitSketchPoC.PdfPlantaLlm.Contracts;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace RevitSketchPoC.PdfPlantaLlm.Services
{
    public sealed class PdfPlantaLlmStructureAnalysisService
    {
        public const string AnalysisFileName = "planta_pillar_tags.json";

        private readonly PluginSettings _settings;
        private readonly LlmChatService _chat;

        public PdfPlantaLlmStructureAnalysisService(PluginSettings settings)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _chat = new LlmChatService(settings);
        }

        public async Task<PdfPlantaPillarTagAnalysis> AnalyzeAsync(
            string outputRoot,
            CancellationToken cancellationToken = default,
            IProgress<string>? progress = null)
        {
            if (string.IsNullOrWhiteSpace(outputRoot) || !Directory.Exists(outputRoot))
            {
                throw new DirectoryNotFoundException("Pasta de output inválida: " + outputRoot);
            }

            ValidateZonePngs(outputRoot);

            var pythonOcr = PdfPlantaLlmPythonPaths.ResolveOcr(_settings);
            progress?.Report("A correr PaddleOCR (" + pythonOcr + ") e LLM em paralelo…");

            var ocrTask = Task.Run(() => PdfPlantaOcrService.RunOcr(outputRoot, pythonOcr), cancellationToken);
            var llmTask = CompleteTagSpecLlmAsync(outputRoot, cancellationToken);

            await Task.WhenAll(ocrTask, llmTask).ConfigureAwait(false);

            var ocrLines = ocrTask.Result;
            var assistantText = llmTask.Result;
            var tagSpec = PdfPlantaTagSpecParser.Parse(assistantText);

            progress?.Report("A normalizar texto OCR…");
            var normalized = PdfPlantaTagNormalizer.NormalizeLines(ocrLines, tagSpec);

            progress?.Report("A filtrar tags de pilares (regex LLM)…");
            var filtered = PdfPlantaTagFilterService.Filter(normalized, tagSpec);

            var analysis = new PdfPlantaPillarTagAnalysis
            {
                TagSpec = tagSpec,
                OcrLines = normalized,
                FilteredTags = filtered,
                OcrLineCount = ocrLines.Count,
                Notes = tagSpec.Notes,
                RawAssistantText = assistantText
            };

            SaveArtifacts(outputRoot, analysis, ocrLines);
            return analysis;
        }

        private async Task<string> CompleteTagSpecLlmAsync(
            string outputRoot,
            CancellationToken cancellationToken)
        {
            var plantaPath = PdfPlantaLlmArtifactLayout.GetPlantaPreviewPath(outputRoot);
            var descricaoPath = PdfPlantaLlmArtifactLayout.GetDescricaoPreviewPath(outputRoot);
            var plantaB64 = Convert.ToBase64String(File.ReadAllBytes(plantaPath));
            var descricaoB64 = Convert.ToBase64String(File.ReadAllBytes(descricaoPath));

            var provider = string.IsNullOrWhiteSpace(_settings.LlmProvider)
                ? "Ollama"
                : _settings.LlmProvider.Trim();

            if (LlmProviderNames.IsOpenAi(provider) || LlmProviderNames.IsNvidia(provider))
            {
                return await CompleteOpenAiVisionAsync(plantaB64, descricaoB64, provider, cancellationToken)
                    .ConfigureAwait(false);
            }

            var turns = BuildChatTurns(plantaB64, descricaoB64);
            return await _chat.CompleteAsync(
                    turns,
                    revitContextForSystem: null,
                    cancellationToken,
                    systemPromptOverride: PdfPlantaLlmPrompts.PillarTagSpecSystemPrompt)
                .ConfigureAwait(false);
        }

        private static List<ChatLlmTurn> BuildChatTurns(string plantaB64, string descricaoB64)
        {
            return new List<ChatLlmTurn>
            {
                new ChatLlmTurn
                {
                    IsUser = true,
                    Text = "Imagem 1 — PLANTA (labels de pilares visíveis).",
                    ImageBase64 = plantaB64,
                    ImageMimeType = "image/png"
                },
                new ChatLlmTurn
                {
                    IsUser = true,
                    Text = "Imagem 2 — DESCRIÇÃO (legendas e notas).",
                    ImageBase64 = descricaoB64,
                    ImageMimeType = "image/png"
                },
                new ChatLlmTurn
                {
                    IsUser = true,
                    Text = "Define o padrão de tags de pilares (pillar_tag) para filtrar resultados OCR."
                }
            };
        }

        private Task<string> CompleteOpenAiVisionAsync(
            string plantaB64,
            string descricaoB64,
            string provider,
            CancellationToken cancellationToken)
        {
            const string openAiDefault = "https://api.openai.com/v1/chat/completions";
            const string nvidiaDefault = "https://integrate.api.nvidia.com/v1/chat/completions";
            var useOpenAi = LlmProviderNames.IsOpenAi(provider);
            var apiKey = useOpenAi ? _settings.OpenAiApiKey : _settings.NvidiaApiKey;
            var url = OpenAiCompatibleHttpChat.NormalizeChatCompletionsUrl(
                useOpenAi ? _settings.OpenAiChatCompletionsUrl : _settings.NvidiaChatCompletionsUrl,
                useOpenAi ? openAiDefault : nvidiaDefault);
            var model = useOpenAi
                ? (string.IsNullOrWhiteSpace(_settings.OpenAiModel) ? "gpt-4o" : _settings.OpenAiModel.Trim())
                : (string.IsNullOrWhiteSpace(_settings.NvidiaModel)
                    ? "google/gemma-3n-e4b-it"
                    : _settings.NvidiaModel.Trim());
            var label = useOpenAi ? "OpenAI" : "NVIDIA";

            var messages = new List<object>
            {
                new { role = "system", content = PdfPlantaLlmPrompts.PillarTagSpecSystemPrompt },
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new { type = "text", text = "Imagem 1 — PLANTA." },
                        new { type = "image_url", image_url = new { url = "data:image/png;base64," + plantaB64, detail = "high" } },
                        new { type = "text", text = "Imagem 2 — DESCRIÇÃO." },
                        new { type = "image_url", image_url = new { url = "data:image/png;base64," + descricaoB64, detail = "low" } },
                        new { type = "text", text = "Devolve pillar_tag (regex + exclusões) para filtrar OCR." }
                    }
                }
            };

            return OpenAiCompatibleHttpChat.CompleteAsync(
                apiKey,
                url,
                model,
                messages,
                cancellationToken,
                label,
                OpenAiCompletionOptions.ForVisionAnalysis);
        }

        private static void ValidateZonePngs(string outputRoot)
        {
            var plantaPath = PdfPlantaLlmArtifactLayout.GetPlantaPreviewPath(outputRoot);
            var descricaoPath = PdfPlantaLlmArtifactLayout.GetDescricaoPreviewPath(outputRoot);
            if (!File.Exists(plantaPath))
            {
                throw new FileNotFoundException("PNG da planta em falta.", plantaPath);
            }

            if (!File.Exists(descricaoPath))
            {
                throw new FileNotFoundException("PNG da descrição em falta.", descricaoPath);
            }
        }

        public static string FormatSummary(PdfPlantaPillarTagAnalysis analysis)
        {
            var spec = analysis.TagSpec;
            var lines = new List<string>
            {
                "=== Tags de pilares (OCR → LLM → filtrar) ===",
                "Linhas OCR: " + analysis.OcrLineCount,
                "Tags filtradas: " + analysis.FilteredTags.Count,
                "",
                "Padrão LLM:",
                "  prefix: " + spec.Prefix,
                "  regex: " + spec.RegexPattern
            };

            if (spec.Examples.Count > 0)
            {
                lines.Add("  exemplos: " + string.Join(", ", spec.Examples.Take(6)));
            }

            if (analysis.FilteredTags.Count > 0)
            {
                lines.Add("");
                lines.Add("Pilares detectados:");
                var names = analysis.FilteredTags.Select(t => t.Id).ToList();
                lines.Add("  • " + string.Join(", ", names.Take(40)));
                if (names.Count > 40)
                {
                    lines.Add("  … +" + (names.Count - 40) + " mais");
                }
            }

            if (!string.IsNullOrWhiteSpace(analysis.Notes))
            {
                lines.Add("");
                lines.Add("Notas LLM: " + analysis.Notes.Trim());
            }

            lines.Add("");
            lines.Add("Artefactos: planta_ocr_raw.json, planta_pillar_tag_spec.json, planta_pillar_tags.json");

            return string.Join(Environment.NewLine, lines);
        }

        private static void SaveArtifacts(
            string outputRoot,
            PdfPlantaPillarTagAnalysis analysis,
            IReadOnlyList<PdfPlantaOcrLine> rawOcrLines)
        {
            var specDto = new
            {
                schema = "pdf_planta_llm.pillar_tag_spec.v1",
                generated_at_utc = DateTime.UtcNow.ToString("o"),
                pillar_tag = new
                {
                    prefix = analysis.TagSpec.Prefix,
                    regex = analysis.TagSpec.RegexPattern,
                    digit_count = analysis.TagSpec.DigitCount,
                    uppercase = analysis.TagSpec.Uppercase,
                    strip_spaces = analysis.TagSpec.StripSpaces,
                    ocr_substitutions = analysis.TagSpec.OcrSubstitutions.ToDictionary(s => s.From, s => s.To),
                    exclude_contains = analysis.TagSpec.ExcludeContains,
                    examples = analysis.TagSpec.Examples
                },
                notes = analysis.Notes
            };
            File.WriteAllText(
                Path.Combine(outputRoot, PdfPlantaLlmArtifactLayout.TagSpecFileName),
                JsonConvert.SerializeObject(specDto, Formatting.Indented));

            var normalizedDto = new
            {
                schema = "pdf_planta_llm.ocr_normalized.v1",
                generated_at_utc = DateTime.UtcNow.ToString("o"),
                line_count = analysis.OcrLines.Count,
                lines = analysis.OcrLines.Select(l => new
                {
                    text = l.Text,
                    normalized = l.NormalizedText,
                    confidence = l.Confidence,
                    bbox_norm = l.BboxNorm,
                    center_norm = l.CenterNorm
                })
            };
            File.WriteAllText(
                Path.Combine(outputRoot, PdfPlantaLlmArtifactLayout.OcrNormalizedFileName),
                JsonConvert.SerializeObject(normalizedDto, Formatting.Indented));

            var tagsDto = new
            {
                schema = "pdf_planta_llm.pillar_tags.v1",
                generated_at_utc = DateTime.UtcNow.ToString("o"),
                ocr_line_count = rawOcrLines.Count,
                filtered_count = analysis.FilteredTags.Count,
                regex = analysis.TagSpec.RegexPattern,
                pilares = analysis.FilteredTags.Select(t => new
                {
                    id = t.Id,
                    raw_text = t.RawText,
                    confidence = t.Confidence,
                    bbox_norm = t.BboxNorm,
                    center_norm = t.CenterNorm
                }),
                notes = analysis.Notes
            };
            File.WriteAllText(
                Path.Combine(outputRoot, AnalysisFileName),
                JsonConvert.SerializeObject(tagsDto, Formatting.Indented));
        }
    }
}
