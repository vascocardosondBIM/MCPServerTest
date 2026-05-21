using System.Collections.Generic;

namespace RevitSketchPoC.PdfExtract.Contracts
{
    public sealed class PdfPlantaCountsDocument
    {
        public string CountsJsonPath { get; set; } = string.Empty;
        public PdfPlantaElementCounts Counts { get; set; } = new PdfPlantaElementCounts();
        public PdfPlantaColorStatistics Colors { get; set; } = new PdfPlantaColorStatistics();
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
        public List<PdfPlantaColorUsage> TopStroke { get; set; } = new List<PdfPlantaColorUsage>();
        public List<PdfPlantaColorUsage> TopFill { get; set; } = new List<PdfPlantaColorUsage>();
    }
}
