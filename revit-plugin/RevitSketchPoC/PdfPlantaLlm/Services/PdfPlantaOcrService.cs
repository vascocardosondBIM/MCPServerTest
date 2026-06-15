using Newtonsoft.Json.Linq;
using RevitSketchPoC.PdfPlantaLlm.Configuration;
using RevitSketchPoC.PdfPlantaLlm.Contracts;
using RevitSketchPoC.PdfPlantaLlm.Services.Pdf;
using RevitSketchPoC.Phase1_VectorExtraction.Utils;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RevitSketchPoC.PdfPlantaLlm.Services
{
    public static class PdfPlantaOcrService
    {
        public static IReadOnlyList<PdfPlantaOcrLine> RunOcr(string outputRoot, string? pythonExecutable = null)
        {
            var scriptPath = EnsureScript(outputRoot);
            var args = "\"" + scriptPath + "\" \"" + outputRoot + "\"";
            PythonProcessRunner.RunReturningStdout(
                args,
                PdfPlantaLlmPythonTimeouts.OcrMs,
                "Falha no PaddleOCR na planta. No Python 3.11: python -m pip install paddlepaddle paddleocr opencv-python" +
                Environment.NewLine +
                "Configura PythonOcrExecutablePath em pluginsettings.json (Paddle não suporta Python 3.14).",
                pythonExecutable);

            var path = Path.Combine(outputRoot, PdfPlantaLlmArtifactLayout.OcrRawFileName);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("planta_ocr_raw.json não foi criado.", path);
            }

            return ParseOcrRaw(File.ReadAllText(path));
        }

        public static IReadOnlyList<PdfPlantaOcrLine> ParseOcrRaw(string json)
        {
            var root = JObject.Parse(json);
            var lines = root["lines"] as JArray;
            if (lines == null)
            {
                return new List<PdfPlantaOcrLine>();
            }

            var list = new List<PdfPlantaOcrLine>();
            foreach (var item in lines)
            {
                if (item is not JObject obj)
                {
                    continue;
                }

                list.Add(new PdfPlantaOcrLine
                {
                    Text = obj["text"]?.ToString() ?? string.Empty,
                    Confidence = obj["confidence"]?.Value<double>() ?? 0,
                    BboxNorm = ReadDoubleArray(obj["bbox_norm"]),
                    CenterNorm = ReadDoubleArray(obj["center_norm"])
                });
            }

            return list;
        }

        private static List<double> ReadDoubleArray(JToken? token)
        {
            if (token is not JArray arr)
            {
                return new List<double>();
            }

            return arr.Select(x => x.Value<double>()).ToList();
        }

        private static string EnsureScript(string outputRoot)
        {
            var workDir = Path.Combine(
                Path.GetTempPath(),
                "RevitSketchPoC",
                PdfPlantaLlmArtifactLayout.OutputSubfolder,
                "scripts");
            return PdfPlantaOcrScriptProvider.EnsureScriptOnDisk(workDir);
        }
    }
}
