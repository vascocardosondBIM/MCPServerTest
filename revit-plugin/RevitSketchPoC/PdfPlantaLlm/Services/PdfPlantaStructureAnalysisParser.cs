using Newtonsoft.Json.Linq;
using RevitSketchPoC.PdfPlantaLlm.Contracts;
using RevitSketchPoC.Sketch.Services;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitSketchPoC.PdfPlantaLlm.Services
{
    internal static class PdfPlantaStructureAnalysisParser
    {
        public static PdfPlantaStructureAnalysis Parse(string assistantText)
        {
            var json = SketchInterpretationParser.ExtractJsonObjectFromAssistantText(assistantText);
            var root = JObject.Parse(json);

            var plantaNode = root["planta"] as JObject ?? root;

            var analysis = new PdfPlantaStructureAnalysis
            {
                Pilares = ReadCategory(plantaNode, "pilares", "pilar", "columns", "column"),
                Vigas = ReadCategory(plantaNode, "vigas", "viga", "beams", "beam"),
                Lajes = ReadCategory(plantaNode, "lajes", "laje", "slabs", "slab", "floors", "floor"),
                ColorMap = ReadColorMap(root["color_map"] ?? plantaNode["color_map"]),
                Notes = root["notes"]?.ToString() ?? plantaNode["notes"]?.ToString(),
                RawAssistantText = assistantText
            };

            return analysis;
        }

        public static JArray ToColorMapJson(IReadOnlyList<PdfPlantaColorMapEntry> entries)
        {
            var arr = new JArray();
            foreach (var e in entries)
            {
                arr.Add(new JObject
                {
                    ["hex"] = e.Hex,
                    ["rgb"] = new JArray(e.Rgb),
                    ["element_type"] = e.ElementType,
                    ["geometry_hint"] = e.GeometryHint,
                    ["tolerance_rgb"] = e.ToleranceRgb
                });
            }

            return arr;
        }

        private static IReadOnlyList<PdfPlantaColorMapEntry> ReadColorMap(JToken? token)
        {
            if (token is not JArray arr)
            {
                return new List<PdfPlantaColorMapEntry>();
            }

            var list = new List<PdfPlantaColorMapEntry>();
            foreach (var item in arr)
            {
                if (item is not JObject obj)
                {
                    continue;
                }

                var rgbToken = obj["rgb"] as JArray;
                var rgb = rgbToken != null
                    ? rgbToken.Select(x => x.Value<int>()).ToList()
                    : new List<int>();

                var hex = obj["hex"]?.ToString() ?? string.Empty;
                if (rgb.Count >= 3 && string.IsNullOrWhiteSpace(hex))
                {
                    hex = string.Format(
                        "{0:X2}{1:X2}{2:X2}",
                        rgb[0],
                        rgb[1],
                        rgb[2]);
                }

                list.Add(new PdfPlantaColorMapEntry
                {
                    Hex = hex,
                    Rgb = rgb,
                    ElementType = obj["element_type"]?.ToString()?.Trim().ToLowerInvariant() ?? string.Empty,
                    GeometryHint = obj["geometry_hint"]?.ToString(),
                    ToleranceRgb = obj["tolerance_rgb"]?.Value<int>() ?? 32
                });
            }

            return list;
        }

        private static PdfPlantaStructureCategory ReadCategory(
            JObject root,
            params string[] keys)
        {
            JToken? token = null;
            foreach (var key in keys)
            {
                if (root[key] != null)
                {
                    token = root[key];
                    break;
                }
            }

            if (token == null)
            {
                return new PdfPlantaStructureCategory();
            }

            if (token.Type == JTokenType.Array)
            {
                var names = token.Values<string>()
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Select(x => x!.Trim())
                    .ToList();
                return new PdfPlantaStructureCategory { Count = names.Count, Names = names };
            }

            if (token is JObject obj)
            {
                var names = ReadNamesArray(obj);
                var countToken = obj["count"] ?? obj["total"] ?? obj["quantity"];
                var count = countToken != null && countToken.Type != JTokenType.Null
                    ? countToken.Value<int>()
                    : names.Count;
                if (count < names.Count)
                {
                    count = names.Count;
                }

                return new PdfPlantaStructureCategory { Count = count, Names = names };
            }

            if (token.Type == JTokenType.Integer)
            {
                return new PdfPlantaStructureCategory { Count = token.Value<int>(), Names = new List<string>() };
            }

            return new PdfPlantaStructureCategory();
        }

        private static List<string> ReadNamesArray(JObject obj)
        {
            var namesToken = obj["names"] ?? obj["items"] ?? obj["labels"] ?? obj["designations"];
            if (namesToken is JArray arr)
            {
                return arr
                    .Select(x =>
                    {
                        if (x.Type == JTokenType.String)
                        {
                            return x.ToString().Trim();
                        }

                        return x["name"]?.ToString()?.Trim()
                               ?? x["label"]?.ToString()?.Trim()
                               ?? x["id"]?.ToString()?.Trim();
                    })
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .Select(x => x!)
                    .ToList();
            }

            return new List<string>();
        }
    }
}
