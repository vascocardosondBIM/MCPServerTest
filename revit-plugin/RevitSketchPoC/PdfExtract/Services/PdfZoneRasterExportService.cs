using Newtonsoft.Json.Linq;
using RevitSketchPoC.PdfExtract.Configuration;
using RevitSketchPoC.PdfExtract.Contracts;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;

namespace RevitSketchPoC.PdfExtract.Services
{
    public static class PdfZoneRasterExportService
    {
        public static PdfZonesExportResult Export(PdfZonesExportRequest request)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            if (string.IsNullOrWhiteSpace(request.OutputRoot) || !Directory.Exists(request.OutputRoot))
            {
                throw new DirectoryNotFoundException("Output root inválido: " + request.OutputRoot);
            }

            ValidateZone(request.Planta, PdfExtractArtifactLayout.ZonePlantaId, "Planta");
            ValidateZone(request.Descricao, PdfExtractArtifactLayout.ZoneDescricaoId, "Descrição");

            var previewPath = PdfExtractPreviewService.GetPreviewPngPath(request.OutputRoot);
            var session = PdfExtractPreviewService.ReadSession(request.OutputRoot);
            var page = session["page"] as JObject;

            var plantaDir = Path.Combine(
                request.OutputRoot,
                PdfExtractArtifactLayout.ZonesRootDir,
                PdfExtractArtifactLayout.ZonePlantaId);
            var descricaoDir = Path.Combine(
                request.OutputRoot,
                PdfExtractArtifactLayout.ZonesRootDir,
                PdfExtractArtifactLayout.ZoneDescricaoId);
            Directory.CreateDirectory(plantaDir);
            Directory.CreateDirectory(descricaoDir);

            var plantaPng = Path.Combine(plantaDir, PdfExtractArtifactLayout.ZonePreviewPng);
            var descricaoPng = Path.Combine(descricaoDir, PdfExtractArtifactLayout.ZonePreviewPng);

            CropPreviewToRegion(previewPath, request.Planta.BboxNorm, plantaPng);
            CropPreviewToRegion(previewPath, request.Descricao.BboxNorm, descricaoPng);

            var zonesDoc = new JObject
            {
                ["schema"] = "pdf_extract.zones.v1",
                ["generated_at_utc"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                ["source_preview"] = PdfExtractArtifactLayout.PreviewPagePng,
                ["page"] = page ?? new JObject(),
                ["zones"] = new JArray
                {
                    ZoneToJson(request.Planta, plantaPng),
                    ZoneToJson(request.Descricao, descricaoPng)
                }
            };

            var zonesPath = Path.Combine(request.OutputRoot, PdfExtractArtifactLayout.ZonesIndexFileName);
            File.WriteAllText(zonesPath, zonesDoc.ToString(Newtonsoft.Json.Formatting.Indented));

            return new PdfZonesExportResult
            {
                ZonesJsonPath = zonesPath,
                ExportedPngPaths = new List<string> { plantaPng, descricaoPng }
            };
        }

        private static void ValidateZone(PdfZoneDefinition zone, string expectedId, string label)
        {
            if (zone == null || zone.BboxNorm == null || zone.BboxNorm.Length < 4)
            {
                throw new InvalidOperationException("Define a zona «" + label + "» antes de exportar.");
            }

            if (zone.BboxNorm[2] - zone.BboxNorm[0] < 0.01 || zone.BboxNorm[3] - zone.BboxNorm[1] < 0.01)
            {
                throw new InvalidOperationException("A zona «" + label + "» é demasiado pequena.");
            }

            zone.Id = expectedId;
            zone.Label = label;
        }

        private static JObject ZoneToJson(PdfZoneDefinition zone, string pngPath)
        {
            return new JObject
            {
                ["id"] = zone.Id,
                ["label"] = zone.Label,
                ["bbox_norm"] = new JArray(zone.BboxNorm),
                ["preview_png"] = PdfExtractArtifactLayout.ZonePreviewPng,
                ["output_dir"] = Path.Combine(
                    PdfExtractArtifactLayout.ZonesRootDir,
                    zone.Id).Replace('\\', '/')
            };
        }

        private static void CropPreviewToRegion(string previewPath, double[] norm, string destPath)
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(previewPath, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();

            var w = bitmap.PixelWidth;
            var h = bitmap.PixelHeight;
            var x0 = (int)Math.Floor(Clamp01(norm[0]) * w);
            var y0 = (int)Math.Floor(Clamp01(norm[1]) * h);
            var x1 = (int)Math.Ceiling(Clamp01(norm[2]) * w);
            var y1 = (int)Math.Ceiling(Clamp01(norm[3]) * h);
            x1 = Math.Max(x1, x0 + 1);
            y1 = Math.Max(y1, y0 + 1);
            x1 = Math.Min(x1, w);
            y1 = Math.Min(y1, h);

            var crop = new CroppedBitmap(bitmap, new Int32Rect(x0, y0, x1 - x0, y1 - y0));
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(crop));
            Directory.CreateDirectory(Path.GetDirectoryName(destPath) ?? string.Empty);
            using var stream = File.Create(destPath);
            encoder.Save(stream);
        }

        private static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;
    }
}
