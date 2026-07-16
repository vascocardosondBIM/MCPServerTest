using Autodesk.Revit.DB;
using RevitSketchPoC.Core.Configuration;
using RevitSketchPoC.StructuralImport.Contracts;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace RevitSketchPoC.StructuralImport.Services
{
    public sealed class StructuralPillarTypePlanEntry
    {
        public PillarFamilyShapeKind ShapeKind { get; set; }

        public string FamilyName { get; set; } = string.Empty;

        public IReadOnlyList<string> TypeLabels { get; set; } = System.Array.Empty<string>();

        public int PillarCount { get; set; }

        public int MissingDimensions { get; set; }

        public bool UsesDirectShape { get; set; }
    }

    public static class StructuralPillarTypePlanService
    {
        public static IReadOnlyList<StructuralPillarTypePlanEntry> BuildPlan(
            Document doc,
            StructuralPillarJsonDocument jsonDoc,
            StructuralPillarGeoref georef,
            PluginSettings settings)
        {
            var catalog = new StructuralPillarFamilyCatalog(doc, settings);
            var groups = new Dictionary<(PillarFamilyShapeKind Kind, string Family, string TypeLabel), int>();
            var missing = new Dictionary<PillarFamilyShapeKind, int>();

            foreach (var pillar in jsonDoc.Pillars.Where(p => !string.IsNullOrWhiteSpace(p.Text)))
            {
                var kind = StructuralPillarTypeResolver.ResolveShapeKind(pillar);

                if (kind == PillarFamilyShapeKind.Special)
                {
                    if (StructuralPillarDirectShapeBuilder.CanBuild(pillar))
                    {
                        var directKey = (kind, "DirectShape", "polígono");
                        groups[directKey] = groups.TryGetValue(directKey, out var directCount) ? directCount + 1 : 1;
                        continue;
                    }

                    var missingPolyKey = (kind, "⚠ falta geometry_polygon_px (re-exporta Passo 4)", "polígono");
                    groups[missingPolyKey] = groups.TryGetValue(missingPolyKey, out var missPoly) ? missPoly + 1 : 1;
                    continue;
                }

                string familyName;
                if (!catalog.TryResolveFamilyName(pillar, out familyName, out var familyError))
                {
                    var errKey = (kind, "⚠ " + ShortError(familyError), "?");
                    groups[errKey] = groups.TryGetValue(errKey, out var errCount) ? errCount + 1 : 1;
                    continue;
                }

                if (!StructuralPillarDimensionResolver.TryResolve(pillar, georef, out var spec, out _))
                {
                    missing[kind] = missing.TryGetValue(kind, out var m) ? m + 1 : 1;
                    continue;
                }

                var key = (kind, familyName, spec.DisplayLabel);
                groups[key] = groups.TryGetValue(key, out var count) ? count + 1 : 1;
            }

            return groups
                .GroupBy(g => (g.Key.Kind, g.Key.Family))
                .Select(group =>
                {
                    var kind = group.Key.Kind;
                    return new StructuralPillarTypePlanEntry
                    {
                        ShapeKind = kind,
                        FamilyName = group.Key.Family,
                        TypeLabels = group.Select(g => g.Key.TypeLabel)
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                            .ToList(),
                        PillarCount = group.Sum(g => g.Value),
                        MissingDimensions = missing.TryGetValue(kind, out var miss) ? miss : 0,
                        UsesDirectShape = group.Key.Family == "DirectShape"
                    };
                })
                .OrderBy(e => e.ShapeKind)
                .ToList();
        }

        public static string FormatPlan(IReadOnlyList<StructuralPillarTypePlanEntry> plan)
        {
            if (plan.Count == 0)
            {
                return "Sem tipos resolvidos — confirma medidas no JSON.";
            }

            var sb = new StringBuilder();
            foreach (var entry in plan)
            {
                sb.Append("• ")
                    .Append(ShapeLabel(entry.ShapeKind))
                    .Append(" (")
                    .Append(entry.PillarCount)
                    .Append(" pilares) → ")
                    .Append(entry.FamilyName);
                if (entry.UsesDirectShape)
                {
                    sb.Append(" [DirectShape polígono]");
                }
                else if (entry.FamilyName.StartsWith("⚠", StringComparison.Ordinal))
                {
                    sb.Append(" [ação necessária]");
                }

                sb.AppendLine();
                if (entry.FamilyName.StartsWith("⚠", StringComparison.Ordinal))
                {
                    sb.Append("  ").Append(entry.FamilyName).AppendLine();
                    continue;
                }
                sb.Append("  tipos: ")
                    .Append(string.Join(", ", entry.TypeLabels))
                    .AppendLine();
                if (entry.MissingDimensions > 0)
                {
                    sb.Append("  aviso: ")
                        .Append(entry.MissingDimensions)
                        .Append(" pilares sem medidas")
                        .AppendLine();
                }
            }

            return sb.ToString().TrimEnd();
        }

        private static string ShortError(string? error)
        {
            if (string.IsNullOrWhiteSpace(error))
            {
                return "família em falta";
            }

            var text = error.Trim();
            if (text.Length > 72)
            {
                return text.Substring(0, 69) + "...";
            }

            return text;
        }

        private static string ShapeLabel(PillarFamilyShapeKind kind) =>
            kind switch
            {
                PillarFamilyShapeKind.Circular => "Circular",
                PillarFamilyShapeKind.Special => "Especial",
                _ => "Rectangular"
            };
    }
}
