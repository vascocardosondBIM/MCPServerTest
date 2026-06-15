using Newtonsoft.Json.Linq;
using RevitSketchPoC.PdfPlantaLlm.Configuration;
using RevitSketchPoC.PdfPlantaLlm.Contracts;
using RevitSketchPoC.PdfPlantaLlm.Services.Pdf;
using RevitSketchPoC.Phase1_VectorExtraction.Utils;
using System;
using System.Globalization;
using System.IO;

namespace RevitSketchPoC.PdfPlantaLlm.Services
{
    public static class PdfPlantaColorPipelineService
    {
        public static string RunPaletteExtraction(string outputRoot)
        {
            var scriptPath = EnsureScript(outputRoot);
            var args = "\"" + scriptPath + "\" palette \"" + outputRoot + "\"";
            PythonProcessRunner.RunReturningStdout(
                args,
                PdfPlantaLlmPythonTimeouts.PaletteMs,
                "Falha ao extrair paleta de cores (PyMuPDF/OpenCV).");

            var palettePath = Path.Combine(outputRoot, PdfPlantaLlmArtifactLayout.ColorPaletteFileName);
            if (!File.Exists(palettePath))
            {
                throw new FileNotFoundException("planta_color_palette.json não foi criado.", palettePath);
            }

            return palettePath;
        }

        public static string RunGeometryExtraction(string outputRoot)
        {
            var scriptPath = EnsureScript(outputRoot);
            var args = "\"" + scriptPath + "\" geometry \"" + outputRoot + "\"";
            PythonProcessRunner.RunReturningStdout(
                args,
                PdfPlantaLlmPythonTimeouts.GeometryMs,
                "Falha na extração OpenCV (instala opencv-python numpy).");

            var geometryPath = Path.Combine(outputRoot, PdfPlantaLlmArtifactLayout.CvGeometryFileName);
            if (!File.Exists(geometryPath))
            {
                throw new FileNotFoundException("planta_cv_geometry.json não foi criado.", geometryPath);
            }

            return geometryPath;
        }

        public static string ReadPaletteJsonForLlm(string outputRoot)
        {
            var path = Path.Combine(outputRoot, PdfPlantaLlmArtifactLayout.ColorPaletteFileName);
            if (!File.Exists(path))
            {
                return "{}";
            }

            var text = File.ReadAllText(path);
            if (text.Length > 12000)
            {
                var root = JObject.Parse(text);
                var colors = root["colors"] as JArray;
                if (colors != null && colors.Count > 20)
                {
                    var trimmed = new JArray();
                    for (var i = 0; i < 20; i++)
                    {
                        trimmed.Add(colors[i]);
                    }

                    root["colors"] = trimmed;
                    root["truncated"] = true;
                }

                return root.ToString(Newtonsoft.Json.Formatting.None);
            }

            return text;
        }

        public static void SaveColorMap(string outputRoot, JArray colorMap, JObject? paletteRoot)
        {
            var doc = new JObject
            {
                ["schema"] = "pdf_planta_llm.color_map.v1",
                ["generated_at_utc"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                ["color_map"] = colorMap,
                ["palette"] = paletteRoot ?? new JObject()
            };
            var path = Path.Combine(outputRoot, PdfPlantaLlmArtifactLayout.ColorMapFileName);
            File.WriteAllText(path, doc.ToString(Newtonsoft.Json.Formatting.Indented));
        }

        public static PdfPlantaCvGeometrySummary? TryLoadCvSummary(string outputRoot)
        {
            var path = Path.Combine(outputRoot, PdfPlantaLlmArtifactLayout.CvGeometryFileName);
            if (!File.Exists(path))
            {
                return null;
            }

            var root = JObject.Parse(File.ReadAllText(path));
            var counts = root["counts"] as JObject;
            if (counts == null)
            {
                return new PdfPlantaCvGeometrySummary
                {
                    Pilares = (root["pilares"] as JArray)?.Count ?? 0,
                    Vigas = (root["vigas"] as JArray)?.Count ?? 0,
                    Lajes = (root["lajes"] as JArray)?.Count ?? 0
                };
            }

            return new PdfPlantaCvGeometrySummary
            {
                Pilares = counts["pilares"]?.Value<int>() ?? 0,
                Vigas = counts["vigas"]?.Value<int>() ?? 0,
                Lajes = counts["lajes"]?.Value<int>() ?? 0
            };
        }

        private static string EnsureScript(string outputRoot)
        {
            var workDir = Path.Combine(
                Path.GetTempPath(),
                "RevitSketchPoC",
                PdfPlantaLlmArtifactLayout.OutputSubfolder,
                "scripts");
            return PdfPlantaAnalyzeScriptProvider.EnsureScriptOnDisk(workDir);
        }
    }
}
