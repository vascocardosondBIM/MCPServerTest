using RevitSketchPoC.StructuralImport.Contracts;
using System;
using System.Linq;

namespace RevitSketchPoC.StructuralImport.Services
{
    public static class StructuralPillarGeorefBuilder
    {
        public static StructuralPillarGeoref BuildForImport(
            StructuralPillarJsonDocument doc,
            StructuralPillarGeoref uiGeoref,
            StructuralPillarAlignment? uiAlignment)
        {
            var georef = CloneGeoref(doc.HasStructuralGeoref ? doc.Georef : uiGeoref);
            ApplyUiOverrides(georef, uiGeoref);

            var alignment = uiAlignment ?? doc.Alignment;
            if (alignment != null && !string.IsNullOrWhiteSpace(alignment.PillarText))
            {
                var anchor = doc.Pillars.FirstOrDefault(p =>
                    p.Text.Equals(alignment.PillarText.Trim(), StringComparison.OrdinalIgnoreCase));
                if (anchor != null)
                {
                    var (ox, oy) = StructuralPillarGeorefCalculator.OriginFromAnchorPillar(
                        anchor,
                        georef,
                        alignment.RevitXm,
                        alignment.RevitYm);
                    georef.OriginXm = ox;
                    georef.OriginYm = oy;
                }
            }

            return georef;
        }

        public static void ApplyJsonAlignmentToGeoref(
            StructuralPillarJsonDocument doc,
            StructuralPillarAlignment alignment)
        {
            if (!doc.HasStructuralGeoref)
            {
                return;
            }

            var anchor = doc.Pillars.FirstOrDefault(p =>
                p.Text.Equals(alignment.PillarText.Trim(), StringComparison.OrdinalIgnoreCase));
            if (anchor == null)
            {
                return;
            }

            var (ox, oy) = StructuralPillarGeorefCalculator.OriginFromAnchorPillar(
                anchor,
                doc.Georef,
                alignment.RevitXm,
                alignment.RevitYm);
            doc.Georef.OriginXm = ox;
            doc.Georef.OriginYm = oy;
        }

        private static void ApplyUiOverrides(StructuralPillarGeoref target, StructuralPillarGeoref ui)
        {
            if (ui.ImageWidthPx > 0)
            {
                target.ImageWidthPx = ui.ImageWidthPx;
            }

            if (ui.ImageHeightPx > 0)
            {
                target.ImageHeightPx = ui.ImageHeightPx;
            }

            if (ui.MetersPerPixel > 0)
            {
                target.MetersPerPixel = ui.MetersPerPixel;
            }

            target.OriginXm = ui.OriginXm;
            target.OriginYm = ui.OriginYm;
            target.YAxisDown = ui.YAxisDown;
            if (ui.ExportDpi > 0)
            {
                target.ExportDpi = ui.ExportDpi;
            }

            if (ui.ScaleDenominator > 0)
            {
                target.ScaleDenominator = ui.ScaleDenominator;
            }
        }

        private static StructuralPillarGeoref CloneGeoref(StructuralPillarGeoref source) =>
            new StructuralPillarGeoref
            {
                OriginXm = source.OriginXm,
                OriginYm = source.OriginYm,
                MetersPerPixel = source.MetersPerPixel,
                ImageWidthPx = source.ImageWidthPx,
                ImageHeightPx = source.ImageHeightPx,
                YAxisDown = source.YAxisDown,
                ExportDpi = source.ExportDpi,
                ScaleDenominator = source.ScaleDenominator,
                CoordinateSpace = source.CoordinateSpace,
                ScaleInferredFromDefaults = source.ScaleInferredFromDefaults
            };
    }
}
