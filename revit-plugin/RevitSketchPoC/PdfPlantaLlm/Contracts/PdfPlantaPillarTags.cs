using System.Collections.Generic;

namespace RevitSketchPoC.PdfPlantaLlm.Contracts
{
    public sealed class PdfPlantaOcrSubstitutionRule
    {
        public string From { get; set; } = string.Empty;

        public string To { get; set; } = string.Empty;
    }

    public sealed class PdfPlantaPillarTagSpec
    {
        public string Prefix { get; set; } = "P";

        public string RegexPattern { get; set; } = @"^P\d{3}$";

        public int? DigitCount { get; set; }

        public bool Uppercase { get; set; } = true;

        public bool StripSpaces { get; set; } = true;

        public IReadOnlyList<PdfPlantaOcrSubstitutionRule> OcrSubstitutions { get; set; } =
            new List<PdfPlantaOcrSubstitutionRule>();

        public IReadOnlyList<string> ExcludeContains { get; set; } = new List<string>();

        public IReadOnlyList<string> Examples { get; set; } = new List<string>();

        public string? Notes { get; set; }
    }

    public sealed class PdfPlantaOcrLine
    {
        public string Text { get; set; } = string.Empty;

        public string NormalizedText { get; set; } = string.Empty;

        public double Confidence { get; set; }

        public IReadOnlyList<double> BboxNorm { get; set; } = new List<double>();

        public IReadOnlyList<double> CenterNorm { get; set; } = new List<double>();
    }

    public sealed class PdfPlantaPillarTag
    {
        public string Id { get; set; } = string.Empty;

        public string RawText { get; set; } = string.Empty;

        public double Confidence { get; set; }

        public IReadOnlyList<double> BboxNorm { get; set; } = new List<double>();

        public IReadOnlyList<double> CenterNorm { get; set; } = new List<double>();
    }

    public sealed class PdfPlantaPillarTagAnalysis
    {
        public PdfPlantaPillarTagSpec TagSpec { get; set; } = new PdfPlantaPillarTagSpec();

        public IReadOnlyList<PdfPlantaOcrLine> OcrLines { get; set; } = new List<PdfPlantaOcrLine>();

        public IReadOnlyList<PdfPlantaPillarTag> FilteredTags { get; set; } = new List<PdfPlantaPillarTag>();

        public int OcrLineCount { get; set; }

        public string? Notes { get; set; }

        public string? RawAssistantText { get; set; }
    }
}
