using RevitSketchPoC.StructuralImport.Contracts;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace RevitSketchPoC.StructuralImport.Services
{
    public static class StructuralPillarSectionParser
    {
        private static readonly Regex SectionRegex = new Regex(
            @"^(?<a>\d+(?:\.\d+)?)\s*[/xX×]\s*(?<b>\d+(?:\.\d+)?)$",
            RegexOptions.CultureInvariant);

        public static bool TryParse(string? section, out double dimA, out double dimB)
        {
            dimA = dimB = 0;
            if (string.IsNullOrWhiteSpace(section))
            {
                return false;
            }

            var m = SectionRegex.Match(section.Trim());
            if (!m.Success)
            {
                return false;
            }

            dimA = double.Parse(m.Groups["a"].Value, CultureInfo.InvariantCulture);
            dimB = double.Parse(m.Groups["b"].Value, CultureInfo.InvariantCulture);
            return dimA > 0 && dimB > 0;
        }

        public static (double widthCm, double depthCm) ToCentimeters(double dimA, double dimB)
        {
            // Valores típicos em plantas PT: 75/25 = 75 cm × 25 cm; 239/25 idem.
            var max = Math.Max(dimA, dimB);
            var min = Math.Min(dimA, dimB);
            if (max <= 3.0)
            {
                return (max * 100.0, min * 100.0);
            }

            return (max, min);
        }

        public static bool TypeNameMatchesSection(string typeName, double widthCm, double depthCm)
        {
            var numbers = Regex.Matches(typeName ?? string.Empty, @"\d+(?:\.\d+)?")
                .Cast<Match>()
                .Select(x => double.Parse(x.Value, CultureInfo.InvariantCulture))
                .OrderByDescending(x => x)
                .ToList();
            if (numbers.Count < 2)
            {
                return false;
            }

            var w = Math.Max(widthCm, depthCm);
            var d = Math.Min(widthCm, depthCm);
            var n0 = numbers[0];
            var n1 = numbers[1];
            return Math.Abs(n0 - w) <= 2.0 && Math.Abs(n1 - d) <= 2.0;
        }

        private static readonly Regex DiameterRegex = new Regex(
            @"^(?:Ø|O|D|d)?\s*(?<d>\d+(?:\.\d+)?)\s*(?:cm|mm|m)?$",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        public static bool TryParseDiameter(string? section, out double diameterM)
        {
            diameterM = 0;
            if (string.IsNullOrWhiteSpace(section))
            {
                return false;
            }

            var s = section.Trim();
            var m = DiameterRegex.Match(s);
            if (!m.Success)
            {
                return false;
            }

            var v = double.Parse(m.Groups["d"].Value, CultureInfo.InvariantCulture);
            if (v <= 0)
            {
                return false;
            }

            if (s.IndexOf("mm", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                diameterM = v / 1000.0;
            }
            else if (s.IndexOf("m", StringComparison.OrdinalIgnoreCase) >= 0 &&
                     s.IndexOf("mm", StringComparison.OrdinalIgnoreCase) < 0)
            {
                diameterM = v;
            }
            else if (v <= 3.0)
            {
                diameterM = v;
            }
            else
            {
                diameterM = v / 100.0;
            }

            return diameterM > 0;
        }
    }
}
