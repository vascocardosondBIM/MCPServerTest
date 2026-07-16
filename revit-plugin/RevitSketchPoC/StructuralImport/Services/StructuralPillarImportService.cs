using Autodesk.Revit.DB;
using Newtonsoft.Json.Linq;
using RevitSketchPoC.RevitOperations.CreateElements;
using RevitSketchPoC.Core.Configuration;
using RevitSketchPoC.StructuralImport.Contracts;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace RevitSketchPoC.StructuralImport.Services
{
    public static class StructuralPillarImportService
    {
        public static StructuralPillarImportResult Import(
            Document doc,
            StructuralPillarJsonDocument jsonDoc,
            StructuralPillarImportOptions options)
        {
            if (options.Georef.MetersPerPixel <= 0)
            {
                throw new InvalidOperationException(
                    "metros/pixel inválido — confirma georef.dpi + scale_denominator ou meters_per_pixel no JSON.");
            }

            var result = new StructuralPillarImportResult();
            var log = new StringBuilder();
            var georef = options.Georef;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var labelFilter = BuildLabelFilter(options, jsonDoc);
            var settings = options.Settings ?? new PluginSettings();
            var familyCatalog = new StructuralPillarFamilyCatalog(doc, settings);
            var typeFactory = new StructuralPillarFamilyTypeService(doc);

            var pillars = jsonDoc.Pillars
                .Where(p => !string.IsNullOrWhiteSpace(p.Text))
                .Where(p => PassesLabelFilter(p, labelFilter))
                .OrderByDescending(p => p.Confidence)
                .ToList();

            log.AppendLine(
                "georef: image=" + georef.ImageWidthPx.ToString("0") + "x" + georef.ImageHeightPx.ToString("0") +
                " px m/px=" + georef.MetersPerPixel.ToString("0.######") +
                " origin=(" + georef.OriginXm.ToString("0.###") + "," + georef.OriginYm.ToString("0.###") + ") m");
            log.AppendLine("famílias (auto):");
            foreach (var line in familyCatalog.Describe().Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries))
            {
                log.AppendLine("  " + line);
            }

            foreach (var pillar in pillars)
            {
                var label = pillar.Text.Trim();
                if (!seen.Add(label))
                {
                    result.Skipped++;
                    log.AppendLine("skip duplicate: " + label);
                    continue;
                }

                if (StructuralPillarTypeResolver.IsOcrCircularFragmentLabel(label))
                {
                    result.Skipped++;
                    log.AppendLine("skip OCR fragment (not a pillar): " + label);
                    continue;
                }

                if (pillar.Confidence < options.MinConfidence)
                {
                    result.Skipped++;
                    log.AppendLine("skip low confidence: " + label + " (" + pillar.Confidence.ToString("0.###") + ")");
                    continue;
                }

                var placementPillar = StructuralPillarTypeResolver.ForPlacement(pillar);
                double xM;
                double yM;
                try
                {
                    (xM, yM) = StructuralPillarPlanMapper.BboxCenterToPlanMeters(placementPillar, georef);
                }
                catch (Exception ex)
                {
                    result.Failed++;
                    log.AppendLine("fail " + label + ": " + ex.Message);
                    continue;
                }

                var shapeKind = StructuralPillarTypeResolver.ResolveShapeKind(pillar);
                var pillarHeightM = options.HeightMeters is > 0
                    ? options.HeightMeters.Value
                    : settings.DefaultWallHeightMeters;

                if (StructuralPillarDirectShapeBuilder.CanBuild(placementPillar))
                {
                    try
                    {
                        var level = ResolveImportLevel(doc, options.LevelName);
                        StructuralPillarDirectShapeBuilder.Create(
                            doc,
                            level,
                            placementPillar,
                            georef,
                            pillarHeightM,
                            label);
                        result.Created++;
                        log.AppendLine("  " + label + " → DirectShape (polígono " + shapeKind + ")");
                    }
                    catch (Exception ex)
                    {
                        result.Failed++;
                        log.AppendLine("fail " + label + " (polígono): " + ex.Message);
                    }

                    continue;
                }

                string typeName;
                if (!string.IsNullOrWhiteSpace(pillar.PillarTypeName))
                {
                    typeName = pillar.PillarTypeName.Trim();
                }
                else
                {
                    string familyName;
                    try
                    {
                        familyName = familyCatalog.ResolveFamilyName(pillar);
                    }
                    catch (Exception ex)
                    {
                        result.Failed++;
                        log.AppendLine("fail " + label + ": " + ex.Message);
                        continue;
                    }

                    if (!StructuralPillarDimensionResolver.TryResolve(pillar, georef, out var spec, out var dimReason))
                    {
                        result.Failed++;
                        var exportNote = pillar.ExportReady == false ? " [export_ready=false]" : string.Empty;
                        log.AppendLine("fail " + label + exportNote + ": " + dimReason);
                        continue;
                    }

                    if (spec.IsCircular &&
                        familyName.IndexOf("retangular", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        result.Failed++;
                        log.AppendLine(
                            "fail " + label + ": pilar circular (Ø" +
                            (spec.DiameterM * 100.0).ToString("0") +
                            " cm) — carrega «M_Coluna circular» no projecto.");
                        continue;
                    }

                    if (pillar.ExportReady == false)
                    {
                        log.AppendLine(
                            "aviso " + label + ": export_ready=false" +
                            (pillar.MeasurementErrors.Count > 0
                                ? " (" + string.Join(", ", pillar.MeasurementErrors) + ")"
                                : string.Empty) +
                            " — usa medidas de section_width_m/depth_m.");
                    }

                    try
                    {
                        typeName = typeFactory.GetOrCreateTypeName(familyName, spec, log);
                    }
                    catch (Exception ex)
                    {
                        result.Failed++;
                        log.AppendLine("fail " + label + " (tipo): " + ex.Message);
                        continue;
                    }
                }

                var op = new JObject
                {
                    ["pillarTypeName"] = typeName,
                    ["locationX"] = xM,
                    ["locationY"] = yM,
                    ["name"] = label
                };

                if (!string.IsNullOrWhiteSpace(options.LevelName))
                {
                    op["levelName"] = options.LevelName.Trim();
                }

                if (options.HeightMeters is > 0)
                {
                    op["heightMeters"] = options.HeightMeters.Value;
                }

                var rotation = StructuralPillarTypeResolver.ResolveRotationDeg(pillar);
                if (rotation.HasValue)
                {
                    op["rotationDegrees"] = rotation.Value;
                }

                try
                {
                    RevitColumnCreationOps.RunCreatePillarJsonOp(doc, op, log, placementBatch: null);
                    result.Created++;
                    log.AppendLine(
                        "  " + label + " → " + typeName +
                        (rotation.HasValue ? " @ " + rotation.Value.ToString("0") + "°" : string.Empty) +
                        (!string.IsNullOrWhiteSpace(pillar.Section) ? " sec " + pillar.Section : string.Empty));
                }
                catch (Exception ex)
                {
                    result.Failed++;
                    log.AppendLine("fail " + label + " (" + typeName + "): " + ex.Message);
                }
            }

            result.LogLines = log.ToString()
                .Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries)
                .ToList();

            return result;
        }

        private static HashSet<string>? BuildLabelFilter(
            StructuralPillarImportOptions options,
            StructuralPillarJsonDocument jsonDoc)
        {
            var labels = options.IncludeFilterLabels.Count > 0
                ? options.IncludeFilterLabels
                : jsonDoc.IncludeFilterLabels;
            if (labels.Count == 0)
            {
                return null;
            }

            return new HashSet<string>(
                labels.Select(x => x.Trim()).Where(x => !string.IsNullOrEmpty(x)),
                StringComparer.OrdinalIgnoreCase);
        }

        private static bool PassesLabelFilter(StructuralPillarRecord pillar, HashSet<string>? filter)
        {
            if (filter == null || filter.Count == 0)
            {
                return true;
            }

            var label = pillar.FilterLabel?.Trim();
            return !string.IsNullOrEmpty(label) && filter.Contains(label);
        }

        private static Level ResolveImportLevel(Document doc, string? levelName)
        {
            var levels = new FilteredElementCollector(doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .OrderBy(l => l.Elevation)
                .ToList();

            if (!string.IsNullOrWhiteSpace(levelName))
            {
                var match = levels.FirstOrDefault(l =>
                    l.Name.Equals(levelName.Trim(), StringComparison.OrdinalIgnoreCase));
                if (match != null)
                {
                    return match;
                }
            }

            var active = doc.ActiveView?.GenLevel;
            if (active != null)
            {
                return active;
            }

            if (levels.Count == 0)
            {
                throw new InvalidOperationException("Projecto sem níveis.");
            }

            return levels[0];
        }
    }
}
