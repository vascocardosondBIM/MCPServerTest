using RevitSketchPoC.PdfPlantaLlm.Contracts;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitSketchPoC.PdfPlantaLlm.Services
{
    public static class PdfPlantaTagNormalizer
    {
        private static readonly IReadOnlyList<PdfPlantaOcrSubstitutionRule> DefaultSubstitutions =
            new List<PdfPlantaOcrSubstitutionRule>
            {
                new() { From = "I", To = "1" },
                new() { From = "l", To = "1" },
                new() { From = "O", To = "0" },
                new() { From = "o", To = "0" },
                new() { From = "S", To = "5" },
                new() { From = "s", To = "5" }
            };

        public static string Normalize(string text, PdfPlantaPillarTagSpec spec)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return string.Empty;
            }

            var s = text.Trim();
            if (spec.StripSpaces)
            {
                s = new string(s.Where(c => !char.IsWhiteSpace(c)).ToArray());
            }

            if (spec.Uppercase)
            {
                s = s.ToUpperInvariant();
            }

            var rules = spec.OcrSubstitutions.Count > 0 ? spec.OcrSubstitutions : DefaultSubstitutions;
            foreach (var rule in rules)
            {
                if (string.IsNullOrEmpty(rule.From))
                {
                    continue;
                }

                s = s.Replace(rule.From, rule.To ?? string.Empty);
            }

            return s;
        }

        public static IReadOnlyList<PdfPlantaOcrLine> NormalizeLines(
            IReadOnlyList<PdfPlantaOcrLine> lines,
            PdfPlantaPillarTagSpec spec)
        {
            return lines.Select(line => new PdfPlantaOcrLine
            {
                Text = line.Text,
                NormalizedText = Normalize(line.Text, spec),
                Confidence = line.Confidence,
                BboxNorm = line.BboxNorm,
                CenterNorm = line.CenterNorm
            }).ToList();
        }
    }
}
