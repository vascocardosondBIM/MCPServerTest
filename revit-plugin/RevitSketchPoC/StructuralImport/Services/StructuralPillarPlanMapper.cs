using RevitSketchPoC.StructuralImport.Contracts;
using System;

namespace RevitSketchPoC.StructuralImport.Services
{
    public static class StructuralPillarPlanMapper
    {
        public static (double xMeters, double yMeters) BboxCenterToPlanMeters(
            StructuralPillarRecord pillar,
            StructuralPillarGeoref georef)
        {
            double cx;
            double cy;
            if (pillar.CenterPx.Count >= 2)
            {
                cx = pillar.CenterPx[0];
                cy = pillar.CenterPx[1];
            }
            else
            {
                if (pillar.BboxPx.Count < 4)
                {
                    throw new InvalidOperationException("bbox_px inválido para \"" + pillar.Text + "\".");
                }

                cx = (pillar.BboxPx[0] + pillar.BboxPx[2]) / 2.0;
                cy = (pillar.BboxPx[1] + pillar.BboxPx[3]) / 2.0;
            }

            if (georef.ImageWidthPx <= 0 || georef.ImageHeightPx <= 0)
            {
                throw new InvalidOperationException(
                    "Define largura/altura da imagem (px) para converter bbox_px em metros.");
            }

            if (georef.MetersPerPixel <= 0)
            {
                throw new InvalidOperationException("meters_per_pixel deve ser > 0.");
            }

            var xM = georef.OriginXm + cx * georef.MetersPerPixel;
            double yM;
            if (georef.YAxisDown)
            {
                yM = georef.OriginYm + (georef.ImageHeightPx - cy) * georef.MetersPerPixel;
            }
            else
            {
                yM = georef.OriginYm + cy * georef.MetersPerPixel;
            }

            return (xM, yM);
        }

        public static (double xMeters, double yMeters) PixelToPlanMeters(
            double px,
            double py,
            StructuralPillarGeoref georef)
        {
            if (georef.ImageWidthPx <= 0 || georef.ImageHeightPx <= 0)
            {
                throw new InvalidOperationException("image_size_px inválido para converter coordenadas.");
            }

            if (georef.MetersPerPixel <= 0)
            {
                throw new InvalidOperationException("meters_per_pixel deve ser > 0.");
            }

            var xM = georef.OriginXm + px * georef.MetersPerPixel;
            var yM = georef.YAxisDown
                ? georef.OriginYm + (georef.ImageHeightPx - py) * georef.MetersPerPixel
                : georef.OriginYm + py * georef.MetersPerPixel;
            return (xM, yM);
        }
    }
}
