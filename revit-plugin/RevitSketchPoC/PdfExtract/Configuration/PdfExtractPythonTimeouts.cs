namespace RevitSketchPoC.PdfExtract.Configuration
{
    /// <summary>Timeouts para scripts Python (máquinas lentas / PDFs grandes).</summary>
    public static class PdfExtractPythonTimeouts
    {
        public const int PreviewMs = 15 * 60 * 1000;
        public const int PlantaCountsMs = 60 * 60 * 1000;
    }
}
