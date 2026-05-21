using Newtonsoft.Json.Linq;
using RevitSketchPoC.PdfExtract.Configuration;
using RevitSketchPoC.PdfExtract.Contracts;
using RevitSketchPoC.PdfExtract.Services.Pdf;
using RevitSketchPoC.Phase1_VectorExtraction.Utils;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace RevitSketchPoC.PdfExtract.Services
{
    public static class PdfPlantaCountService
    {
        private const int TimeoutMs = 10 * 60 * 1000;

        public static PdfPlantaCountsDocument Run(string outputRoot)
        {
            if (string.IsNullOrWhiteSpace(outputRoot) || !Directory.Exists(outputRoot))
            {
                throw new DirectoryNotFoundException("Output root inválido: " + outputRoot);
            }

            var session = PdfExtractPreviewService.ReadSession(outputRoot);
            var pdfPath = session["source_pdf"]?.ToString();
            if (string.IsNullOrWhiteSpace(pdfPath) || !File.Exists(pdfPath))
            {
                throw new FileNotFoundException(
                    "source_pdf em session.json inválido ou em falta.",
                    pdfPath ?? string.Empty);
            }

            var zonesPath = Path.Combine(outputRoot, PdfExtractArtifactLayout.ZonesIndexFileName);
            if (!File.Exists(zonesPath))
            {
                throw new FileNotFoundException(
                    "Exporta as zonas (planta + descrição) antes de contar elementos.",
                    zonesPath);
            }

            var workDir = Path.Combine(Path.GetTempPath(), "RevitSketchPoC", "pdf_extract", "scripts");
            var scriptPath = PdfPlantaCountScriptProvider.EnsureScriptOnDisk(workDir);
            var args =
                "\"" + scriptPath + "\" " +
                "\"" + pdfPath + "\" " +
                "\"" + outputRoot + "\"";

            PythonProcessRunner.RunReturningStdout(args, TimeoutMs, "Falha na contagem vectorial da planta (PyMuPDF).");

            var countsPath = Path.Combine(
                outputRoot,
                PdfExtractArtifactLayout.ZonesRootDir,
                PdfExtractArtifactLayout.ZonePlantaId,
                PdfExtractArtifactLayout.PlantaElementCountsFileName);

            if (!File.Exists(countsPath))
            {
                throw new FileNotFoundException("planta_element_counts.json não foi criado.", countsPath);
            }

            var countsDoc = LoadFromFile(countsPath);
            countsDoc.TierProfile = PdfTierClassifierService.ClassifyAndSave(outputRoot, countsDoc);
            return countsDoc;
        }

        public static PdfPlantaCountsDocument? TryLoadFromOutputRoot(string outputRoot)
        {
            var countsPath = Path.Combine(
                outputRoot,
                PdfExtractArtifactLayout.ZonesRootDir,
                PdfExtractArtifactLayout.ZonePlantaId,
                PdfExtractArtifactLayout.PlantaElementCountsFileName);
            if (!File.Exists(countsPath))
            {
                return null;
            }

            try
            {
                return LoadFromFile(countsPath);
            }
            catch
            {
                return null;
            }
        }

        public static string FormatAsText(PdfPlantaCountsDocument doc)
        {
            var c = doc.Counts;
            var colors = doc.Colors;
            var sb = new StringBuilder();
            sb.AppendLine("═══ Zona Planta — contagens (classificação PDF) ═══");
            sb.AppendLine();
            sb.AppendLine("Geometria:");
            sb.AppendLine("  Linhas: " + c.Lines);
            sb.AppendLine("  Polilinhas: " + c.Polylines);
            sb.AppendLine("  Bézier: " + c.Beziers);
            sb.AppendLine("  Retângulos: " + c.Rectangles);
            sb.AppendLine("  Quads: " + c.Quads);
            sb.AppendLine("  Hatches: " + c.Hatches);
            sb.AppendLine("  Outros ops: " + c.OtherPathCommands);
            sb.AppendLine("  Subtotal geometria: " + c.GeometryTotal);
            sb.AppendLine();
            sb.AppendLine("Texto:");
            sb.AppendLine("  Words: " + c.Words);
            sb.AppendLine("  Blocos: " + c.TextBlocks);
            sb.AppendLine("  Spans: " + c.TextSpans);
            sb.AppendLine("  Subtotal texto: " + c.TextTotal);
            sb.AppendLine();
            sb.AppendLine("Total na planta: " + c.GrandTotal);
            sb.AppendLine();
            AppendColors(sb, colors);
            sb.AppendLine();
            sb.Append("(Sem detalhe por entidade — só totais para classificar o tipo de PDF.)");

            if (doc.TierProfile != null)
            {
                sb.AppendLine().AppendLine();
                sb.Append(PdfTierClassifierService.FormatTierBlock(doc.TierProfile));
            }

            return sb.ToString().TrimEnd();
        }

        private static void AppendColors(StringBuilder sb, PdfPlantaColorStatistics colors)
        {
            sb.AppendLine("Cores (geometria na planta):");
            sb.Append("  Distintas (traço): ").AppendLine(colors.DistinctStroke.ToString());
            sb.Append("  Distintas (preenchimento): ").AppendLine(colors.DistinctFill.ToString());
            sb.Append("  Distintas (união): ").AppendLine(colors.DistinctCombined.ToString());
            AppendColorList(sb, colors.TopStroke, "traço");
            AppendColorList(sb, colors.TopFill, "preenchimento");
        }

        private static void AppendColorList(StringBuilder sb, List<PdfPlantaColorUsage> list, string kind)
        {
            if (list.Count == 0)
            {
                return;
            }

            sb.Append("  Top ").Append(kind).AppendLine(":");
            foreach (var u in list)
            {
                sb.Append("    ").Append(u.Hex).Append(": ").Append(u.EntityCount).AppendLine(" entidades");
            }
        }

        private static PdfPlantaCountsDocument LoadFromFile(string countsPath)
        {
            var root = JObject.Parse(File.ReadAllText(countsPath));
            var counts = root["counts"] as JObject ?? new JObject();
            var colors = root["colors"] as JObject ?? new JObject();

            return new PdfPlantaCountsDocument
            {
                CountsJsonPath = countsPath,
                Counts = new PdfPlantaElementCounts
                {
                    Lines = counts["lines"]?.Value<int>() ?? 0,
                    Polylines = counts["polylines"]?.Value<int>() ?? 0,
                    Beziers = counts["beziers"]?.Value<int>() ?? 0,
                    Rectangles = counts["rectangles"]?.Value<int>() ?? 0,
                    Quads = counts["quads"]?.Value<int>() ?? 0,
                    Hatches = counts["hatches"]?.Value<int>() ?? 0,
                    OtherPathCommands = counts["other_path_commands"]?.Value<int>() ?? 0,
                    Words = counts["words"]?.Value<int>() ?? 0,
                    TextBlocks = counts["text_blocks"]?.Value<int>() ?? 0,
                    TextSpans = counts["text_spans"]?.Value<int>() ?? 0
                },
                Colors = new PdfPlantaColorStatistics
                {
                    DistinctStroke = colors["distinct_stroke"]?.Value<int>() ?? 0,
                    DistinctFill = colors["distinct_fill"]?.Value<int>() ?? 0,
                    DistinctCombined = colors["distinct_combined"]?.Value<int>() ?? 0,
                    TopStroke = ParseColorList(colors["top_stroke"]),
                    TopFill = ParseColorList(colors["top_fill"])
                }
            };
        }

        private static List<PdfPlantaColorUsage> ParseColorList(JToken? token)
        {
            if (token is not JArray arr)
            {
                return new List<PdfPlantaColorUsage>();
            }

            return arr
                .OfType<JObject>()
                .Select(o => new PdfPlantaColorUsage
                {
                    Hex = o["hex"]?.ToString() ?? string.Empty,
                    EntityCount = o["entity_count"]?.Value<int>() ?? 0
                })
                .Where(u => !string.IsNullOrWhiteSpace(u.Hex))
                .ToList();
        }
    }
}
