using Autodesk.Revit.DB;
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
                    "Família \"" + familyName + "\" não encontrada no projecto.");
            }

            var existing = symbols.FirstOrDefault(s =>
                StructuralPillarSectionDimensionApplier.DimensionsMatchPhysical(s, spec));
            if (existing != null)
            {
                log.AppendLine("Tipo reutilizado (medidas OK): " + familyName + " : " + existing.Name);
                _cache[cacheKey] = existing;
                return FormatTypeName(existing);
            }

            var byName = symbols.FirstOrDefault(s => TypeNameMatchesSpec(s.Name, spec));
            if (byName != null)
            {
                ApplyAndVerifySymbol(byName, spec, familyName, log, reused: true);
                _cache[cacheKey] = byName;
                return FormatTypeName(byName);
            }

            var template = symbols.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).First();
            var newName = EnsureUniqueTypeName(symbols, spec.DisplayLabel);

            var duplicated = template.Duplicate(newName) as FamilySymbol;
            if (duplicated == null)
            {
                throw new InvalidOperationException(
                    "Não foi possível duplicar o tipo \"" + template.Name + "\" na família \"" + familyName + "\".");
            }

            ApplyAndVerifySymbol(duplicated, spec, familyName, log, reused: false);

            if (!StructuralPillarSectionDimensionApplier.DimensionsMatchPhysical(duplicated, spec) && !spec.IsCircular)
            {
                var swapped = new StructuralPillarSectionSpec
                {
                    IsCircular = false,
                    WidthM = spec.DepthM,
                    DepthM = spec.WidthM,
                    Source = spec.Source + "+swap"
                };
                StructuralPillarSectionDimensionApplier.ApplyToSymbol(duplicated, swapped, log);
                _doc.Regenerate();
                if (StructuralPillarSectionDimensionApplier.DimensionsMatchPhysical(duplicated, swapped))
                {
                    log.AppendLine("  secção b/h invertida para " + swapped.DisplayLabel);
                }
            }

            _cache[cacheKey] = duplicated;
            symbols.Add(duplicated);
            return FormatTypeName(duplicated);
        }

        private void ApplyAndVerifySymbol(
            FamilySymbol symbol,
            StructuralPillarSectionSpec spec,
            string familyName,
            StringBuilder log,
            bool reused)
        {
            StructuralPillarSectionDimensionApplier.ApplyToSymbol(symbol, spec, log);
            _doc.Regenerate();

            if (StructuralPillarSectionDimensionApplier.DimensionsMatchPhysical(symbol, spec))
            {
                log.AppendLine(
                    (reused ? "Tipo reutilizado: " : "Tipo criado: ") +
                    familyName + " : " + symbol.Name + " (" + spec.DisplayLabel + ")");
                return;
            }

            log.AppendLine(
                "Aviso: tipo \"" + symbol.Name + "\" (" + spec.DisplayLabel +
                ") — secção física não confirmada na família " + familyName +
                " (verifica parâmetros b/h ou Ø editáveis).");
        }

        private static bool TypeNameMatchesSpec(string typeName, StructuralPillarSectionSpec spec)
        {
            if (string.IsNullOrWhiteSpace(typeName))
            {
                return false;
            }

            if (typeName.Equals(spec.DisplayLabel, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (spec.IsCircular)
            {
                if (!TryParseDimensionsFromTypeName(typeName, out _, out _, out var dia, out var circular) || !circular)
                {
                    return false;
                }

                return Math.Abs(dia - spec.DiameterM) <= 0.015;
            }

            if (!TryParseDimensionsFromTypeName(typeName, out var w, out var d, out _, out var isCirc) || isCirc)
            {
                return false;
            }

            return Math.Abs(w - spec.WidthM) <= 0.015 && Math.Abs(d - spec.DepthM) <= 0.015;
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
            if (round.Success && t.IndexOf('x') < 0 && t.IndexOf('X') < 0 && t.IndexOf('/') < 0)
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
    }
}
