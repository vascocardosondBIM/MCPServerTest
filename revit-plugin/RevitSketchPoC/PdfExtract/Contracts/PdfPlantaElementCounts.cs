using System.Collections.Generic;

namespace RevitSketchPoC.PdfExtract.Contracts
{
    public sealed class PdfPlantaCountsDocument
    {
        public string CountsJsonPath { get; set; } = string.Empty;
        public PdfPlantaElementCounts Counts { get; set; } = new PdfPlantaElementCounts();
        public PdfPlantaColorStatistics Colors { get; set; } = new PdfPlantaColorStatistics();
        public PdfPlantaPixelColorStatistics PixelColors { get; set; } = new PdfPlantaPixelColorStatistics();
        public PdfPlantaColorAssessment ColorAssessment { get; set; } = new PdfPlantaColorAssessment();
        public PdfPlantaColorsExportBundle ColorsExport { get; set; } = new PdfPlantaColorsExportBundle();
        public PdfPlantaTimingReport Timing { get; set; } = new PdfPlantaTimingReport();
        public PdfPlantaTopologySummary Topology { get; set; } = new PdfPlantaTopologySummary();
        public PdfTierProfile? TierProfile { get; set; }
    }

    public sealed class PdfPlantaElementCounts
    {
        public int Lines { get; set; }
        public int Polylines { get; set; }
        public int Beziers { get; set; }
        public int Rectangles { get; set; }
        public int Quads { get; set; }
        public int Hatches { get; set; }
        public int OtherPathCommands { get; set; }
        public int Words { get; set; }
        public int TextBlocks { get; set; }
        public int TextSpans { get; set; }

        public int GeometryTotal =>
            Lines + Polylines + Beziers + Rectangles + Quads + Hatches + OtherPathCommands;

        public int TextTotal => Words + TextBlocks + TextSpans;
        public int GrandTotal => GeometryTotal + TextTotal;
    }

    public sealed class PdfPlantaColorUsage
    {
        public string Hex { get; set; } = string.Empty;
        public int EntityCount { get; set; }
    }

    public sealed class PdfPlantaColorStatistics
    {
        public int DistinctStroke { get; set; }
        public int DistinctFill { get; set; }
        public int DistinctCombined { get; set; }
        public int SignificantColorCount { get; set; }
        public List<PdfPlantaColorUsage> TopStroke { get; set; } = new List<PdfPlantaColorUsage>();
        public List<PdfPlantaColorUsage> TopFill { get; set; } = new List<PdfPlantaColorUsage>();
        public List<PdfPlantaColorUsage> SignificantColors { get; set; } = new List<PdfPlantaColorUsage>();
    }

    public sealed class PdfPlantaPixelColorUsage
    {
        public string Hex { get; set; } = string.Empty;
        public int SampleCount { get; set; }
        public double AreaRatio { get; set; }
        public bool IsSignificant { get; set; }
    }

    public sealed class PdfPlantaPixelColorStatistics
    {
        public string SourceImage { get; set; } = string.Empty;
        public int WidthPx { get; set; }
        public int HeightPx { get; set; }
        public int DistinctCombined { get; set; }
        public int SignificantColorCount { get; set; }
        public bool WorkableByPixels { get; set; }
        public List<PdfPlantaPixelColorUsage> TopColors { get; set; } = new List<PdfPlantaPixelColorUsage>();
    }

    public sealed class PdfPlantaColorAssessment
    {
        public bool WorkableForPlanType { get; set; }
        public bool WorkableByVector { get; set; }
        public bool WorkableByPixels { get; set; }
        public string Rationale { get; set; } = string.Empty;
    }

    public sealed class PdfPlantaColorExportEntry
    {
        public string Hex { get; set; } = string.Empty;
        public string PngRelativePath { get; set; } = string.Empty;
        public int MaskPixels { get; set; }
        public int EntityCount { get; set; }
        public double AreaRatio { get; set; }
        public string RenderMode { get; set; } = string.Empty;
        public List<string> Sources { get; set; } = new List<string>();
        public string DominantSource { get; set; } = string.Empty;
        public double Confidence { get; set; }
    }

