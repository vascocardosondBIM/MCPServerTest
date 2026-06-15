using RevitSketchPoC.StructuralImport.Contracts;
using System;

namespace RevitSketchPoC.StructuralImport.Services
{
    public static class StructuralPillarGeorefCalculator
    {
        /// <summary>PDF raster: real metres per pixel from drawing scale and export DPI.</summary>
        public static double MetersPerPixelFromPdfScale(int dpi, int scaleDenominator)
        {
            if (dpi <= 0 || scaleDenominator <= 0)
            {
                throw new InvalidOperationException("DPI e escala (1:N) devem ser > 0.");
            }

            // 1 px = 1/dpi inch on paper; on site = scaleDenominator inches = scaleDenominator * 0.0254 m
            return scaleDenominator * 0.0254 / dpi;
        }

        public static (double cx, double cy) BboxCenterPx(StructuralPillarRecord pillar)
        {
            if (pillar.BboxPx.Count < 4)
            {
                throw new InvalidOperationException("bbox_px inválido.");
            }

            var x0 = pillar.BboxPx[0];
            var y0 = pillar.BboxPx[1];
            var x1 = pillar.BboxPx[2];
            var y1 = pillar.BboxPx[3];
            return ((x0 + x1) / 2.0, (y0 + y1) / 2.0);
        }

        /// <summary>Origem Revit (canto inf. esq. da imagem) para um pilar ficar em (revitXm, revitYm).</summary>
        public static (double originXm, double originYm) OriginFromAnchorPillar(
            StructuralPillarRecord anchorPillar,
            StructuralPillarGeoref georef,
            double revitXm,
            double revitYm)
        {
            var (cx, cy) = BboxCenterPx(anchorPillar);
            var mpp = georef.MetersPerPixel;
            var h = georef.ImageHeightPx;

            if (h <= 0 || mpp <= 0)
            {
                throw new InvalidOperationException("Define image_size_px e metros/pixel antes de alinhar.");
            }

            var originXm = revitXm - cx * mpp;
            double originYm;
            if (georef.YAxisDown)
            {
                originYm = revitYm - (h - cy) * mpp;
            }
            else
            {
                originYm = revitYm - cy * mpp;
            }

            return (originXm, originYm);
        }

        public static double MetersPerPixelFromTwoPillars(
            StructuralPillarRecord a,
            StructuralPillarRecord b,
            double realDistanceMeters)
        {
            if (realDistanceMeters <= 0)
            {
                throw new InvalidOperationException("Distância real deve ser > 0.");
            }

            var (ax, ay) = BboxCenterPx(a);
            var (bx, by) = BboxCenterPx(b);
            var pixelDist = Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay));
            if (pixelDist < 1e-6)
            {
                throw new InvalidOperationException("Os dois pilares têm o mesmo centro em px.");
            }

            return realDistanceMeters / pixelDist;
        }
    }
}
