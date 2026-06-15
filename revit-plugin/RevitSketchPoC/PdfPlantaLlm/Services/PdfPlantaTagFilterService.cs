using RevitSketchPoC.PdfPlantaLlm.Contracts;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace RevitSketchPoC.PdfPlantaLlm.Services
{
    public static class PdfPlantaTagFilterService
    {
        public static IReadOnlyList<PdfPlantaPillarTag> Filter(
            IReadOnlyList<PdfPlantaOcrLine> normalizedLines,
            PdfPlantaPillarTagSpec spec,
            double minConfidence = 0.5)
        {
            if (normalizedLines.Count == 0)
            {
                return new List<PdfPlantaPillarTag>();
            }

            var pattern = spec.RegexPattern;
            if (string.IsNullOrWhiteSpace(pattern))
            {
                pattern = BuildDefaultPattern(spec);
            }

            Regex regex;
            try
            {
                regex = new Regex(pattern, RegexOptions.CultureInvariant);
            }
            catch
            {
                regex = new Regex(BuildDefaultPattern(spec), RegexOptions.CultureInvariant);
            }

            var exclude = spec.ExcludeContains
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x.Trim().ToUpperInvariant())
                .ToList();

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var tags = new List<PdfPlantaPillarTag>();

            foreach (var line in normalizedLines)
            {
                var norm = line.NormalizedText;
                if (string.IsNullOrWhiteSpace(norm) || line.Confidence < minConfidence)
                {
                    continue;
                }

                if (exclude.Any(ex => norm.Contains(ex, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                if (!regex.IsMatch(norm))
                {
                    continue;
                }

                if (!seen.Add(norm))
                {
                    continue;
                }

                tags.Add(new PdfPlantaPillarTag
                {
                    Id = norm,
                    RawText = line.Text,
                    Confidence = line.Confidence,
                    BboxNorm = line.BboxNorm,
                    CenterNorm = line.CenterNorm
                });
            }

            return tags.OrderBy(t => t.Id, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static string BuildDefaultPattern(PdfPlantaPillarTagSpec spec)
        {
            var prefix = string.IsNullOrWhiteSpace(spec.Prefix) ? "P" : spec.Prefix.Trim();
            prefix = Regex.Escape(prefix);
            var digits = spec.DigitCount is > 0 and <= 6 ? spec.DigitCount.Value : 3;
            return "^" + prefix + @"\d{" + digits + "}$";
        }
    }
}
