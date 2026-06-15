using Newtonsoft.Json.Linq;
using RevitSketchPoC.PdfExtract.Configuration;
using RevitSketchPoC.PdfExtract.Services.Pdf;
using RevitSketchPoC.PdfPlantaLlm.Configuration;
using RevitSketchPoC.PdfPlantaLlm.Contracts;
using RevitSketchPoC.Phase1_VectorExtraction.Utils;
using System;
using System.Globalization;
using System.IO;

namespace RevitSketchPoC.PdfPlantaLlm.Services
{
    public static class PdfPlantaLlmPreviewService
    {
        public static PdfPlantaLlmPreviewResult GeneratePreview(PdfPlantaLlmPreviewRequest request)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            if (string.IsNullOrWhiteSpace(request.PdfPath) || !File.Exists(request.PdfPath))
            {
                throw new FileNotFoundException("PDF não encontrado.", request.PdfPath);
            }

            if (request.PdfPageNumber < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(request.PdfPageNumber));
            }

            var dpi = request.PreviewDpi > 0
                ? request.PreviewDpi
                : PdfPlantaLlmRasterPresets.PreviewDpi;

            var pdfName = Path.GetFileNameWithoutExtension(request.PdfPath) ?? "document";
            foreach (var c in Path.GetInvalidFileNameChars())
            {
                pdfName = pdfName.Replace(c, '_');
            }

            var stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            var outputRoot = Path.Combine(
                Path.GetTempPath(),
                "RevitSketchPoC",
                PdfPlantaLlmArtifactLayout.OutputSubfolder,
                pdfName + "_page" + request.PdfPageNumber + "_" + stamp);
            Directory.CreateDirectory(outputRoot);

            var workDir = Path.Combine(
                Path.GetTempPath(),
                "RevitSketchPoC",
                PdfPlantaLlmArtifactLayout.OutputSubfolder,
                "scripts");
            var scriptPath = PdfPreviewScriptProvider.EnsureScriptOnDisk(workDir);
            var inv = CultureInfo.InvariantCulture;

            var args =
                "\"" + scriptPath + "\" " +
                "\"" + request.PdfPath + "\" " +
                "\"" + outputRoot + "\" " +
                request.PdfPageNumber.ToString(inv) + " " +
                dpi.ToString(inv);

            PythonProcessRunner.RunReturningStdout(
                args,
                PdfExtractPythonTimeouts.PreviewMs,
                "Falha ao gerar preview do PDF (PyMuPDF).",
                request.PythonExecutablePath);

            var previewPath = Path.Combine(outputRoot, PdfPlantaLlmArtifactLayout.PreviewPagePng);
            var sessionPath = Path.Combine(outputRoot, PdfPlantaLlmArtifactLayout.SessionFileName);

            if (!File.Exists(previewPath))
            {
                throw new FileNotFoundException("Preview PNG não foi criado.", previewPath);
            }

            if (!File.Exists(sessionPath))
            {
                throw new FileNotFoundException("session.json não foi criado.", sessionPath);
            }

            return new PdfPlantaLlmPreviewResult
            {
                OutputRoot = outputRoot,
                SessionJsonPath = sessionPath,
                PreviewPngPath = previewPath
            };
        }

        public static string GetPreviewPngPath(string outputRoot)
        {
            var path = Path.Combine(outputRoot, PdfPlantaLlmArtifactLayout.PreviewPagePng);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("Preview PNG não encontrado. Gera o preview primeiro.", path);
            }

            return path;
        }

        public static JObject ReadSession(string outputRoot)
        {
            var path = Path.Combine(outputRoot, PdfPlantaLlmArtifactLayout.SessionFileName);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("session.json em falta.", path);
            }

            return JObject.Parse(File.ReadAllText(path));
        }
    }
}
