using Autodesk.Revit.DB;
using RevitSketchPoC.StructuralImport.Contracts;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitSketchPoC.StructuralImport.Services
{
    public static class StructuralPillarTypeResolver
    {
        public static double? ResolveRotationDeg(StructuralPillarRecord pillar)
        {
            if (pillar.RotationDeg.HasValue && Math.Abs(pillar.RotationDeg.Value) > 1e-6)
            {
                return pillar.RotationDeg.Value;
            }

            var bbox = pillar.GeometryBboxPx.Count >= 4
                ? pillar.GeometryBboxPx
                : pillar.BboxPx;
            if (bbox.Count < 4)
            {
                return null;
            }

            var w = Math.Abs(bbox[2] - bbox[0]);
            var h = Math.Abs(bbox[3] - bbox[1]);
            if (w <= 1e-6 || h <= 1e-6)
            {
                return null;
            }

            if (w / h >= 1.35)
            {
                return 0;
            }

            if (h / w >= 1.35)
            {
                return 90;
            }

            return null;
        }

        public static StructuralPillarRecord ForPlacement(StructuralPillarRecord pillar)
        {
            if (pillar.GeometryBboxPx.Count < 4 && pillar.CenterPx.Count < 2)
            {
                return pillar;
            }

            return new StructuralPillarRecord
            {
                Text = pillar.Text,
                Confidence = pillar.Confidence,
                FilterLabel = pillar.FilterLabel,
                BboxPx = pillar.GeometryBboxPx.Count >= 4 ? pillar.GeometryBboxPx : pillar.BboxPx,
                CenterPx = pillar.CenterPx,
                GeometryBboxPx = pillar.GeometryBboxPx,
                RotationDeg = pillar.RotationDeg,
                Shape = pillar.Shape,
                Section = pillar.Section,
                PillarTypeName = pillar.PillarTypeName,
                SectionWidthM = pillar.SectionWidthM,
                SectionDepthM = pillar.SectionDepthM,
                DiameterM = pillar.DiameterM
            };
        }

        public static List<FamilySymbol> CollectColumnSymbols(Document doc)
        {
            return new FilteredElementCollector(doc)
                .OfCategory(BuiltInCategory.OST_StructuralColumns)
                .OfClass(typeof(FamilySymbol))
                .Cast<FamilySymbol>()
                .Concat(
                    new FilteredElementCollector(doc)
                        .OfCategory(BuiltInCategory.OST_Columns)
                        .OfClass(typeof(FamilySymbol))
                        .Cast<FamilySymbol>())
                .GroupBy(s => s.Id.IntegerValue)
                .Select(g => g.First())
                .ToList();
        }

        public static bool IsCircularPillar(StructuralPillarRecord pillar)
        {
            var shape = (pillar.Shape ?? string.Empty).Trim().ToLowerInvariant();
            if (shape is "round" or "circular" or "circle")
            {
                return true;
            }

            return IsCircularLabel(pillar.Text);
        }

        public static string ResolveFamilyName(StructuralPillarRecord pillar, StructuralPillarImportOptions options)
        {
            if (IsCircularPillar(pillar))
            {
                return options.CircularFamilyName?.Trim() ?? string.Empty;
            }

            return options.RectangularFamilyName?.Trim() ?? string.Empty;
        }

        private static bool IsCircularLabel(string text)
        {
            var t = text.Trim().ToUpperInvariant();
            return t.StartsWith("PC", StringComparison.Ordinal) ||
                   t.Contains("CIRC", StringComparison.Ordinal);
        }
    }
}
