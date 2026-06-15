using RevitSketchPoC.StructuralImport.Contracts;
using System;
using System.Linq;

namespace RevitSketchPoC.StructuralImport.Services
{
    public static class StructuralPillarDimensionResolver
    {
        private const double MinGeometrySideM = 0.08;
        private const double MaxGeometrySideM = 3.0;
        private const double LabelAspectMax = 2.2;

        public static bool TryResolve(
            StructuralPillarRecord pillar,
            StructuralPillarGeoref georef,
            out StructuralPillarSectionSpec spec,
            out string? failureReason)
        {
            spec = new StructuralPillarSectionSpec();
            failureReason = null;

            var isCircular = StructuralPillarTypeResolver.IsCircularPillar(pillar);
            spec.IsCircular = isCircular;

            if (TryFromExplicitMeters(pillar, isCircular, out spec))
            {
                return true;
            }

            if (!string.IsNullOrWhiteSpace(pillar.Section))
            {
                if (isCircular &&
                    StructuralPillarSectionParser.TryParseDiameter(pillar.Section, out var diaM))
                {
                    spec = new StructuralPillarSectionSpec
                    {
                        IsCircular = true,
                        DiameterM = diaM,
                        Source = "section"
                    };
                    return true;
                }

                if (!isCircular &&
                    StructuralPillarSectionParser.TryParse(pillar.Section, out var a, out var b))
                {
                    var (wCm, dCm) = StructuralPillarSectionParser.ToCentimeters(a, b);
                    spec = new StructuralPillarSectionSpec
                    {
                        IsCircular = false,
                        WidthM = wCm / 100.0,
                        DepthM = dCm / 100.0,
                        Source = "section"
                    };
                    return true;
                }
            }

            if (TryFromGeometryBbox(pillar, georef, isCircular, out spec))
            {
                return true;
            }

            failureReason =
                "Sem medidas — adiciona section (ex. 75/25), geometry_bbox_px ou section_width_m/depth_m no JSON.";
            return false;
        }

        private static bool TryFromExplicitMeters(
            StructuralPillarRecord pillar,
            bool isCircular,
            out StructuralPillarSectionSpec spec)
        {
            spec = new StructuralPillarSectionSpec();

            if (isCircular && pillar.DiameterM is > 0)
            {
                spec = new StructuralPillarSectionSpec
                {
                    IsCircular = true,
                    DiameterM = pillar.DiameterM.Value,
                    Source = "diameter_m"
                };
                return true;
            }

            if (isCircular && pillar.SectionWidthM is > 0)
            {
                var w = pillar.SectionWidthM.Value;
                var d = pillar.SectionDepthM is > 0 ? pillar.SectionDepthM.Value : w;
                spec = new StructuralPillarSectionSpec
                {
                    IsCircular = true,
                    DiameterM = (w + d) / 2.0,
                    Source = "section_m"
                };
                return true;
            }

            if (pillar.SectionWidthM is > 0 && pillar.SectionDepthM is > 0)
            {
                var w = Math.Max(pillar.SectionWidthM.Value, pillar.SectionDepthM.Value);
                var d = Math.Min(pillar.SectionWidthM.Value, pillar.SectionDepthM.Value);
                spec = new StructuralPillarSectionSpec
                {
                    IsCircular = false,
                    WidthM = w,
                    DepthM = d,
                    Source = "section_m"
                };
                return true;
            }

            return false;
        }

        private static bool TryFromGeometryBbox(
            StructuralPillarRecord pillar,
            StructuralPillarGeoref georef,
            bool isCircular,
            out StructuralPillarSectionSpec spec)
        {
            spec = new StructuralPillarSectionSpec();
            var bbox = pillar.GeometryBboxPx.Count >= 4
                ? pillar.GeometryBboxPx
                : pillar.BboxPx;
            if (bbox.Count < 4 || georef.MetersPerPixel <= 0)
            {
                return false;
            }

            var wPx = Math.Abs(bbox[2] - bbox[0]);
            var hPx = Math.Abs(bbox[3] - bbox[1]);
            if (wPx <= 1e-6 || hPx <= 1e-6)
            {
                return false;
            }

            var wM = wPx * georef.MetersPerPixel;
            var hM = hPx * georef.MetersPerPixel;
            var max = Math.Max(wM, hM);
            var min = Math.Min(wM, hM);

            if (max < MinGeometrySideM || max > MaxGeometrySideM)
            {
                return false;
            }

            var aspect = max / Math.Max(min, 1e-9);
            if (aspect > LabelAspectMax && min < 0.12)
            {
                return false;
            }

            if (isCircular)
            {
                spec = new StructuralPillarSectionSpec
                {
                    IsCircular = true,
                    DiameterM = (wM + hM) / 2.0,
                    Source = "geometry_bbox_px"
                };
                return spec.IsValid;
            }

            spec = new StructuralPillarSectionSpec
            {
                IsCircular = false,
                WidthM = max,
                DepthM = min,
                Source = "geometry_bbox_px"
            };
            return spec.IsValid;
        }
    }
}
