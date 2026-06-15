using Autodesk.Revit.DB;
using RevitSketchPoC.RevitOperations.Shared;
using RevitSketchPoC.StructuralImport.Contracts;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace RevitSketchPoC.StructuralImport.Services
{
    public sealed class StructuralPillarFamilyTypeService
    {
        private const double DimensionMatchToleranceM = 0.015;

        private readonly Document _doc;
        private readonly Dictionary<string, FamilySymbol> _cache = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<FamilySymbol>> _familySymbols = new(StringComparer.OrdinalIgnoreCase);

        public StructuralPillarFamilyTypeService(Document doc)
        {
            _doc = doc;
            foreach (var symbol in StructuralPillarTypeResolver.CollectColumnSymbols(doc))
            {
                var familyName = symbol.Family?.Name ?? string.Empty;
                if (string.IsNullOrEmpty(familyName))
                {
                    continue;
                }

                if (!_familySymbols.TryGetValue(familyName, out var list))
                {
                    list = new List<FamilySymbol>();
                    _familySymbols[familyName] = list;
                }

                list.Add(symbol);
            }
        }

        public static IReadOnlyList<string> ListColumnFamilyNames(Document doc)
        {
            return StructuralPillarTypeResolver.CollectColumnSymbols(doc)
                .Select(s => s.Family?.Name ?? string.Empty)
                .Where(n => !string.IsNullOrEmpty(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public string GetOrCreateTypeName(
            string familyName,
            StructuralPillarSectionSpec spec,
            StringBuilder log)
        {
            if (string.IsNullOrWhiteSpace(familyName))
            {
                throw new InvalidOperationException("Família de pilar não definida.");
            }

            if (!spec.IsValid)
            {
                throw new InvalidOperationException("Secção inválida para criar tipo.");
            }

            var cacheKey = familyName.Trim() + "|" + spec.CacheKey;
            if (_cache.TryGetValue(cacheKey, out var cached))
            {
                return FormatTypeName(cached);
            }

            if (!_familySymbols.TryGetValue(familyName.Trim(), out var symbols) || symbols.Count == 0)
            {
                throw new InvalidOperationException(
                    "Família \"" + familyName + "\" não encontrada no projeto (colunas estruturais ou arquitecturais).");
            }

            var existing = symbols.FirstOrDefault(s => DimensionsMatch(s, spec));
            if (existing != null)
            {
                _cache[cacheKey] = existing;
                return FormatTypeName(existing);
            }

            var template = symbols
                .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                .First();
            var typeLabel = spec.DisplayLabel;
            var newName = EnsureUniqueTypeName(symbols, typeLabel);

            var duplicated = template.Duplicate(newName) as FamilySymbol;
            if (duplicated == null)
            {
                throw new InvalidOperationException(
                    "Não foi possível duplicar o tipo \"" + template.Name + "\" na família \"" + familyName + "\".");
            }

            ApplyDimensions(duplicated, spec);
            _doc.Regenerate();

            if (!DimensionsMatch(duplicated, spec))
            {
                log.AppendLine(
                    "Aviso: tipo \"" + newName + "\" criado mas parâmetros de secção podem não ter sido aplicados — confirma nomes b/h ou d na família.");
            }
            else
            {
                log.AppendLine("Tipo criado: " + familyName + " : " + newName + " (" + spec.DisplayLabel + ")");
            }

            _cache[cacheKey] = duplicated;
            symbols.Add(duplicated);
            return FormatTypeName(duplicated);
        }

        private static string EnsureUniqueTypeName(IReadOnlyList<FamilySymbol> symbols, string baseName)
        {
            var name = baseName;
            var i = 2;
            while (symbols.Any(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                name = baseName + " (" + i.ToString(CultureInfo.InvariantCulture) + ")";
                i++;
            }

            return name;
        }

        private static string FormatTypeName(FamilySymbol symbol) =>
            (symbol.Family?.Name ?? "?") + " : " + symbol.Name;

        private static bool DimensionsMatch(FamilySymbol symbol, StructuralPillarSectionSpec spec)
        {
            if (!TryReadSymbolDimensions(symbol, out var w, out var d, out var dia, out var circular))
            {
                return false;
            }

            if (spec.IsCircular)
            {
                return circular && Math.Abs(dia - spec.DiameterM) <= DimensionMatchToleranceM;
            }

            if (circular)
            {
                return false;
            }

            return Math.Abs(w - spec.WidthM) <= DimensionMatchToleranceM &&
                   Math.Abs(d - spec.DepthM) <= DimensionMatchToleranceM;
        }

        private static void ApplyDimensions(FamilySymbol symbol, StructuralPillarSectionSpec spec)
        {
            if (spec.IsCircular)
            {
                SetLengthParameter(symbol, BuiltInParameter.FAMILY_WIDTH_PARAM, spec.DiameterM);
                SetLengthParameter(symbol, BuiltInParameter.FAMILY_HEIGHT_PARAM, spec.DiameterM);
                SetNamedLength(symbol, DiameterParamNames, spec.DiameterM);
                return;
            }

            SetLengthParameter(symbol, BuiltInParameter.FAMILY_WIDTH_PARAM, spec.WidthM);
            SetLengthParameter(symbol, BuiltInParameter.FAMILY_HEIGHT_PARAM, spec.DepthM);
            SetNamedLength(symbol, WidthParamNames, spec.WidthM);
            SetNamedLength(symbol, DepthParamNames, spec.DepthM);
        }

        private static readonly string[] WidthParamNames = { "b", "B", "Largura", "Width", "w", "L" };
        private static readonly string[] DepthParamNames = { "h", "H", "Profundidade", "Depth", "p" };
        private static readonly string[] DiameterParamNames = { "d", "D", "Diâmetro", "Diametro", "Diameter", "Ø" };

        private static void SetLengthParameter(FamilySymbol symbol, BuiltInParameter bip, double meters)
        {
            try
            {
                var p = symbol.get_Parameter(bip);
                if (p != null && !p.IsReadOnly && p.StorageType == StorageType.Double)
                {
                    p.Set(RevitInternalUnits.MetersToFeet(meters));
                }
            }
            catch
            {
                // family-dependent
            }
        }

        private static void SetNamedLength(FamilySymbol symbol, IReadOnlyList<string> names, double meters)
        {
            foreach (Parameter p in symbol.Parameters)
            {
                if (p == null || p.IsReadOnly || p.StorageType != StorageType.Double)
                {
                    continue;
                }

                var defName = p.Definition?.Name ?? string.Empty;
                if (names.Any(n => defName.Equals(n, StringComparison.OrdinalIgnoreCase)))
                {
                    try
                    {
                        p.Set(RevitInternalUnits.MetersToFeet(meters));
                    }
                    catch
                    {
                        // optional
                    }
                }
            }
        }

        private static bool TryReadSymbolDimensions(
            FamilySymbol symbol,
            out double widthM,
            out double depthM,
            out double diameterM,
            out bool isCircular)
        {
            widthM = depthM = diameterM = 0;
            isCircular = false;

            var w = ReadLengthM(symbol, BuiltInParameter.FAMILY_WIDTH_PARAM);
            var h = ReadLengthM(symbol, BuiltInParameter.FAMILY_HEIGHT_PARAM);
            var diaNamed = ReadNamedLengthM(symbol, DiameterParamNames);

            if (diaNamed > 0 && (w <= 0 || h <= 0 || Math.Abs(w - h) <= DimensionMatchToleranceM))
            {
                isCircular = true;
                diameterM = diaNamed > 0 ? diaNamed : Math.Max(w, h);
                return diameterM > 0;
            }

            if (w > 0 && h > 0)
            {
                widthM = Math.Max(w, h);
                depthM = Math.Min(w, h);
                isCircular = Math.Abs(w - h) <= DimensionMatchToleranceM &&
                             symbol.Family?.Name?.IndexOf("circ", StringComparison.OrdinalIgnoreCase) >= 0;
                if (isCircular)
                {
                    diameterM = (w + h) / 2.0;
                }

                return true;
            }

            var wNamed = ReadNamedLengthM(symbol, WidthParamNames);
            var dNamed = ReadNamedLengthM(symbol, DepthParamNames);
            if (wNamed > 0 && dNamed > 0)
            {
                widthM = Math.Max(wNamed, dNamed);
                depthM = Math.Min(wNamed, dNamed);
                return true;
            }

            if (TryParseDimensionsFromTypeName(symbol.Name, out widthM, out depthM, out diameterM, out isCircular))
            {
                return true;
            }

            return false;
        }

        private static bool TryParseDimensionsFromTypeName(
            string typeName,
            out double widthM,
            out double depthM,
            out double diameterM,
            out bool isCircular)
        {
            widthM = depthM = diameterM = 0;
            isCircular = false;
            var t = typeName ?? string.Empty;

            var round = Regex.Match(t, @"[ØO]?\s*(?<d>\d+(?:[.,]\d+)?)", RegexOptions.CultureInvariant);
            if (round.Success && t.IndexOf("x", StringComparison.OrdinalIgnoreCase) < 0 &&
                t.IndexOf("/", StringComparison.OrdinalIgnoreCase) < 0)
            {
                if (double.TryParse(round.Groups["d"].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var dCm))
                {
                    isCircular = true;
                    diameterM = dCm / 100.0;
                    return true;
                }
            }

            var rect = Regex.Match(t, @"(?<a>\d+(?:[.,]\d+)?)\s*[xX×/]\s*(?<b>\d+(?:[.,]\d+)?)", RegexOptions.CultureInvariant);
            if (!rect.Success)
            {
                return false;
            }

            if (!double.TryParse(rect.Groups["a"].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var a) ||
                !double.TryParse(rect.Groups["b"].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var b))
            {
                return false;
            }

            var max = Math.Max(a, b);
            var min = Math.Min(a, b);
            if (max <= 3.0)
            {
                widthM = max;
                depthM = min;
            }
            else
            {
                widthM = max / 100.0;
                depthM = min / 100.0;
            }

            return widthM > 0 && depthM > 0;
        }

        private static double ReadLengthM(FamilySymbol symbol, BuiltInParameter bip)
        {
            try
            {
                var p = symbol.get_Parameter(bip);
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

        private static double ReadNamedLengthM(FamilySymbol symbol, IReadOnlyList<string> names)
        {
            foreach (Parameter p in symbol.Parameters)
            {
                if (p == null || p.StorageType != StorageType.Double)
                {
                    continue;
                }

                var defName = p.Definition?.Name ?? string.Empty;
                if (names.Any(n => defName.Equals(n, StringComparison.OrdinalIgnoreCase)))
                {
                    return p.AsDouble() * 0.3048;
                }
            }

            return 0;
        }
    }
}
