using Newtonsoft.Json.Linq;
using RevitSketchPoC.PdfExtract.Configuration;
using RevitSketchPoC.PdfExtract.Contracts;
using RevitSketchPoC.PdfExtract.Services.Pdf;
using RevitSketchPoC.Phase1_VectorExtraction.Utils;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace RevitSketchPoC.PdfExtract.Services
{
    public static class PdfPlantaCountService
    {

        public static PdfPlantaCountsDocument Run(
            string outputRoot,
            PdfPlantaCountRunMode runMode = PdfPlantaCountRunMode.Full)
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
                "\"" + outputRoot + "\" " +
                "\"" + ToScriptRunMode(runMode) + "\"";

            var pythonSw = Stopwatch.StartNew();
            PythonProcessRunner.RunReturningStdout(
                args,
                PdfExtractPythonTimeouts.PlantaCountsMs,
                "Falha na contagem vectorial da planta (PyMuPDF).");
            pythonSw.Stop();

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
            countsDoc.Timing.HostSteps.Add(new PdfPlantaTimingStep
            {
                Id = "python_script_total",
                Label = "Script Python (total, inclui passos abaixo)",
                Ms = pythonSw.Elapsed.TotalMilliseconds
            });

            var tierSw = Stopwatch.StartNew();
            countsDoc.TierProfile = PdfTierClassifierService.ClassifyAndSave(outputRoot, countsDoc);
            tierSw.Stop();
            countsDoc.Timing.HostSteps.Add(new PdfPlantaTimingStep
            {
                Id = "tier_classify",
                Label = "Classificação Tipo 1–7 (C#)",
                Ms = tierSw.Elapsed.TotalMilliseconds
            });

            return countsDoc;
        }

        private static string ToScriptRunMode(PdfPlantaCountRunMode runMode)
        {
            return runMode switch
            {
                PdfPlantaCountRunMode.ExportVectorHybridV4 => "vector_hybrid_v4",
                PdfPlantaCountRunMode.ExportVectorColors => "vector",
                PdfPlantaCountRunMode.ExportPixelColors => "pixels",
                PdfPlantaCountRunMode.CountsOnly => "counts_only",
                _ => "full"
            };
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
            AppendPixelColors(sb, doc.PixelColors);
            AppendColorAssessment(sb, doc.ColorAssessment);
            AppendColorsExport(sb, doc.ColorsExport, doc.CountsJsonPath);
            AppendTopology(sb, doc.Topology);
            sb.AppendLine();
            sb.Append("(Sem detalhe por entidade — só totais para classificar o tipo de PDF.)");

            if (doc.TierProfile != null)
            {
                sb.AppendLine().AppendLine();
                sb.Append(PdfTierClassifierService.FormatTierBlock(doc.TierProfile));
            }

            AppendTiming(sb, doc.Timing);

            return sb.ToString().TrimEnd();
        }

        public static string FormatTimingBlock(PdfPlantaTimingReport? timing)
        {
            var sb = new StringBuilder();
            AppendTiming(sb, timing);
            return sb.ToString().TrimEnd();
        }

        private static void AppendTiming(StringBuilder sb, PdfPlantaTimingReport? timing)
        {
            if (timing == null || (timing.Steps.Count == 0 && timing.HostSteps.Count == 0))
            {
                return;
            }

            var allSteps = timing.Steps.Concat(timing.HostSteps).ToList();
            var grandTotal = timing.TotalMs > 0
                ? timing.TotalMs
                : allSteps.Sum(s => s.Ms);

            sb.AppendLine();
            sb.AppendLine("─── Tempos (diagnóstico) ───");
            if (grandTotal > 0)
            {
                sb.Append("Total Python: ")
                    .Append(FormatDuration(timing.TotalMs))
                    .AppendLine();
            }

            if (timing.Steps.Count > 0)
            {
                sb.AppendLine("Passos (script):");
                AppendTimingSteps(sb, timing.Steps, grandTotal > 0 ? timing.TotalMs : allSteps.Sum(s => s.Ms));
            }

            if (timing.HostSteps.Count > 0)
            {
                sb.AppendLine("Passos (Revit / host):");
                foreach (var step in timing.HostSteps)
                {
                    sb.Append("  ")
                        .Append(FormatDuration(step.Ms))
                        .Append("  ")
                        .AppendLine(step.Label);
                }
            }

            if (!string.IsNullOrWhiteSpace(timing.SlowestStepId) && timing.Steps.Count > 0)
            {
                var slow = timing.Steps.FirstOrDefault(s => s.Id == timing.SlowestStepId);
                if (slow != null)
                {
                    sb.Append("Mais lento: ")
                        .Append(slow.Label)
                        .Append(" (")
                        .Append(FormatDuration(slow.Ms))
                        .AppendLine(")");
                }
            }
        }

        private static void AppendTimingSteps(StringBuilder sb, List<PdfPlantaTimingStep> steps, double baseTotalMs)
        {
            foreach (var step in steps.OrderByDescending(s => s.Ms))
            {
                var pct = baseTotalMs > 0 ? (step.Ms / baseTotalMs * 100.0) : 0;
                sb.Append("  ")
                    .Append(FormatDuration(step.Ms))
                    .Append(" (")
                    .Append(pct.ToString("F0", CultureInfo.InvariantCulture))
                    .Append("%)  ")
                    .AppendLine(step.Label);
            }
        }

        private static string FormatDuration(double ms)
        {
            if (ms >= 60000)
            {
                return (ms / 60000.0).ToString("F1", CultureInfo.InvariantCulture) + " min";
            }

            if (ms >= 1000)
            {
                return (ms / 1000.0).ToString("F1", CultureInfo.InvariantCulture) + " s";
            }

            return ms.ToString("F0", CultureInfo.InvariantCulture) + " ms";
        }

        private static void AppendColors(StringBuilder sb, PdfPlantaColorStatistics colors)
        {
            sb.AppendLine("Cores (vector na planta):");
            sb.Append("  Distintas (traço): ").AppendLine(colors.DistinctStroke.ToString());
            sb.Append("  Distintas (preenchimento): ").AppendLine(colors.DistinctFill.ToString());
            sb.Append("  Distintas (união): ").AppendLine(colors.DistinctCombined.ToString());
            sb.Append("  Significativas (≥").Append(PdfTierThresholds.MinEntitiesPerSignificantColor)
                .Append(" ent., não neutras): ").AppendLine(colors.SignificantColorCount.ToString());
            AppendColorList(sb, colors.TopStroke, "traço");
            AppendColorList(sb, colors.TopFill, "preenchimento");
            AppendColorList(sb, colors.SignificantColors, "significativas");
        }

        private static void AppendPixelColors(StringBuilder sb, PdfPlantaPixelColorStatistics pixels)
        {
            sb.AppendLine();
            sb.AppendLine("Cores (preview.png — pixels):");
            if (pixels.WidthPx <= 0)
            {
                sb.AppendLine("  (preview não analisado)");
                return;
            }

            sb.Append("  ").Append(pixels.WidthPx).Append('×').Append(pixels.HeightPx).AppendLine(" px");
            sb.Append("  Distintas (amostra): ").AppendLine(pixels.DistinctCombined.ToString());
            sb.Append("  Significativas: ").Append(pixels.SignificantColorCount)
                .Append(pixels.WorkableByPixels ? " (paleta trabalhável)" : "").AppendLine();
            if (pixels.TopColors.Count == 0)
            {
                return;
            }

            sb.AppendLine("  Top por área:");
            foreach (var u in pixels.TopColors.Take(8))
            {
                sb.Append("    ").Append(u.Hex)
                    .Append(": ").Append((u.AreaRatio * 100).ToString("F2"))
                    .Append("% área");
                if (u.IsSignificant)
                {
                    sb.Append(" *");
                }

                sb.AppendLine();
            }
        }

        private static void AppendColorAssessment(StringBuilder sb, PdfPlantaColorAssessment assessment)
        {
            sb.AppendLine();
            sb.Append("Paleta trabalhável (Tipo 3/4): ")
                .Append(assessment.WorkableForPlanType ? "sim" : "não").AppendLine();
            if (!string.IsNullOrWhiteSpace(assessment.Rationale))
            {
                sb.Append("  ").AppendLine(assessment.Rationale.Trim());
            }
        }

        private static void AppendColorsExport(
            StringBuilder sb,
            PdfPlantaColorsExportBundle bundle,
            string countsJsonPath)
        {
            if (bundle.Vector.ExportedCount == 0 && bundle.Vector.Colors.Count == 0 &&
                bundle.Pixels.ExportedCount == 0 && bundle.Pixels.Colors.Count == 0 &&
                bundle.RasterEmbedded.ExportedCount == 0 && bundle.RasterEmbedded.Colors.Count == 0 &&
                bundle.Composed.ExportedCount == 0 && bundle.Composed.Colors.Count == 0)
            {
                return;
            }

            sb.AppendLine();
            sb.AppendLine("PNG por cor:");
            AppendColorsExportSection(sb, "Vector (elementos PDF)", bundle.Vector, countsJsonPath);
            AppendColorsExportSection(sb, "Raster embutido (imagens PDF)", bundle.RasterEmbedded, countsJsonPath);
            AppendColorsExportSection(sb, "Pixels (máscara 0,1%–80%)", bundle.Pixels, countsJsonPath);
            AppendColorsExportSection(sb, "Composed (opcional)", bundle.Composed, countsJsonPath);
            AppendColorsExportDiagnostics(sb, bundle);
        }

        private static void AppendColorsExportDiagnostics(StringBuilder sb, PdfPlantaColorsExportBundle bundle)
        {
            if (bundle.Diagnostics == null)
            {
                return;
            }

            var d = bundle.Diagnostics;
            if (string.IsNullOrWhiteSpace(d.Classification) &&
                d.VectorColorCount <= 0 && d.RasterEmbeddedColorCount <= 0 &&
                (bundle.ColorSources == null || bundle.ColorSources.Count == 0))
            {
                return;
            }

            sb.AppendLine("  Diagnóstico de fontes:");
            if (!string.IsNullOrWhiteSpace(d.Classification))
            {
                sb.Append("    Classificação: ").AppendLine(d.Classification);
            }
            sb.Append("    Cores vector: ").Append(d.VectorColorCount)
                .Append(" | raster_embedded: ").Append(d.RasterEmbeddedColorCount)
                .Append(" | mistas: ").Append(d.MixedColorCount)
                .AppendLine();
            if (d.EmbeddedImages.MaskPixels > 0 || d.EmbeddedImages.ImagesTotal > 0)
            {
                sb.Append("    Imagens embutidas: ").Append(d.EmbeddedImages.ImagesTotal)
                    .Append(" (rects zona: ").Append(d.EmbeddedImages.ImageRectsIntersectingCrop)
                    .Append(", área máscara: ").Append((d.EmbeddedImages.MaskAreaRatio * 100).ToString("F2"))
                    .AppendLine("%)");
            }
        }

        private static void AppendColorsExportSection(
            StringBuilder sb,
            string title,
            PdfPlantaColorExportSummary export,
            string countsJsonPath)
        {
            if (export.ExportedCount <= 0 && export.Colors.Count == 0)
            {
                return;
            }

            sb.AppendLine("  ").Append(title).Append(':');
            sb.Append("    Exportadas: ").AppendLine(export.ExportedCount.ToString());
            if (!string.IsNullOrWhiteSpace(export.ByColorDir))
            {
                sb.Append("    Pasta: ").AppendLine(export.ByColorDir);
            }

            var plantaDir = Path.GetDirectoryName(countsJsonPath) ?? string.Empty;
            var outputRoot = Path.GetDirectoryName(Path.GetDirectoryName(plantaDir)) ?? string.Empty;
            foreach (var entry in export.Colors.Take(8))
            {
                sb.Append("      ").Append(entry.Hex).Append(" → ").Append(entry.PngRelativePath);
                if (entry.EntityCount > 0)
                {
                    sb.Append(" (").Append(entry.EntityCount).Append(" ent.)");
                }

                if (entry.AreaRatio > 0)
                {
                    sb.Append(" ").Append((entry.AreaRatio * 100).ToString("F2")).Append('%');
                }

                if (!string.IsNullOrWhiteSpace(outputRoot) && !string.IsNullOrWhiteSpace(entry.PngRelativePath))
                {
                    var full = Path.Combine(
                        outputRoot,
                        entry.PngRelativePath.Replace('/', Path.DirectorySeparatorChar));
                    if (File.Exists(full))
                    {
                        sb.Append(" [ok]");
                    }
                }

                sb.AppendLine();
            }

            if (export.Colors.Count > 8)
            {
                sb.Append("      … +").Append(export.Colors.Count - 8).AppendLine(" cores");
            }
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

        private static void AppendTopology(StringBuilder sb, PdfPlantaTopologySummary topology)
        {
            if (topology == null)
            {
                return;
            }

            sb.AppendLine();
            sb.AppendLine("Topologia (informativo — não afecta Tipo 1–7):");
            sb.AppendLine("  Intersections: " + topology.Intersections.Count +
                          (topology.Intersections.Exists ? " (sim)" : " (não)"));
            sb.AppendLine("  adjacent_entities: " + topology.AdjacentEntities.Count + " ligações, " +
                          topology.AdjacentEntities.EntitiesWithNeighbors + " entidades com vizinhos" +
                          (topology.AdjacentEntities.Exists ? " (sim)" : " (não)"));
            sb.AppendLine("  contained_in: " + topology.ContainedIn.Count +
                          (topology.ContainedIn.Exists ? " (sim)" : " (não)"));
        }

        private static PdfPlantaCountsDocument LoadFromFile(string countsPath)
        {
            var root = JObject.Parse(File.ReadAllText(countsPath));
            var counts = root["counts"] as JObject ?? new JObject();
            var colors = root["colors"] as JObject ?? new JObject();
            var colorsPixels = root["colors_pixels"] as JObject ?? new JObject();
            var colorAssessment = root["color_assessment"] as JObject ?? new JObject();
            var colorsExport = root["colors_export"] as JObject ?? new JObject();
            var timing = root["timing"] as JObject;
            var topology = root["topology"] as JObject;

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
                    SignificantColorCount = colors["significant_color_count"]?.Value<int>() ?? 0,
                    TopStroke = ParseColorList(colors["top_stroke"]),
                    TopFill = ParseColorList(colors["top_fill"]),
                    SignificantColors = ParseColorList(colors["significant_colors"])
                },
                PixelColors = new PdfPlantaPixelColorStatistics
                {
                    SourceImage = colorsPixels["source_image"]?.ToString() ?? string.Empty,
                    WidthPx = colorsPixels["width_px"]?.Value<int>() ?? 0,
                    HeightPx = colorsPixels["height_px"]?.Value<int>() ?? 0,
                    DistinctCombined = colorsPixels["distinct_combined"]?.Value<int>() ?? 0,
                    SignificantColorCount = colorsPixels["significant_color_count"]?.Value<int>() ?? 0,
                    WorkableByPixels = colorsPixels["workable_by_pixels"]?.Value<bool>() ?? false,
                    TopColors = ParsePixelColorList(colorsPixels["top_colors"])
                },
                ColorAssessment = new PdfPlantaColorAssessment
                {
                    WorkableForPlanType = colorAssessment["workable_for_plan_type"]?.Value<bool>() ?? false,
                    WorkableByVector = colorAssessment["workable_by_vector"]?.Value<bool>() ?? false,
                    WorkableByPixels = colorAssessment["workable_by_pixels"]?.Value<bool>() ?? false,
                    Rationale = colorAssessment["rationale"]?.ToString() ?? string.Empty
                },
                ColorsExport = ParseColorsExportBundle(colorsExport),
                Timing = ParseTiming(timing),
                Topology = ParseTopology(topology)
            };
        }

        private static PdfPlantaTopologySummary ParseTopology(JObject? topology)
        {
            if (topology == null)
            {
                return new PdfPlantaTopologySummary();
            }

            var intersections = topology["intersections"] as JObject;
            var adjacent = topology["adjacent_entities"] as JObject;
            var contained = topology["contained_in"] as JObject;

            return new PdfPlantaTopologySummary
            {
                Note = topology["note"]?.ToString() ?? string.Empty,
                Intersections = new PdfPlantaTopologySignal
                {
                    Count = intersections?["count"]?.Value<int>() ?? 0,
                    Exists = intersections?["exists"]?.Value<bool>() ?? false
                },
                AdjacentEntities = new PdfPlantaTopologyAdjacentSignal
                {
                    Count = adjacent?["count"]?.Value<int>() ?? 0,
                    EntitiesWithNeighbors = adjacent?["entities_with_neighbors"]?.Value<int>() ?? 0,
                    Exists = adjacent?["exists"]?.Value<bool>() ?? false
                },
                ContainedIn = new PdfPlantaTopologySignal
                {
                    Count = contained?["count"]?.Value<int>() ?? 0,
                    Exists = contained?["exists"]?.Value<bool>() ?? false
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

        private static PdfPlantaTimingReport ParseTiming(JObject? timing)
        {
            if (timing == null)
            {
                return new PdfPlantaTimingReport();
            }

            var steps = new List<PdfPlantaTimingStep>();
            if (timing["steps"] is JArray arr)
            {
                foreach (var item in arr.OfType<JObject>())
                {
                    steps.Add(new PdfPlantaTimingStep
                    {
                        Id = item["id"]?.ToString() ?? string.Empty,
                        Label = item["label"]?.ToString() ?? string.Empty,
                        Ms = item["ms"]?.Value<double>() ?? 0
                    });
                }
            }

            return new PdfPlantaTimingReport
            {
                TotalMs = timing["total_ms"]?.Value<double>() ?? 0,
                SlowestStepId = timing["slowest_step_id"]?.ToString(),
                Steps = steps
            };
        }

        private static PdfPlantaColorsExportBundle ParseColorsExportBundle(JObject? export)
        {
            if (export == null)
            {
                return new PdfPlantaColorsExportBundle();
            }

            if (export["vector"] is JObject || export["pixels"] is JObject)
            {
                return new PdfPlantaColorsExportBundle
                {
                    Schema = export["schema"]?.ToString() ?? string.Empty,
                    SelectedRunMode = export["selected_run_mode"]?.ToString() ?? string.Empty,
                    ModeProfile = export["mode_profile"]?.ToString() ?? string.Empty,
                    Vector = ParseColorsExportSection(export["vector"] as JObject, "vector_entities"),
                    Pixels = ParseColorsExportSection(export["pixels"] as JObject, "pixel_mask"),
                    RasterEmbedded = ParseColorsExportSection(export["raster_embedded"] as JObject, "raster_embedded_mask"),
                    Composed = ParseColorsExportSection(export["composed"] as JObject, "composed_optional"),
                    ColorSources = ParseColorSourceIndex(export["color_sources"] as JArray),
                    Diagnostics = ParseColorsExportDiagnostics(export["diagnostics"] as JObject)
                };
            }

            return new PdfPlantaColorsExportBundle
            {
                Vector = ParseColorsExportSection(export, export["render_mode"]?.ToString() ?? string.Empty)
            };
        }

        private static PdfPlantaColorExportSummary ParseColorsExportSection(JObject? export, string renderMode)
        {
            if (export == null)
            {
                return new PdfPlantaColorExportSummary { RenderMode = renderMode };
            }

            var colorsArr = export["colors"] as JArray;
            var entries = new List<PdfPlantaColorExportEntry>();
            if (colorsArr != null)
            {
                foreach (var item in colorsArr.OfType<JObject>())
                {
                    entries.Add(new PdfPlantaColorExportEntry
                    {
                        Hex = item["hex"]?.ToString() ?? string.Empty,
                        PngRelativePath = item["png"]?.ToString() ?? string.Empty,
                        MaskPixels = item["mask_pixels"]?.Value<int>() ?? 0,
                        EntityCount = item["entity_count"]?.Value<int>() ?? 0,
                        AreaRatio = item["area_ratio"]?.Value<double>() ?? 0,
                        RenderMode = export["render_mode"]?.ToString() ?? renderMode,
                        Sources = item["sources"] is JArray srcArr
                            ? srcArr.Select(t => t?.ToString() ?? string.Empty).Where(s => !string.IsNullOrWhiteSpace(s)).ToList()
                            : new List<string>(),
                        DominantSource = item["dominant_source"]?.ToString() ?? string.Empty,
                        Confidence = item["confidence"]?.Value<double>() ?? 0
                    });
                }
            }

            return new PdfPlantaColorExportSummary
            {
                RenderMode = export["render_mode"]?.ToString() ?? renderMode,
                ExportedCount = export["exported_count"]?.Value<int>() ?? entries.Count,
                ByColorDir = export["by_color_dir"]?.ToString() ?? string.Empty,
                ManifestRelativePath = export["manifest"]?.ToString() ?? string.Empty,
                Colors = entries
            };
        }

        private static List<PdfPlantaColorSourceEntry> ParseColorSourceIndex(JArray? arr)
        {
            if (arr == null)
            {
                return new List<PdfPlantaColorSourceEntry>();
            }

            return arr
                .OfType<JObject>()
                .Select(o => new PdfPlantaColorSourceEntry
                {
                    Hex = o["hex"]?.ToString() ?? string.Empty,
                    Sources = o["sources"] is JArray src
                        ? src.Select(t => t?.ToString() ?? string.Empty).Where(s => !string.IsNullOrWhiteSpace(s)).ToList()
                        : new List<string>(),
                    VectorDrawingCount = o["vector_drawing_count"]?.Value<int>() ?? 0,
                    RasterMaskPixels = o["raster_mask_pixels"]?.Value<int>() ?? 0,
                    RasterAreaRatio = o["raster_area_ratio"]?.Value<double>() ?? 0,
                    DominantSource = o["dominant_source"]?.ToString() ?? string.Empty,
                    Confidence = o["confidence"]?.Value<double>() ?? 0
                })
                .Where(x => !string.IsNullOrWhiteSpace(x.Hex))
                .ToList();
        }

        private static PdfPlantaColorExportDiagnostics ParseColorsExportDiagnostics(JObject? diagnostics)
        {
            if (diagnostics == null)
            {
                return new PdfPlantaColorExportDiagnostics();
            }

            var embedded = diagnostics["embedded_images"] as JObject;
            return new PdfPlantaColorExportDiagnostics
            {
                Classification = diagnostics["classification"]?.ToString() ?? string.Empty,
                VectorColorCount = diagnostics["vector_color_count"]?.Value<int>() ?? 0,
                RasterEmbeddedColorCount = diagnostics["raster_embedded_color_count"]?.Value<int>() ?? 0,
                MixedColorCount = diagnostics["mixed_color_count"]?.Value<int>() ?? 0,
                VectorOnlyColorCount = diagnostics["vector_only_color_count"]?.Value<int>() ?? 0,
                RasterOnlyColorCount = diagnostics["raster_only_color_count"]?.Value<int>() ?? 0,
                EmbeddedImages = new PdfPlantaEmbeddedImageDiagnostics
                {
                    ImagesTotal = embedded?["images_total"]?.Value<int>() ?? 0,
                    ImageRectsTotal = embedded?["image_rects_total"]?.Value<int>() ?? 0,
                    ImageRectsIntersectingCrop = embedded?["image_rects_intersecting_crop"]?.Value<int>() ?? 0,
                    MaskPixels = embedded?["mask_pixels"]?.Value<int>() ?? 0,
                    MaskAreaRatio = embedded?["mask_area_ratio"]?.Value<double>() ?? 0
                }
            };
        }

        private static List<PdfPlantaPixelColorUsage> ParsePixelColorList(JToken? token)
        {
            if (token is not JArray arr)
            {
                return new List<PdfPlantaPixelColorUsage>();
            }

            return arr
                .OfType<JObject>()
                .Select(o => new PdfPlantaPixelColorUsage
                {
                    Hex = o["hex"]?.ToString() ?? string.Empty,
                    SampleCount = o["sample_count"]?.Value<int>() ?? 0,
                    AreaRatio = o["area_ratio"]?.Value<double>() ?? 0,
                    IsSignificant = o["is_significant"]?.Value<bool>() ?? false
                })
                .Where(u => !string.IsNullOrWhiteSpace(u.Hex))
                .ToList();
        }
    }
}
