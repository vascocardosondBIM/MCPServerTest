using RevitSketchPoC.Core.Configuration;
using System;
using System.IO;

namespace RevitSketchPoC.PdfPlantaLlm.Configuration
{
    public static class PdfPlantaLlmPythonPaths
    {
        /// <summary>Python para PaddleOCR (ex. 3.11 com paddlepaddle instalado).</summary>
        public static string ResolveOcr(PluginSettings settings)
        {
            return ResolveExecutable(
                settings?.PythonOcrExecutablePath,
                settings?.PythonExecutablePath,
                "python");
        }

        /// <summary>Python para PyMuPDF/OpenCV (pode ser o mesmo 3.11).</summary>
        public static string ResolveScripts(PluginSettings settings)
        {
            return ResolveExecutable(
                settings?.PythonExecutablePath,
                settings?.PythonOcrExecutablePath,
                "python");
        }

        public static string ResolveExecutable(string? primary, string? fallback, string defaultName)
        {
            var path = FirstNonEmpty(primary, fallback);
            if (string.IsNullOrWhiteSpace(path))
            {
                return defaultName;
            }

            path = path.Trim().Trim('"');
            if (path.Equals("python", StringComparison.OrdinalIgnoreCase))
            {
                return path;
            }

            if (!File.Exists(path))
            {
                throw new FileNotFoundException(
                    "Python configurado em pluginsettings.json não encontrado: " + path +
                    Environment.NewLine +
                    "Define PythonExecutablePath ou PythonOcrExecutablePath para o Python 3.11 onde instalaste paddlepaddle.",
                    path);
            }

            return path;
        }

        private static string? FirstNonEmpty(string? a, string? b)
        {
            if (!string.IsNullOrWhiteSpace(a))
            {
                return a;
            }

            return string.IsNullOrWhiteSpace(b) ? null : b;
        }
    }
}
