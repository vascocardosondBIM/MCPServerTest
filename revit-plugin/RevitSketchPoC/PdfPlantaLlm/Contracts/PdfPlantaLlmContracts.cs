namespace RevitSketchPoC.PdfPlantaLlm.Contracts
{
    public sealed class PdfPlantaLlmPreviewRequest
    {
        public string PdfPath { get; set; } = string.Empty;
        public int PdfPageNumber { get; set; } = 1;
        public int PreviewDpi { get; set; } = 96;
    }

    public sealed class PdfPlantaLlmPreviewResult
    {
        public string OutputRoot { get; set; } = string.Empty;
        public string SessionJsonPath { get; set; } = string.Empty;
        public string PreviewPngPath { get; set; } = string.Empty;
    }
}
