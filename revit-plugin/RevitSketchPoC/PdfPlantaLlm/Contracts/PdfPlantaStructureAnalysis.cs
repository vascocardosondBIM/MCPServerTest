using System.Collections.Generic;

namespace RevitSketchPoC.PdfPlantaLlm.Contracts
{
    public sealed class PdfPlantaColorMapEntry
    {
        public string Hex { get; set; } = string.Empty;

        public IReadOnlyList<int> Rgb { get; set; } = new List<int>();

        public string ElementType { get; set; } = string.Empty;

        public string? GeometryHint { get; set; }

        public int ToleranceRgb { get; set; } = 32;
    }

    public sealed class PdfPlantaCvGeometrySummary
    {
        public int Pilares { get; set; }

        public int Vigas { get; set; }

        public int Lajes { get; set; }
    }

    public sealed class PdfPlantaStructureCategory
    {
        public int Count { get; set; }

        public IReadOnlyList<string> Names { get; set; } = new List<string>();
    }

    public sealed class PdfPlantaStructureAnalysis
    {
        public PdfPlantaStructureCategory Pilares { get; set; } = new PdfPlantaStructureCategory();

        public PdfPlantaStructureCategory Vigas { get; set; } = new PdfPlantaStructureCategory();

        public PdfPlantaStructureCategory Lajes { get; set; } = new PdfPlantaStructureCategory();

        public IReadOnlyList<PdfPlantaColorMapEntry> ColorMap { get; set; } = new List<PdfPlantaColorMapEntry>();

        public PdfPlantaCvGeometrySummary? CvGeometry { get; set; }

        public string? ValidationNotes { get; set; }

        public string? RawAssistantText { get; set; }

        public string? Notes { get; set; }
    }
}
