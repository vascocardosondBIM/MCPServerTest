namespace RevitSketchPoC.PdfPlantaLlm.Configuration
{
    /// <summary>
    /// Preview baixo para selecção rápida de zonas; export das zonas em DPI máximo (PyMuPDF).
    /// </summary>
    public static class PdfPlantaLlmRasterPresets
    {
        /// <summary>Preview completo para desenhar retângulos no editor (rápido).</summary>
        public const int PreviewDpi = 96;

        /// <summary>DPI ao exportar zones/planta|descricao/preview.png. 300 = legível para tags P101 no OCR.</summary>
        public const int ZoneExportDpi = 300;
    }
}
