using RevitSketchPoC.PdfExtract.Configuration;
using System.Collections.Generic;

namespace RevitSketchPoC.PdfExtract.Contracts
{
    public sealed class PdfExtractPreviewRequest
    {
        public string PdfPath { get; set; } = string.Empty;
        public int PdfPageNumber { get; set; } = 1;
        public int PreviewDpi { get; set; } = PdfExtractRasterPresets.PreviewDpi;
    }

    public sealed class PdfExtractPreviewResult
    {
        public string OutputRoot { get; set; } = string.Empty;
        public string SessionJsonPath { get; set; } = string.Empty;
        public string PreviewPngPath { get; set; } = string.Empty;
    }

    public sealed class PdfZoneDefinition
    {
        public string Id { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public double[] BboxNorm { get; set; } = { 0, 0, 1, 1 };
    }

    public sealed class PdfZonesExportRequest
    {
        public string OutputRoot { get; set; } = string.Empty;
        public PdfZoneDefinition Planta { get; set; } = new PdfZoneDefinition();
        public PdfZoneDefinition Descricao { get; set; } = new PdfZoneDefinition();
    }

    public sealed class PdfZonesExportResult
    {
        public string ZonesJsonPath { get; set; } = string.Empty;
        public IReadOnlyList<string> ExportedPngPaths { get; set; } = new List<string>();
        public string? PlantaCountsJsonPath { get; set; }
    }
}
