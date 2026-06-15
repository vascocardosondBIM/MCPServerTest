using Newtonsoft.Json.Linq;
using RevitSketchPoC.PdfPlantaLlm.Contracts;
using RevitSketchPoC.Sketch.Services;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitSketchPoC.PdfPlantaLlm.Services
{
    internal static class PdfPlantaTagSpecParser
    {
        public static PdfPlantaPillarTagSpec Parse(string assistantText)
        {
            var json = SketchInterpretationParser.ExtractJsonObjectFromAssistantText(assistantText);
            var root = JObject.Parse(json);
            var node = root["pillar_tag"] as JObject
                       ?? root["pilar_tag"] as JObject
                       ?? root["tag_spec"] as JObject
                       ?? root;

            var spec = new PdfPlantaPillarTagSpec
            {
                Prefix = node["prefix"]?.ToString()?.Trim() ?? "P",
                RegexPattern = node["regex"]?.ToString()
                               ?? node["regex_pattern"]?.ToString()
                               ?? string.Empty,
                DigitCount = node["digit_count"]?.Value<int>()
                             ?? node["digits"]?.Value<int>(),
                Uppercase = node["uppercase"]?.Value<bool>() ?? true,
                StripSpaces = node["strip_spaces"]?.Value<bool>() ?? true,
                Examples = ReadStringArray(node["examples"]),
                ExcludeContains = ReadStringArray(node["exclude_contains"] ?? node["exclude_patterns"]),
                Notes = root["notes"]?.ToString() ?? node["notes"]?.ToString(),
                OcrSubstitutions = ReadSubstitutions(node["ocr_substitutions"] ?? node["normalization"])
            };

            if (string.IsNullOrWhiteSpace(spec.RegexPattern))
            {
                spec.RegexPattern = BuildFallbackRegex(spec);
            }

            return spec;
        }

        private static string BuildFallbackRegex(PdfPlantaPillarTagSpec spec)
        {
            var prefix = string.IsNullOrWhiteSpace(spec.Prefix) ? "P" : spec.Prefix.Trim();
            var digits = spec.DigitCount is > 0 and <= 6 ? spec.DigitCount.Value : 3;
            return "^" + System.Text.RegularExpressions.Regex.Escape(prefix) + @"\d{" + digits + "}$";
        }

        private static IReadOnlyList<PdfPlantaOcrSubstitutionRule> ReadSubstitutions(JToken? token)
        {
            if (token is JObject normObj)
            {
                var subs = normObj["ocr_substitutions"] ?? normObj["substitutions"];
                if (subs != null)
                {
                    return ReadSubstitutions(subs);
                }
            }

            if (token is JObject map)
            {
                var list = new List<PdfPlantaOcrSubstitutionRule>();
                foreach (var prop in map.Properties())
                {
                    list.Add(new PdfPlantaOcrSubstitutionRule
                    {
                        From = prop.Name,
                        To = prop.Value?.ToString() ?? string.Empty
                    });
                }

                return list;
            }

            if (token is JArray arr)
            {
                var list = new List<PdfPlantaOcrSubstitutionRule>();
                foreach (var item in arr)
                {
                    if (item is JObject obj)
                    {
                        list.Add(new PdfPlantaOcrSubstitutionRule
                        {
                            From = obj["from"]?.ToString() ?? string.Empty,
                            To = obj["to"]?.ToString() ?? string.Empty
                        });
                    }
                }

                return list;
            }

            return new List<PdfPlantaOcrSubstitutionRule>();
        }

        private static List<string> ReadStringArray(JToken? token)
        {
            if (token is not JArray arr)
            {
                return new List<string>();
            }

            return arr
                .Select(x => x?.ToString()?.Trim())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!)
                .ToList();
        }
    }
}
