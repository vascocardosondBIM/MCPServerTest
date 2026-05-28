using Newtonsoft.Json.Linq;
using RevitSketchPoC.PdfExtract.Contracts;
using RevitSketchPoC.PdfExtract.Services;
using RevitSketchPoC.PdfPlantaLlm.Configuration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;

namespace RevitSketchPoC.PdfPlantaLlm.Services
{
    /// <summary>Exports planta + descrição PNG crops (same logic as PdfExtract, PdfPlantaLlm zones index).</summary>
    public static class PdfPlantaLlmZoneExportService
    {
        public sealed class ExportResult
        {
            public string ZonesJsonPath { get; set; } = string.Empty;
            public IReadOnlyList<string> ExportedPngPaths { get; set; } = new List<string>();
            public string PlantaPngPath { get; set; } = string.Empty;
        }

        public static ExportResult Export(string outputRoot, PdfZoneDefinition planta, PdfZoneDefinition descricao)
        {
            if (string.IsNullOrWhiteSpace(outputRoot) || !Directory.Exists(outputRoot))
            {
                throw new DirectoryNotFoundException("Output root inválido: " + outputRoot);
            }

            ValidateZone(planta, PdfPlantaLlmArtifactLayout.ZonePlantaId, "Planta");
            ValidateZone(descricao, PdfPlantaLlmArtifactLayout.ZoneDescricaoId, "Descrição");

            var previewPath = PdfPlantaLlmPreviewService.GetPreviewPngPath(outputRoot);
            var session = PdfPlantaLlmPreviewService.ReadSession(outputRoot);
            var page = session["page"] as JObject;

            var plantaDir = Path.Combine(
                outputRoot,
                PdfPlantaLlmArtifactLayout.ZonesRootDir,
                PdfPlantaLlmArtifactLayout.ZonePlantaId);
            var descricaoDir = Path.Combine(
                outputRoot,
                PdfPlantaLlmArtifactLayout.ZonesRootDir,
                PdfPlantaLlmArtifactLayout.ZoneDescricaoId);
            Directory.CreateDirectory(plantaDir);
            Directory.CreateDirectory(descricaoDir);

            var plantaPng = Path.Combine(plantaDir, PdfPlantaLlmArtifactLayout.ZonePreviewPng);
            var descricaoPng = Path.Combine(descricaoDir, PdfPlantaLlmArtifactLayout.ZonePreviewPng);

            CropPreviewToRegion(previewPath, planta.BboxNorm, plantaPng);
            CropPreviewToRegion(previewPath, descricao.BboxNorm, descricaoPng);

            var zonesDoc = new JObject
            {
                ["schema"] = "pdf_planta_llm.zones.v1",
                ["generated_at_utc"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                ["source_preview"] = PdfPlantaLlmArtifactLayout.PreviewPagePng,
                ["page"] = page ?? new JObject(),
                ["zones"] = new JArray
                {
                    ZoneToJson(planta),
                    ZoneToJson(descricao)
                }
            };

            var zonesPath = Path.Combine(outputRoot, PdfPlantaLlmArtifactLayout.ZonesIndexFileName);
            File.WriteAllText(zonesPath, zonesDoc.ToString(Newtonsoft.Json.Formatting.Indented));

            return new ExportResult
            {
                ZonesJsonPath = zonesPath,
                PlantaPngPath = plantaPng,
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

        private static JObject ZoneToJson(PdfZoneDefinition zone)
        {
            return new JObject
            {
                ["id"] = zone.Id,
                ["label"] = zone.Label,
                ["bbox_norm"] = new JArray(zone.BboxNorm),
                ["preview_png"] = PdfPlantaLlmArtifactLayout.ZonePreviewPng,
                ["output_dir"] = Path.Combine(
                    PdfPlantaLlmArtifactLayout.ZonesRootDir,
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