    public sealed class PdfPlantaColorExportSummary
    {
        public string RenderMode { get; set; } = string.Empty;
        public int ExportedCount { get; set; }
        public string ByColorDir { get; set; } = string.Empty;
        public string ManifestRelativePath { get; set; } = string.Empty;
        public List<PdfPlantaColorExportEntry> Colors { get; set; } = new List<PdfPlantaColorExportEntry>();
    }

    public sealed class PdfPlantaColorsExportBundle
    {
        public string Schema { get; set; } = string.Empty;
        public string SelectedRunMode { get; set; } = string.Empty;
        public string ModeProfile { get; set; } = string.Empty;
        public PdfPlantaColorExportSummary Vector { get; set; } = new PdfPlantaColorExportSummary();
        public PdfPlantaColorExportSummary Pixels { get; set; } = new PdfPlantaColorExportSummary();
        public PdfPlantaColorExportSummary RasterEmbedded { get; set; } = new PdfPlantaColorExportSummary();
        public PdfPlantaColorExportSummary Composed { get; set; } = new PdfPlantaColorExportSummary();
        public List<PdfPlantaColorSourceEntry> ColorSources { get; set; } = new List<PdfPlantaColorSourceEntry>();
        public PdfPlantaColorExportDiagnostics Diagnostics { get; set; } = new PdfPlantaColorExportDiagnostics();
    }

    public sealed class PdfPlantaColorSourceEntry
    {
        public string Hex { get; set; } = string.Empty;
        public List<string> Sources { get; set; } = new List<string>();
        public int VectorDrawingCount { get; set; }
        public int RasterMaskPixels { get; set; }
        public double RasterAreaRatio { get; set; }
        public string DominantSource { get; set; } = string.Empty;
        public double Confidence { get; set; }
    }

    public sealed class PdfPlantaColorExportDiagnostics
    {
        public string Classification { get; set; } = string.Empty;
        public int VectorColorCount { get; set; }
        public int RasterEmbeddedColorCount { get; set; }
        public int MixedColorCount { get; set; }
        public int VectorOnlyColorCount { get; set; }
        public int RasterOnlyColorCount { get; set; }
        public PdfPlantaEmbeddedImageDiagnostics EmbeddedImages { get; set; } = new PdfPlantaEmbeddedImageDiagnostics();
    }

    public sealed class PdfPlantaEmbeddedImageDiagnostics
    {
        public int ImagesTotal { get; set; }
        public int ImageRectsTotal { get; set; }
        public int ImageRectsIntersectingCrop { get; set; }
        public int MaskPixels { get; set; }
        public double MaskAreaRatio { get; set; }
    }

    public sealed class PdfPlantaTimingStep
    {
        public string Id { get; set; } = string.Empty;
        public string Label { get; set; } = string.Empty;
        public double Ms { get; set; }
    }

    public sealed class PdfPlantaTimingReport
    {
        public double TotalMs { get; set; }
        public string? SlowestStepId { get; set; }
        public List<PdfPlantaTimingStep> Steps { get; set; } = new List<PdfPlantaTimingStep>();
        public List<PdfPlantaTimingStep> HostSteps { get; set; } = new List<PdfPlantaTimingStep>();
    }

    /// <summary>Sinais topológicos informativos (não entram na classificação Tipo 1–7).</summary>
    public sealed class PdfPlantaTopologySummary
    {
        public string Note { get; set; } = string.Empty;
        public PdfPlantaTopologySignal Intersections { get; set; } = new PdfPlantaTopologySignal();
        public PdfPlantaTopologyAdjacentSignal AdjacentEntities { get; set; } = new PdfPlantaTopologyAdjacentSignal();
        public PdfPlantaTopologySignal ContainedIn { get; set; } = new PdfPlantaTopologySignal();
    }

    public sealed class PdfPlantaTopologySignal
    {
        public int Count { get; set; }
        public bool Exists { get; set; }
    }

    public sealed class PdfPlantaTopologyAdjacentSignal
    {
        public int Count { get; set; }
        public int EntitiesWithNeighbors { get; set; }
        public bool Exists { get; set; }
    }
}
