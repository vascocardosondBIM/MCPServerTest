using Newtonsoft.Json.Linq;
using RevitSketchPoC.PdfExtract.Contracts;
using RevitSketchPoC.PdfPlantaLlm.Configuration;
using RevitSketchPoC.PdfPlantaLlm.Services.Pdf;
using RevitSketchPoC.Phase1_VectorExtraction.Utils;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace RevitSketchPoC.PdfPlantaLlm.Services
{
    /// <summary>Exports planta + descrição PNG @ alta resolução (PyMuPDF, não crop do preview 96 DPI).</summary>
    public static class PdfPlantaLlmZoneExportService
    {
        public sealed class ExportResult
        {
            public string ZonesJsonPath { get; set; } = string.Empty;
            public IReadOnlyList<string> ExportedPngPaths { get; set; } = new List<string>();
            public string PlantaPngPath { get; set; } = string.Empty;
            public int ExportDpi { get; set; }
        }

        public static ExportResult Export(
            string outputRoot,
            PdfZoneDefinition planta,
            PdfZoneDefinition descricao,
            string? pythonExecutable = null)
        {
            if (string.IsNullOrWhiteSpace(outputRoot) || !Directory.Exists(outputRoot))
            {
                throw new DirectoryNotFoundException("Output root inválido: " + outputRoot);
            }

            ValidateZone(planta, PdfPlantaLlmArtifactLayout.ZonePlantaId, "Planta");
            ValidateZone(descricao, PdfPlantaLlmArtifactLayout.ZoneDescricaoId, "Descrição");

            PdfPlantaLlmPreviewService.GetPreviewPngPath(outputRoot);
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

            var exportDpi = RunHighDpiZoneExport(outputRoot, planta.BboxNorm, descricao.BboxNorm, pythonExecutable);

            if (!File.Exists(plantaPng) || !File.Exists(descricaoPng))
            {
                throw new FileNotFoundException(
                    "PNGs das zonas não foram criados após export @ " + exportDpi + " DPI.");
            }

            var zonesDoc = new JObject
            {
                ["schema"] = "pdf_planta_llm.zones.v1",
                ["generated_at_utc"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                ["source_preview"] = PdfPlantaLlmArtifactLayout.PreviewPagePng,
                ["preview_dpi"] = session["preview_dpi"] ?? PdfPlantaLlmRasterPresets.PreviewDpi,
                ["zone_export_dpi"] = exportDpi,
                ["zone_export_requested_dpi"] = PdfPlantaLlmRasterPresets.ZoneExportDpi,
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
                ExportDpi = exportDpi,
                ExportedPngPaths = new List<string> { plantaPng, descricaoPng }
            };
        }

        private static int RunHighDpiZoneExport(
            string outputRoot,
            double[] plantaBboxNorm,
            double[] descricaoBboxNorm,
            string? pythonExecutable)
        {
            var requestPath = Path.Combine(outputRoot, PdfPlantaLlmArtifactLayout.ZoneExportRequestFileName);
            var request = new JObject
            {
                ["planta_bbox_norm"] = new JArray(plantaBboxNorm),
                ["descricao_bbox_norm"] = new JArray(descricaoBboxNorm)
            };
            File.WriteAllText(requestPath, request.ToString(Newtonsoft.Json.Formatting.Indented));

            var workDir = Path.Combine(
                Path.GetTempPath(),
                "RevitSketchPoC",
                PdfPlantaLlmArtifactLayout.OutputSubfolder,
                "scripts");
            var scriptPath = PdfPlantaAnalyzeScriptProvider.EnsureScriptOnDisk(workDir);
            var inv = CultureInfo.InvariantCulture;
            var dpi = PdfPlantaLlmRasterPresets.ZoneExportDpi;

            var args =
                "\"" + scriptPath + "\" export_zones \"" + outputRoot + "\" \"" + requestPath + "\" " +
                dpi.ToString(inv);

            PythonProcessRunner.RunReturningStdout(
                args,
                PdfPlantaLlmPythonTimeouts.ZoneExportMs,
                "Falha ao exportar zonas em alta resolução (PyMuPDF). Instala: python -m pip install pymupdf",
                pythonExecutable);

            var metaPath = Path.Combine(outputRoot, PdfPlantaLlmArtifactLayout.ZoneExportMetaFileName);
            if (File.Exists(metaPath))
            {
                var meta = JObject.Parse(File.ReadAllText(metaPath));
                return meta["export_dpi"]?.Value<int>() ?? dpi;
            }

            return dpi;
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
    }
}
