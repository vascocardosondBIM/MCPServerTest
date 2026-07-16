using Autodesk.Revit.DB;
using RevitSketchPoC.Core.Configuration;
using RevitSketchPoC.StructuralImport.Contracts;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace RevitSketchPoC.StructuralImport.Services
{
    /// <summary>
    /// Indexa famílias de coluna do projecto e escolhe automaticamente o template por formato (rect/circ/especial).
    /// </summary>
    public sealed class StructuralPillarFamilyCatalog
    {
        private readonly PluginSettings _settings;
        private readonly Dictionary<PillarFamilyShapeKind, string> _resolvedByKind = new();
        private readonly Dictionary<string, PillarFamilyShapeKind> _familyShapeByName =
            new(StringComparer.OrdinalIgnoreCase);

        public StructuralPillarFamilyCatalog(Document doc, PluginSettings settings)
        {
            _settings = settings ?? new PluginSettings();
            IndexFamilies(doc);
        }

        public string ResolveFamilyName(StructuralPillarRecord pillar)
        {
            if (!TryResolveFamilyName(pillar, out var familyName, out var error))
            {
                throw new InvalidOperationException(error ?? "Família não encontrada.");
            }

            return familyName;
        }

        public bool TryResolveFamilyName(
            StructuralPillarRecord pillar,
            out string familyName,
            out string? error)
        {
            familyName = string.Empty;
            error = null;
            var kind = StructuralPillarTypeResolver.ResolveShapeKind(pillar);

            if (!string.IsNullOrWhiteSpace(pillar.RevitFamilyHint))
            {
                var hint = pillar.RevitFamilyHint.Trim();
                if (_familyShapeByName.ContainsKey(hint))
                {
                    familyName = hint;
                    return true;
                }
            }

            if (!_resolvedByKind.TryGetValue(kind, out familyName))
            {
                if (!TryPickBestFamily(kind, out familyName, out error))
                {
                    return false;
                }

                _resolvedByKind[kind] = familyName;
            }

            return true;
        }

        public IReadOnlyList<string> ListFamilyNames() =>
            _familyShapeByName.Keys.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

        public IReadOnlyDictionary<PillarFamilyShapeKind, string> ResolvedFamilies => _resolvedByKind;

        public string Describe()
        {
            if (_resolvedByKind.Count == 0)
            {
                return "Nenhuma família resolvida ainda.";
            }

            var sb = new StringBuilder();
            foreach (var pair in _resolvedByKind.OrderBy(p => p.Key))
            {
                sb.AppendLine(ShapeLabel(pair.Key) + " → " + pair.Value);
            }

            return sb.ToString().TrimEnd();
        }

        private void IndexFamilies(Document doc)
        {
            foreach (var symbol in StructuralPillarTypeResolver.CollectColumnSymbols(doc))
            {
                var familyName = symbol.Family?.Name?.Trim() ?? string.Empty;
                if (string.IsNullOrEmpty(familyName))
                {
                    continue;
                }

                if (_familyShapeByName.ContainsKey(familyName))
                {
                    continue;
                }

                _familyShapeByName[familyName] = ClassifyFamily(familyName, symbol);
            }
        }

        private bool TryPickBestFamily(
            PillarFamilyShapeKind kind,
            out string familyName,
            out string? error)
        {
            familyName = string.Empty;
            error = null;

            var preferred = PreferredFamilyName(kind);
            if (!string.IsNullOrWhiteSpace(preferred) && _familyShapeByName.ContainsKey(preferred))
            {
                familyName = preferred;
                return true;
            }

            if (_familyShapeByName.Count == 0)
            {
                error = "Nenhuma família de coluna no projecto.";
                return false;
            }

            var scored = _familyShapeByName
                .Select(pair => new FamilyCandidate(
                    pair.Key,
                    pair.Value,
                    ScoreFamilyName(pair.Key, kind, pair.Value)))
                .OrderByDescending(c => c.Score)
                .ThenBy(c => c.FamilyName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var minScore = kind switch
            {
                PillarFamilyShapeKind.Circular => 80,
                PillarFamilyShapeKind.Special => 60,
                _ => 40
            };

            var best = scored.FirstOrDefault(c => c.Score >= minScore);
            if (best != null)
            {
                familyName = best.FamilyName;
                return true;
            }

            if (kind == PillarFamilyShapeKind.Rectangular)
            {
                familyName = scored[0].FamilyName;
                return true;
            }

            var available = string.Join(", ", _familyShapeByName.Keys.Take(6));
            error = kind switch
            {
                PillarFamilyShapeKind.Circular =>
                    "Falta família circular — carrega «M_Circular Column» / «M_Coluna circular». Disponíveis: " + available,
                PillarFamilyShapeKind.Special =>
                    "Falta família especial ou geometry_polygon_px no JSON. Disponíveis: " + available,
                _ => "Família não encontrada."
            };
            return false;
        }

        private string PickBestFamily(PillarFamilyShapeKind kind)
        {
            if (!TryPickBestFamily(kind, out var familyName, out var error))
            {
                throw new InvalidOperationException(error ?? "Família não encontrada.");
            }

            return familyName;
        }

        private string? PreferredFamilyName(PillarFamilyShapeKind kind)
        {
            return kind switch
            {
                PillarFamilyShapeKind.Circular => NullIfEmpty(_settings.DefaultCircularColumnFamilyName),
                PillarFamilyShapeKind.Special => NullIfEmpty(_settings.DefaultSpecialColumnFamilyName),
                _ => NullIfEmpty(_settings.DefaultStructuralColumnFamilyName)
            };
        }

        private static string? NullIfEmpty(string? value) =>
            string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static PillarFamilyShapeKind ClassifyFamily(string familyName, FamilySymbol symbol)
        {
            var nameScore = ScoreFamilyName(familyName, PillarFamilyShapeKind.Circular, PillarFamilyShapeKind.Circular);
            if (nameScore >= 80)
            {
                return PillarFamilyShapeKind.Circular;
            }

            var specialScore = ScoreFamilyName(familyName, PillarFamilyShapeKind.Special, PillarFamilyShapeKind.Special);
            if (specialScore >= 80)
            {
                return PillarFamilyShapeKind.Special;
            }

            if (LooksCircularSymbol(symbol))
            {
                return PillarFamilyShapeKind.Circular;
            }

            return PillarFamilyShapeKind.Rectangular;
        }

        private static bool LooksCircularSymbol(FamilySymbol symbol)
        {
            try
            {
                var wParam = symbol.get_Parameter(BuiltInParameter.FAMILY_WIDTH_PARAM);
                var hParam = symbol.get_Parameter(BuiltInParameter.FAMILY_HEIGHT_PARAM);
                if (wParam == null || hParam == null ||
                    wParam.StorageType != StorageType.Double ||
                    hParam.StorageType != StorageType.Double)
                {
                    return false;
                }

                var w = wParam.AsDouble();
                var h = hParam.AsDouble();
                if (w <= 1e-9 || h <= 1e-9)
                {
                    return false;
                }

                return Math.Abs(w - h) / Math.Max(w, h) <= 0.02;
            }
            catch
            {
                return false;
            }
        }

        private static int ScoreFamilyName(
            string familyName,
            PillarFamilyShapeKind targetKind,
            PillarFamilyShapeKind classifiedKind)
        {
            var n = familyName.ToLowerInvariant();
            var score = classifiedKind == targetKind ? 40 : 0;

            if (targetKind == PillarFamilyShapeKind.Circular)
            {
                if (ContainsAny(n, "circular column", "round column", "circular", "circ", "redond", "round", "cilindr", " ø", "ø ", "coluna r"))
                {
                    score += 120;
                }

                if (ContainsAny(n, "rectangular column", "retangular", "rect", "square", "quadr"))
                {
                    score -= 120;
                }
            }
            else if (targetKind == PillarFamilyShapeKind.Special)
            {
                if (ContainsAny(n, "special", "especial", "custom", "perfil", "profile", "forma", "l-shape", "c-shape", "steel h", "h-section", " angular", "corte c", "corte l"))
                {
                    score += 120;
                }

                if (ContainsAny(n, "rectangular column", "retangular", "rect"))
                {
                    score -= 80;
                }
            }
            else
            {
                if (ContainsAny(n, "rectangular column", "retangular", "rect", "square", "quadr", "pilar", "column", "col ", " structural"))
                {
                    score += 80;
                }

                if (ContainsAny(n, "circular column", "circular", "circ", "redond", "round"))
                {
                    score -= 100;
                }
            }

            if (ContainsAny(n, "concrete", "betão", "bton", "rc ", "structural"))
            {
                score += 15;
            }

            return score;
        }

        private static bool ContainsAny(string haystack, params string[] needles)
        {
            foreach (var needle in needles)
            {
                if (haystack.Contains(needle, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static string ShapeLabel(PillarFamilyShapeKind kind) =>
            kind switch
            {
                PillarFamilyShapeKind.Circular => "Circular",
                PillarFamilyShapeKind.Special => "Especial",
                _ => "Rectangular"
            };

        private sealed class FamilyCandidate
        {
            public FamilyCandidate(string familyName, PillarFamilyShapeKind shapeKind, int score)
            {
                FamilyName = familyName;
                ShapeKind = shapeKind;
                Score = score;
            }

            public string FamilyName { get; }

            public PillarFamilyShapeKind ShapeKind { get; }

            public int Score { get; }
        }
    }
}
