using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RevitSketchPoC.PdfExtract.Configuration;
using RevitSketchPoC.PdfExtract.Contracts;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace RevitSketchPoC.PdfExtract.Services
{
    /// <summary>
    /// Classifica a planta em tiers por prioridade: geometria → texto → cores.
    /// Só organiza o perfil; export por tier fica para fases futuras.
    /// </summary>
    public static class PdfTierClassifierService
    {
        public static PdfTierProfile Classify(PdfPlantaCountsDocument countsDoc)
        {
            if (countsDoc == null)
            {
                throw new ArgumentNullException(nameof(countsDoc));
            }

            var c = countsDoc.Counts;
            var colors = countsDoc.Colors;
            var pixelColors = countsDoc.PixelColors;
            var assessment = countsDoc.ColorAssessment;

            var geometry = ClassifyGeometry(c);
            var text = ClassifyText(c);
            var color = ClassifyColor(colors, pixelColors, assessment);
            var planType = ClassifyPlanType(c, geometry, text, assessment);

            var profileKey = geometry.TierId + "-" + text.TierId + "-" + color.TierId;
            var summary = BuildSummaryLine(planType, geometry, text, color);

            return new PdfTierProfile
            {
                Schema = "pdf_extract.tier_profile.v1",
                SourceCountsPath = countsDoc.CountsJsonPath,
                ProfileKey = profileKey,
                PlanType = planType.Type,
                PlanTypeNumber = (int)planType.Type,
                PlanTypeId = planType.Id,
                PlanTypeLabel = planType.Label,
                PlanTypeDescription = planType.Description,
                PlanTypeRationale = planType.Rationale,
                GeometryTier = ParseGeometryEnum(geometry.TierId),
                TextTier = ParseTextEnum(text.TierId),
                ColorTier = ParseColorEnum(color.TierId),
                Geometry = geometry,
                Text = text,
                Color = color,
                SummaryLine = summary,
                AiAssistRecommended = ShouldRecommendAiAssist(geometry, text, color),
                AiAssistNote = "Reservado: IA pode validar tier visual (cores/hatches) e desempatar casos limítrofes."
            };
        }

        public static PdfTierProfile ClassifyAndSave(string outputRoot, PdfPlantaCountsDocument countsDoc)
        {
            var profile = Classify(countsDoc);
            var path = Path.Combine(
                outputRoot,
                PdfExtractArtifactLayout.ZonesRootDir,
                PdfExtractArtifactLayout.ZonePlantaId,
                PdfExtractArtifactLayout.PlantaTierProfileFileName);

            var json = BuildProfileJson(profile, countsDoc);
            File.WriteAllText(path, json.ToString(Formatting.Indented));
            profile.ProfileJsonPath = path;
            return profile;
        }

        public static PdfTierProfile? TryLoadFromOutputRoot(string outputRoot)
        {
            var path = Path.Combine(
                outputRoot,
                PdfExtractArtifactLayout.ZonesRootDir,
                PdfExtractArtifactLayout.ZonePlantaId,
                PdfExtractArtifactLayout.PlantaTierProfileFileName);
            if (!File.Exists(path))
            {
                return null;
            }

            try
            {
                var root = JObject.Parse(File.ReadAllText(path));
                return new PdfTierProfile
                {
                    Schema = root["schema"]?.ToString() ?? "pdf_extract.tier_profile.v1",
                    ProfileJsonPath = path,
                    SourceCountsPath = root["source_counts"]?.ToString() ?? string.Empty,
                    ProfileKey = root["profile_key"]?.ToString() ?? string.Empty,
                    PlanType = ParsePlanType(root["plan_type"]?["id"]?.ToString()),
                    PlanTypeNumber = root["plan_type"]?["number"]?.Value<int>() ?? 0,
                    PlanTypeId = root["plan_type"]?["id"]?.ToString() ?? string.Empty,
                    PlanTypeLabel = root["plan_type"]?["label"]?.ToString() ?? string.Empty,
                    PlanTypeDescription = root["plan_type"]?["description"]?.ToString() ?? string.Empty,
                    PlanTypeRationale = root["plan_type"]?["rationale"]?.ToString() ?? string.Empty,
                    SummaryLine = root["summary"]?.ToString() ?? string.Empty,
                    AiAssistRecommended = root["ai_assist"]?["recommended"]?.Value<bool>() ?? false,
                    AiAssistNote = root["ai_assist"]?["note"]?.ToString(),
                    GeometryTier = ParseGeometryEnum(root["axes"]?["geometry"]?["tier_id"]?.ToString()),
                    TextTier = ParseTextEnum(root["axes"]?["text"]?["tier_id"]?.ToString()),
                    ColorTier = ParseColorEnum(root["axes"]?["color"]?["tier_id"]?.ToString()),
                    Geometry = ParseAxis(root["axes"]?["geometry"], "geometry"),
                    Text = ParseAxis(root["axes"]?["text"], "text"),
                    Color = ParseAxis(root["axes"]?["color"], "color")
                };
            }
            catch
            {
                return null;
            }
        }

        public static string FormatTierBlock(PdfTierProfile profile)
        {
            var sb = new StringBuilder();
            sb.AppendLine("─── Perfil de tier (planta) ───");
            sb.AppendLine(profile.PlanTypeId + " — " + profile.PlanTypeLabel);
            sb.AppendLine("   " + profile.PlanTypeRationale);
            sb.AppendLine();
            sb.AppendLine("Chave: " + profile.ProfileKey);
            sb.AppendLine(profile.SummaryLine);
            sb.AppendLine();
            sb.AppendLine("1. Geometria [" + profile.Geometry.TierId + " — " + profile.Geometry.TierLabel + "]");
            sb.AppendLine("   " + profile.Geometry.Rationale);
            sb.AppendLine();
            sb.AppendLine("2. Texto [" + profile.Text.TierId + " — " + profile.Text.TierLabel + "]");
            sb.AppendLine("   " + profile.Text.Rationale);
            sb.AppendLine();
            sb.AppendLine("3. Cores [" + profile.Color.TierId + " — " + profile.Color.TierLabel + "]");
            sb.AppendLine("   " + profile.Color.Rationale);
            if (profile.AiAssistRecommended)
            {
                sb.AppendLine();
                sb.AppendLine("(Futuro) Recomendada revisão por IA antes de fixar pipeline de export.");
            }

            return sb.ToString().TrimEnd();
        }

        private static PdfTierAxisResult ClassifyGeometry(PdfPlantaElementCounts c)
        {
            var linework = c.Lines + c.Polylines + c.Beziers;
            var nonLinework = c.Rectangles + c.Quads + c.Hatches + c.OtherPathCommands;
            var geom = Math.Max(1, c.GeometryTotal);
            var lineworkRatio = linework / (double)geom;
            var shapeRatio = (c.Rectangles + c.Quads) / (double)geom;

            var signals = new Dictionary<string, object>
            {
                ["lines"] = c.Lines,
                ["polylines"] = c.Polylines,
                ["beziers"] = c.Beziers,
                ["rectangles"] = c.Rectangles,
                ["quads"] = c.Quads,
                ["hatches"] = c.Hatches,
                ["other_path_commands"] = c.OtherPathCommands,
                ["linework_count"] = linework,
                ["non_linework_count"] = nonLinework,
                ["linework_ratio"] = Math.Round(lineworkRatio, 4),
                ["shape_ratio"] = Math.Round(shapeRatio, 4)
            };

            PdfGeometryTier tier;
            string rationale;

            if (nonLinework <= PdfTierThresholds.LineworkOnlyMaxNonLineworkEntities)
            {
                tier = PdfGeometryTier.G0_LineworkOnly;
                rationale = "A planta extrai-se apenas como linework (linhas, polilinhas, bézier).";
            }
            else if (c.Hatches >= PdfTierThresholds.RichVectorMinHatches ||
                     c.OtherPathCommands >= PdfTierThresholds.RichVectorMinOtherOps ||
                     shapeRatio >= PdfTierThresholds.ShapeHeavyMinRatioOfGeometry)
            {
                tier = PdfGeometryTier.G2_RichVector;
                rationale = "Inclui hatches, operadores não standard ou peso relevante de rect/quads — vector rico.";
            }
            else
            {
                tier = PdfGeometryTier.G1_LineworkPlusShapes;
                rationale = "Predominantemente linework, com retângulos/quads mas sem hatches nem ops exóticos.";
            }

            return ToAxisResult("geometry", 1, tier, signals, rationale);
        }

        private static PdfTierAxisResult ClassifyText(PdfPlantaElementCounts c)
        {
            var words = c.Words;
            var signals = new Dictionary<string, object>
            {
                ["words"] = words,
                ["text_blocks"] = c.TextBlocks,
                ["text_spans"] = c.TextSpans
            };

            PdfTextTier tier;
            string rationale;

            if (words < PdfTierThresholds.MinWordsForViableText)
            {
                tier = PdfTextTier.T0_Insufficient;
                rationale = "Menos de " + PdfTierThresholds.MinWordsForViableText +
                            " palavras — improvável ser adequado para legendas/notas densas.";
            }
            else if (words <= PdfTierThresholds.SparseTextWordsMax)
            {
                tier = PdfTextTier.T1_Sparse;
                rationale = "Texto esparso (etiquetas, poucas notas).";
            }
            else if (words <= PdfTierThresholds.ModerateTextWordsMax)
            {
                tier = PdfTextTier.T2_Moderate;
                rationale = "Quantidade moderada de texto na planta.";
            }
            else
            {
                tier = PdfTextTier.T3_Rich;
                rationale = "Muito texto detectado (legendas, notas ou anotações densas).";
            }

            return ToAxisResult("text", 2, tier, signals, rationale);
        }

        private static PdfTierAxisResult ClassifyColor(
            PdfPlantaColorStatistics colors,
            PdfPlantaPixelColorStatistics pixelColors,
            PdfPlantaColorAssessment assessment)
        {
            var distinct = colors.DistinctCombined;
            var sigVector = colors.SignificantColorCount;
            var sigPixel = pixelColors.SignificantColorCount;
            var workable = assessment.WorkableForPlanType;
            var paletteBreadth = Math.Max(distinct, Math.Max(sigVector, sigPixel));

            var signals = new Dictionary<string, object>
            {
                ["distinct_stroke"] = colors.DistinctStroke,
                ["distinct_fill"] = colors.DistinctFill,
                ["distinct_combined"] = distinct,
                ["significant_vector_colors"] = sigVector,
                ["significant_pixel_colors"] = sigPixel,
                ["workable_for_plan_type"] = workable,
                ["workable_by_vector"] = assessment.WorkableByVector,
                ["workable_by_pixels"] = assessment.WorkableByPixels,
                ["pixel_distinct_combined"] = pixelColors.DistinctCombined
            };

            PdfColorTier tier;
            string rationale;

            if (!workable)
            {
                tier = PdfColorTier.C0_Monochrome;
                rationale = string.IsNullOrWhiteSpace(assessment.Rationale)
                    ? "Sem paleta trabalhável (menos de " +
                      PdfTierThresholds.MinSignificantColorsForWorkablePalette +
                      " cores significativas no vector nem no preview da planta)."
                    : "Sem paleta trabalhável para segmentação: " + assessment.Rationale;
            }
            else if (paletteBreadth <= PdfTierThresholds.LowPaletteMaxDistinctColors)
            {
                tier = PdfColorTier.C1_Low;
                rationale = "Paleta trabalhável com poucas cores significativas (vector e/ou preview).";
            }
            else if (paletteBreadth <= PdfTierThresholds.MediumPaletteMaxDistinctColors)
            {
                tier = PdfColorTier.C2_Medium;
                rationale = "Paleta trabalhável intermédia — típico de plantas com zonas coloridas (laranja/verde, etc.).";
            }
            else
            {
                tier = PdfColorTier.C3_High;
                rationale = "Muitas cores significativas no vector e/ou na imagem da planta.";
            }

            return ToAxisResult("color", 3, tier, signals, rationale);
        }

        private static PlanTypeClassification ClassifyPlanType(
            PdfPlantaElementCounts c,
            PdfTierAxisResult geometry,
            PdfTierAxisResult text,
            PdfPlantaColorAssessment assessment)
        {
            var linework = c.Lines + c.Polylines + c.Beziers;
            var hasUsefulVector = linework >= PdfTierThresholds.MinLineworkForVectorPlan || c.GeometryTotal > 0;
            var hasTextVariety = c.Words >= PdfTierThresholds.MinWordsForTextVariety;
            var hasWorkableColorLayers =
                assessment.WorkableForPlanType &&
                c.GeometryTotal > 0;
            var detailedSeparatedElements = geometry.TierId == "G1" || geometry.TierId == "G2";

            if (!hasUsefulVector && !hasTextVariety)
            {
                return PlanType(
                    PdfPlanType.Type7_Raster,
                    "Tipo 7",
                    "Raster / imagem",
                    "Modelo raster, apenas uma imagem sem linhas, bézier ou texto útil extraível.",
                    "Não há vector nem texto suficiente na zona planta para seguir pipeline vectorial.");
            }

            if (detailedSeparatedElements)
            {
                if (hasWorkableColorLayers)
                {
                    return PlanType(
                        PdfPlanType.Type1_ColorDetailedTextGeometry,
                        "Tipo 1",
                        "Modelo detalhado com cores",
                        "Modelo com cores, elementos detalhados e separados, incluindo texto e geometria.",
                        "A geometria é rica/separada e há cores trabalháveis para auxiliar segmentação.");
                }

                return PlanType(
                    PdfPlanType.Type2_LowColorDetailedTextGeometry,
                    "Tipo 2",
                    "Modelo detalhado com pouca cor",
                    "Modelo com pouca cor, mas com elementos detalhados e separados, incluindo texto e geometria.",
                    "A geometria é rica/separada, mas a variedade de cor não parece suficientemente relevante.");
            }

            if (hasWorkableColorLayers && hasTextVariety)
            {
                return PlanType(
                    PdfPlanType.Type3_LineworkColorText,
                    "Tipo 3",
                    "Linework com cores e texto",
                    "Modelo composto basicamente por linhas e bézier, com camadas de cores trabalháveis e variedade textual.",
                    "A planta é maioritariamente linework, tem cor trabalhável e texto suficiente.");
            }

            if (hasWorkableColorLayers)
            {
                return PlanType(
                    PdfPlanType.Type4_LineworkColorNoText,
                    "Tipo 4",
                    "Linework com cores, sem texto",
                    "Modelo composto basicamente por linhas e bézier, com camadas de cores trabalháveis e sem variedade textual.",
                    "A planta é maioritariamente linework, tem cor trabalhável, mas pouca variedade textual.");
            }

            if (hasTextVariety)
            {
                return PlanType(
                    PdfPlanType.Type5_LineworkNoColorText,
                    "Tipo 5",
                    "Linework sem cor relevante, com texto",
                    "Modelo composto basicamente por linhas e bézier, sem diferenças de cores suficientemente relevantes, mas com variedade textual.",
                    "A planta é maioritariamente linework, a cor não parece segmentável, mas há texto suficiente.");
            }

            return PlanType(
                PdfPlanType.Type6_LineworkNoColorNoText,
                "Tipo 6",
                "Linework sem cor relevante nem texto",
                "Modelo composto basicamente por linhas e bézier, sem diferenças de cores suficientemente relevantes e sem variedade textual.",
                "A planta é maioritariamente linework, sem cor segmentável e com texto insuficiente.");
        }

        private static PdfTierAxisResult ToAxisResult(
            string axis,
            int priority,
            Enum tierEnum,
            Dictionary<string, object> signals,
            string rationale)
        {
            var tierId = TierIdFromEnum(tierEnum);
            return new PdfTierAxisResult
            {
                Axis = axis,
                Priority = priority,
                TierId = tierId,
                TierLabel = TierLabelFromEnum(tierEnum),
                Rationale = rationale,
                Signals = signals
            };
        }

        private static string TierIdFromEnum(Enum tier) => tier switch
        {
            PdfGeometryTier g => g switch
            {
                PdfGeometryTier.G0_LineworkOnly => "G0",
                PdfGeometryTier.G1_LineworkPlusShapes => "G1",
                PdfGeometryTier.G2_RichVector => "G2",
                _ => "G?"
            },
            PdfTextTier t => t switch
            {
                PdfTextTier.T0_Insufficient => "T0",
                PdfTextTier.T1_Sparse => "T1",
                PdfTextTier.T2_Moderate => "T2",
                PdfTextTier.T3_Rich => "T3",
                _ => "T?"
            },
            PdfColorTier c => c switch
            {
                PdfColorTier.C0_Monochrome => "C0",
                PdfColorTier.C1_Low => "C1",
                PdfColorTier.C2_Medium => "C2",
                PdfColorTier.C3_High => "C3",
                _ => "C?"
            },
            _ => "?"
        };

        private static string TierLabelFromEnum(Enum tier) => tier switch
        {
            PdfGeometryTier.G0_LineworkOnly => "Só linework",
            PdfGeometryTier.G1_LineworkPlusShapes => "Linework + formas",
            PdfGeometryTier.G2_RichVector => "Vector rico",
            PdfTextTier.T0_Insufficient => "Texto insuficiente",
            PdfTextTier.T1_Sparse => "Texto esparso",
            PdfTextTier.T2_Moderate => "Texto moderado",
            PdfTextTier.T3_Rich => "Texto denso",
            PdfColorTier.C0_Monochrome => "Monocromático",
            PdfColorTier.C1_Low => "Poucas cores",
            PdfColorTier.C2_Medium => "Paleta média",
            PdfColorTier.C3_High => "Muitas cores",
            _ => tier.ToString()
        };

        private static string BuildSummaryLine(
            PlanTypeClassification planType,
            PdfTierAxisResult geometry,
            PdfTierAxisResult text,
            PdfTierAxisResult color) =>
            planType.Id + " | Geometria " + geometry.TierId + " → Texto " + text.TierId + " → Cores " + color.TierId +
            " (prioridade para pipeline futuro).";

        private static bool ShouldRecommendAiAssist(
            PdfTierAxisResult geometry,
            PdfTierAxisResult text,
            PdfTierAxisResult color)
        {
            if (geometry.TierId == "G1" || color.TierId == "C2" || color.TierId == "C3")
            {
                return true;
            }

            if (text.TierId == "T0" && geometry.TierId != "G0")
            {
                return true;
            }

            return false;
        }

        private static JObject BuildProfileJson(PdfTierProfile profile, PdfPlantaCountsDocument counts)
        {
            return new JObject
            {
                ["schema"] = profile.Schema,
                ["generated_at_utc"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                ["source_counts"] = counts.CountsJsonPath.Replace('\\', '/'),
                ["plan_type"] = new JObject
                {
                    ["number"] = profile.PlanTypeNumber,
                    ["id"] = profile.PlanTypeId,
                    ["label"] = profile.PlanTypeLabel,
                    ["description"] = profile.PlanTypeDescription,
                    ["rationale"] = profile.PlanTypeRationale
                },
                ["profile_key"] = profile.ProfileKey,
                ["summary"] = profile.SummaryLine,
                ["priority_order"] = new JArray("geometry", "text", "color"),
                ["axes"] = new JObject
                {
                    ["geometry"] = AxisToJson(profile.Geometry),
                    ["text"] = AxisToJson(profile.Text),
                    ["color"] = AxisToJson(profile.Color)
                },
                ["future_export"] = new JObject
                {
                    ["status"] = "not_implemented",
                    ["note"] = "Cada combinação G-T-C terá export filtrado; implementação em fase seguinte."
                },
                ["ai_assist"] = new JObject
                {
                    ["recommended"] = profile.AiAssistRecommended,
                    ["note"] = profile.AiAssistNote
                }
            };
        }

        private static JObject AxisToJson(PdfTierAxisResult axis)
        {
            return new JObject
            {
                ["priority"] = axis.Priority,
                ["tier_id"] = axis.TierId,
                ["tier_label"] = axis.TierLabel,
                ["rationale"] = axis.Rationale,
                ["signals"] = JObject.FromObject(axis.Signals)
            };
        }

        private static PdfTierAxisResult ParseAxis(JToken? token, string axis)
        {
            if (token is not JObject obj)
            {
                return new PdfTierAxisResult { Axis = axis };
            }

            return new PdfTierAxisResult
            {
                Axis = axis,
                Priority = obj["priority"]?.Value<int>() ?? 0,
                TierId = obj["tier_id"]?.ToString() ?? string.Empty,
                TierLabel = obj["tier_label"]?.ToString() ?? string.Empty,
                Rationale = obj["rationale"]?.ToString() ?? string.Empty
            };
        }

        private static PlanTypeClassification PlanType(
            PdfPlanType type,
            string id,
            string label,
            string description,
            string rationale) =>
            new PlanTypeClassification
            {
                Type = type,
                Id = id,
                Label = label,
                Description = description,
                Rationale = rationale
            };

        private static PdfPlanType ParsePlanType(string? id) => id switch
        {
            "Tipo 1" => PdfPlanType.Type1_ColorDetailedTextGeometry,
            "Tipo 2" => PdfPlanType.Type2_LowColorDetailedTextGeometry,
            "Tipo 3" => PdfPlanType.Type3_LineworkColorText,
            "Tipo 4" => PdfPlanType.Type4_LineworkColorNoText,
            "Tipo 5" => PdfPlanType.Type5_LineworkNoColorText,
            "Tipo 6" => PdfPlanType.Type6_LineworkNoColorNoText,
            "Tipo 7" => PdfPlanType.Type7_Raster,
            _ => PdfPlanType.Type7_Raster
        };

        private static PdfGeometryTier ParseGeometryEnum(string? id) => id switch
        {
            "G0" => PdfGeometryTier.G0_LineworkOnly,
            "G1" => PdfGeometryTier.G1_LineworkPlusShapes,
            "G2" => PdfGeometryTier.G2_RichVector,
            _ => PdfGeometryTier.G0_LineworkOnly
        };

        private static PdfTextTier ParseTextEnum(string? id) => id switch
        {
            "T0" => PdfTextTier.T0_Insufficient,
            "T1" => PdfTextTier.T1_Sparse,
            "T2" => PdfTextTier.T2_Moderate,
            "T3" => PdfTextTier.T3_Rich,
            _ => PdfTextTier.T0_Insufficient
        };

        private static PdfColorTier ParseColorEnum(string? id) => id switch
        {
            "C0" => PdfColorTier.C0_Monochrome,
            "C1" => PdfColorTier.C1_Low,
            "C2" => PdfColorTier.C2_Medium,
            "C3" => PdfColorTier.C3_High,
            _ => PdfColorTier.C0_Monochrome
        };

        private sealed class PlanTypeClassification
        {
            public PdfPlanType Type { get; set; }
            public string Id { get; set; } = string.Empty;
            public string Label { get; set; } = string.Empty;
            public string Description { get; set; } = string.Empty;
            public string Rationale { get; set; } = string.Empty;
        }
    }
}
