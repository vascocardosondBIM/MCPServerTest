using System;
using System.IO;
using System.Reflection;
using System.Text;

namespace RevitSketchPoC.PdfPlantaLlm.Services.Pdf
{
    public static class PdfPlantaAnalyzeScriptProvider
    {
        private const string EmbeddedScriptName =
            "RevitSketchPoC.PdfPlantaLlm.Scripts.pdf_planta_analyze.py";

        public static string EnsureScriptOnDisk(string workDir)
        {
            Directory.CreateDirectory(workDir);
            var scriptPath = Path.Combine(workDir, "pdf_planta_analyze.py");
            File.WriteAllText(scriptPath, LoadScript(), Encoding.UTF8);
            return scriptPath;
        }

        private static string LoadScript()
        {
            var assembly = Assembly.GetExecutingAssembly();
            using var stream = assembly.GetManifestResourceStream(EmbeddedScriptName);
            if (stream != null)
            {
                using var reader = new StreamReader(stream, Encoding.UTF8);
                return reader.ReadToEnd();
            }

            var baseDir = Path.GetDirectoryName(assembly.Location) ?? AppDomain.CurrentDomain.BaseDirectory;
            var sibling = Path.Combine(baseDir, "PdfPlantaLlm", "Scripts", "pdf_planta_analyze.py");
            if (!File.Exists(sibling))
            {
                sibling = Path.Combine(baseDir, "Scripts", "pdf_planta_analyze.py");
            }

            if (File.Exists(sibling))
            {
                return File.ReadAllText(sibling, Encoding.UTF8);
            }

            throw new InvalidOperationException(
                "Script pdf_planta_analyze.py não encontrado (embedded resource ou pasta Scripts).");
        }
    }
}
