using Autodesk.Revit.DB;
using RevitSketchPoC.RevitOperations.Shared;
using RevitSketchPoC.StructuralImport.Contracts;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace RevitSketchPoC.StructuralImport.Services
{
    /// <summary>
    /// Aplica medidas de secção em tipos de coluna — só parâmetros explícitos (b/h/Ø),
    /// sem heurísticas agressivas que corrompem famílias SOE ou altura da coluna.
    /// </summary>
    public static class StructuralPillarSectionDimensionApplier
    {
        private const double DimensionMatchToleranceM = 0.015;
        private const double MaxSectionDimensionM = 3.0;

        private static readonly string[] RectWidthExact = { "b", "B" };
        private static readonly string[] RectWidthPartial = { "Largura", "Width", "Section Width" };

        private static readonly string[] RectDepthExact = { "h", "H" };
        private static readonly string[] RectDepthPartial = { "Profundidade", "Depth", "Section Depth", "Section Height" };

        private static readonly string[] DiameterExact = { "d", "D", "Ø" };
        private static readonly string[] DiameterPartial = { "Diâmetro", "Diametro", "Diameter" };

        public static bool ApplyToSymbol(FamilySymbol symbol, StructuralPillarSectionSpec spec, StringBuilder? log = null)
        {
            if (spec.IsCircular)
            {
                return ApplyCircular(symbol, spec, log);
            }

            return ApplyRectangular(symbol, spec, log);
        }

        public static bool DimensionsMatchPhysical(FamilySymbol symbol, StructuralPillarSectionSpec spec) =>
            TryReadPhysicalDimensions(symbol, out var w, out var d, out var dia, out var circular) &&
            DimensionsMatchValues(spec, w, d, dia, circular);

        public static bool TryReadPhysicalDimensions(
            FamilySymbol symbol,
            out double widthM,
            out double depthM,
            out double diameterM,
            out bool isCircular)
        {
            widthM = depthM = diameterM = 0;
            isCircular = false;

            var wNamed = ReadExactOrPartialM(symbol, RectWidthExact, RectWidthPartial);
            var dNamed = ReadExactOrPartialM(symbol, RectDepthExact, RectDepthPartial);
            if (wNamed > 0.05 && dNamed > 0.05)
            {
                widthM = Math.Max(wNamed, dNamed);
                depthM = Math.Min(wNamed, dNamed);
                return true;
            }

            var diaNamed = ReadExactOrPartialM(symbol, DiameterExact, DiameterPartial);
            if (diaNamed > 0.05)
            {
                isCircular = true;
                diameterM = diaNamed;
                return true;
            }

            if (TryReadSectionBuiltInsM(symbol, out var wBi, out var hBi))
            {
                if (Math.Abs(wBi - hBi) <= DimensionMatchToleranceM &&
                    symbol.Family?.Name?.IndexOf("circ", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    isCircular = true;
                    diameterM = (wBi + hBi) / 2.0;
                    return true;
                }

                widthM = Math.Max(wBi, hBi);
                depthM = Math.Min(wBi, hBi);
                return true;
            }

            return false;
        }

        private static bool ApplyRectangular(FamilySymbol symbol, StructuralPillarSectionSpec spec, StringBuilder? log)
        {
            var wSet = SetExactOrPartial(symbol, RectWidthExact, RectWidthPartial, spec.WidthM);
            var dSet = SetExactOrPartial(symbol, RectDepthExact, RectDepthPartial, spec.DepthM);

            if (!wSet)
            {
                wSet = TrySetSectionBuiltIn(symbol, BuiltInParameter.FAMILY_WIDTH_PARAM, spec.WidthM);
            }

            if (!dSet)
            {
                dSet = TrySetSectionBuiltIn(symbol, BuiltInParameter.FAMILY_HEIGHT_PARAM, spec.DepthM);
            }

            if (log != null && (wSet || dSet))
            {
                log.AppendLine(
                    "  secção tipo " + symbol.Name + ": b=" +
                    Cm(spec.WidthM) + " h=" + Cm(spec.DepthM) + " cm");
            }

            return wSet && dSet;
        }

        private static bool ApplyCircular(FamilySymbol symbol, StructuralPillarSectionSpec spec, StringBuilder? log)
        {
            var diaSet = SetExactOrPartial(symbol, DiameterExact, DiameterPartial, spec.DiameterM);

            if (!diaSet)
            {
                diaSet = TrySetSectionBuiltIn(symbol, BuiltInParameter.FAMILY_WIDTH_PARAM, spec.DiameterM);
                diaSet |= TrySetSectionBuiltIn(symbol, BuiltInParameter.FAMILY_HEIGHT_PARAM, spec.DiameterM);
            }

            if (log != null && diaSet)
            {
                log.AppendLine(
                    "  secção tipo " + symbol.Name + ": Ø" + Cm(spec.DiameterM) + " cm");
            }

            return diaSet;
        }

        private static bool TryReadSectionBuiltInsM(FamilySymbol symbol, out double widthM, out double depthM)
        {
            widthM = ReadBuiltInM(symbol, BuiltInParameter.FAMILY_WIDTH_PARAM);
            depthM = ReadBuiltInM(symbol, BuiltInParameter.FAMILY_HEIGHT_PARAM);

            if (widthM <= 0 || depthM <= 0)
            {
                return false;
            }

            if (widthM > MaxSectionDimensionM || depthM > MaxSectionDimensionM)
            {
                return false;
            }

            return true;
        }

        private static bool DimensionsMatchValues(
            StructuralPillarSectionSpec spec,
            double widthM,
            double depthM,
            double diameterM,
            bool isCircular)
        {
            if (spec.IsCircular)
            {
                return isCircular && Math.Abs(diameterM - spec.DiameterM) <= DimensionMatchToleranceM;
            }

            if (isCircular)
            {
                return false;
            }

            return Math.Abs(widthM - spec.WidthM) <= DimensionMatchToleranceM &&
                   Math.Abs(depthM - spec.DepthM) <= DimensionMatchToleranceM;
        }

        private static bool SetExactOrPartial(
            Element element,
            IReadOnlyList<string> exactNames,
            IReadOnlyList<string> partialNames,
            double meters)
        {
            var feet = RevitInternalUnits.MetersToFeet(meters);
            var any = false;

            foreach (Parameter p in element.Parameters)
            {
                if (p == null || p.IsReadOnly || p.StorageType != StorageType.Double)
                {
                    continue;
                }

                var name = p.Definition?.Name ?? string.Empty;
                if (!MatchesExactOrPartial(name, exactNames, partialNames))
                {
                    continue;
                }

                try
                {
                    p.Set(feet);
                    any = true;
                }
                catch
                {
                    // family-dependent
                }
            }

            return any;
        }

        private static double ReadExactOrPartialM(
            Element element,
            IReadOnlyList<string> exactNames,
            IReadOnlyList<string> partialNames)
        {
            foreach (Parameter p in element.Parameters)
            {
                if (p == null || p.StorageType != StorageType.Double)
                {
                    continue;
                }

                var name = p.Definition?.Name ?? string.Empty;
                if (MatchesExactOrPartial(name, exactNames, partialNames))
                {
                    return p.AsDouble() * 0.3048;
                }
            }

            return 0;
        }

        private static bool MatchesExactOrPartial(
            string defName,
            IReadOnlyList<string> exactNames,
            IReadOnlyList<string> partialNames)
        {
            if (exactNames.Any(n => defName.Equals(n, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            return partialNames.Any(n =>
                defName.Equals(n, StringComparison.OrdinalIgnoreCase) ||
                defName.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private static bool TrySetSectionBuiltIn(Element element, BuiltInParameter bip, double meters)
        {
            try
            {
                var p = element.get_Parameter(bip);
                if (p == null || p.IsReadOnly || p.StorageType != StorageType.Double)
                {
                    return false;
                }

                var currentM = p.AsDouble() * 0.3048;
                if (currentM > MaxSectionDimensionM)
                {
                    return false;
                }

                p.Set(RevitInternalUnits.MetersToFeet(meters));
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool SetBuiltInM(Element element, BuiltInParameter bip, double meters) =>
            TrySetSectionBuiltIn(element, bip, meters);

        private static double ReadBuiltInM(Element element, BuiltInParameter bip)
        {
            try
            {
                var p = element.get_Parameter(bip);
                if (p != null && p.StorageType == StorageType.Double)
                {
                    return p.AsDouble() * 0.3048;
                }
            }
            catch
            {
                // optional
            }

            return 0;
        }

        private static string Cm(double meters) =>
            Math.Round(meters * 100.0).ToString(CultureInfo.InvariantCulture);
    }
}
