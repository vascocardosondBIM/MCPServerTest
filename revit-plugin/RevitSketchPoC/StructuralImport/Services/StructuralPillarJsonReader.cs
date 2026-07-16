using Newtonsoft.Json.Linq;
using RevitSketchPoC.StructuralImport.Contracts;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace RevitSketchPoC.StructuralImport.Services
{
    public static class StructuralPillarJsonReader
    {
        public static StructuralPillarJsonDocument Parse(string json, int defaultScaleDenominator = 100)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new InvalidOperationException("JSON vazio.");
            }

            var root = JObject.Parse(json);
            var source = root["source"] as JObject;
            var doc = new StructuralPillarJsonDocument
            {
                Schema = root["schema"]?.ToString() ?? string.Empty,
                SourcePdf = source?["pdf"]?.ToString() ?? string.Empty,
                SourcePage = source?["page"]?.Value<int?>() ?? 0,
                SourceImagePath = source?["image_path"]?.ToString() ?? string.Empty,
                PillarScope = root["pillar_scope"]?.ToString() ?? string.Empty,
                Count = root["count"]?.Value<int?>() ?? 0,
                ExportReadyCount = root["export_ready_count"]?.Value<int?>() ?? 0,
                ExportFailedCount = root["export_failed_count"]?.Value<int?>() ?? 0,
                MeasurementLog = ReadMeasurementLog(root["measurement_log"] as JArray),
                Georef = ReadGeoref(root, defaultScaleDenominator),
                Alignment = ReadAlignment(root["alignment"] as JObject ?? root["georef"]?["alignment"] as JObject),
                IncludeFilterLabels = ReadStringArray(root["include_filter_labels"] as JArray),
                Pillars = ReadPillars(root["pillars"] as JArray)
            };

            if (doc.Count <= 0)
            {
                doc.Count = doc.Pillars.Count;
            }

            if (doc.Alignment != null)
            {
                StructuralPillarGeorefBuilder.ApplyJsonAlignmentToGeoref(doc, doc.Alignment);
            }

            return doc;
        }

        private static StructuralPillarGeoref ReadGeoref(JObject root, int defaultScaleDenominator)
        {
            var georef = root["georef"] as JObject ?? new JObject();
            var originX = georef["origin_x_m"] ?? georef["originXm"];
            var originY = georef["origin_y_m"] ?? georef["originYm"];
            if (georef["origin_xy_m"] is JArray xy && xy.Count >= 2)
            {
                originX ??= xy[0];
                originY ??= xy[1];
            }

            var imageW = georef["image_width_px"] ?? georef["imageWidthPx"];
            var imageH = georef["image_height_px"] ?? georef["imageHeightPx"];
            if (root["image_size_px"] is JArray size && size.Count >= 2)
            {
                imageW ??= size[0];
                imageH ??= size[1];
            }

            var dpi = ReadInt(georef["dpi"] ?? georef["export_dpi"] ?? georef["exportDpi"] ?? root["dpi"], 0);
            var scale = ReadScale(
                georef["scale_denominator"] ?? georef["scaleDenominator"] ?? georef["scale"] ?? root["scale_denominator"],
                0);
            var scaleInferred = false;
            if (scale <= 0 && dpi > 0 && defaultScaleDenominator > 0)
            {
                scale = defaultScaleDenominator;
                scaleInferred = true;
            }

            var mpp = ReadMetersPerPixel(georef, root, dpi, scale);

            return new StructuralPillarGeoref
            {
                OriginXm = ReadDouble(originX, 0),
                OriginYm = ReadDouble(originY, 0),
                MetersPerPixel = mpp,
                ImageWidthPx = ReadDouble(imageW, 0),
                ImageHeightPx = ReadDouble(imageH, 0),
                YAxisDown = ReadBool(georef["y_axis_down"] ?? georef["yAxisDown"], true),
                ExportDpi = dpi,
                ScaleDenominator = scale,
                CoordinateSpace = georef["coordinate_space"]?.ToString() ?? string.Empty,
                ScaleInferredFromDefaults = scaleInferred
            };
        }

        private static double ReadMetersPerPixel(JObject georef, JObject root, int dpi, int scale)
        {
            var explicitMpp = georef["meters_per_pixel"] ?? georef["metersPerPixel"] ?? root["meters_per_pixel"];
            if (explicitMpp != null && explicitMpp.Type != JTokenType.Null)
            {
                var v = ReadDouble(explicitMpp, 0);
                if (v > 0)
                {
                    return v;
                }
            }

            if (dpi > 0 && scale > 0)
            {
                return StructuralPillarGeorefCalculator.MetersPerPixelFromPdfScale(dpi, scale);
            }

            return 0;
        }

        private static StructuralPillarAlignment? ReadAlignment(JObject? alignment)
        {
            if (alignment == null)
            {
                return null;
            }

            var text = alignment["pillar_text"]?.ToString()
                       ?? alignment["reference_pillar"]?.ToString()
                       ?? alignment["ref_pillar"]?.ToString()
                       ?? alignment["text"]?.ToString();
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            var revitX = ReadDouble(alignment["revit_x_m"] ?? alignment["revitXm"], double.NaN);
            var revitY = ReadDouble(alignment["revit_y_m"] ?? alignment["revitYm"], double.NaN);
            if (alignment["revit_xy_m"] is JArray xy && xy.Count >= 2)
            {
                if (double.IsNaN(revitX))
                {
                    revitX = ReadDouble(xy[0], 0);
                }

                if (double.IsNaN(revitY))
                {
                    revitY = ReadDouble(xy[1], 0);
                }
            }

            if (double.IsNaN(revitX) || double.IsNaN(revitY))
            {
                return null;
            }

            return new StructuralPillarAlignment
            {
                PillarText = text.Trim(),
                RevitXm = revitX,
                RevitYm = revitY
            };
        }

        private static int ReadScale(JToken? token, int fallback)
        {
            if (token == null || token.Type == JTokenType.Null)
            {
                return fallback;
            }

            if (token.Type == JTokenType.Integer)
            {
                return token.Value<int>();
            }

            var s = token.ToString().Trim();
            if (s.StartsWith("1:", StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(2);
            }

            return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : fallback;
        }

        private static IReadOnlyList<string> ReadStringArray(JArray? array)
        {
            if (array == null || array.Count == 0)
            {
                return Array.Empty<string>();
            }

            return array
                .Select(x => x?.ToString()?.Trim() ?? string.Empty)
                .Where(x => !string.IsNullOrEmpty(x))
                .ToList();
        }

        private static IReadOnlyList<StructuralPillarRecord> ReadPillars(JArray? array)
        {
            if (array == null || array.Count == 0)
            {
                throw new InvalidOperationException("JSON sem array \"pillars\".");
            }

            var list = new List<StructuralPillarRecord>();
            foreach (var item in array)
            {
                if (item is not JObject obj)
                {
                    continue;
                }

                var bbox = ReadDoubleArray(obj["bbox_px"] ?? obj["bboxPx"]);
                if (bbox.Count < 4)
                {
                    continue;
                }

                list.Add(new StructuralPillarRecord
                {
                    Text = obj["text"]?.ToString() ?? string.Empty,
                    Confidence = ReadDouble(obj["confidence"], 0),
                    FilterLabel = obj["filter_label"]?.ToString() ?? obj["filterLabel"]?.ToString() ?? string.Empty,
                    BboxPx = bbox,
                    CenterPx = ReadDoubleArray(obj["center_px"] ?? obj["centerPx"]),
                    GeometryBboxPx = ReadDoubleArray(
                        obj["geometry_bbox_px"] ?? obj["geometryBboxPx"] ?? obj["footprint_bbox_px"]),
                    RotationDeg = ReadNullableDouble(
                        obj["rotation_deg"] ?? obj["rotationDegrees"] ?? obj["rotation_degrees"]),
                    Shape = obj["shape"]?.ToString() ?? string.Empty,
                    Section = obj["section"]?.ToString()
                              ?? obj["section_label"]?.ToString()
                              ?? obj["section_mm"]?.ToString()
                              ?? string.Empty,
                    SectionWidthM = ReadNullableDouble(
                        obj["section_width_m"] ?? obj["width_m"] ?? obj["sectionWidthM"]),
                    SectionDepthM = ReadNullableDouble(
                        obj["section_depth_m"] ?? obj["depth_m"] ?? obj["sectionDepthM"]),
                    DiameterM = ReadNullableDouble(
                        obj["diameter_m"] ?? obj["diameterM"]),
                    ExportReady = ReadNullableBool(obj["export_ready"] ?? obj["exportReady"]),
                    MeasurementErrors = ReadStringArray(obj["measurement_errors"] as JArray),
                    PillarTypeName = obj["pillar_type_name"]?.ToString()
                                     ?? obj["column_type_name"]?.ToString()
                                     ?? obj["family_type"]?.ToString()
                                     ?? string.Empty,
                    RevitFamilyHint = obj["revit_family_hint"]?.ToString()
                                      ?? obj["revitFamilyHint"]?.ToString()
                                      ?? string.Empty,
                    GeometryPolygonPx = ReadPolygonArray(
                        obj["geometry_polygon_px"] ?? obj["geometryPolygonPx"])
                });
            }

            if (list.Count == 0)
            {
                throw new InvalidOperationException("Nenhum pilar válido (bbox_px com 4 valores).");
            }

            return list;
        }

        private static int ReadInt(JToken? token, int fallback)
        {
            if (token == null || token.Type == JTokenType.Null)
            {
                return fallback;
            }

            if (token.Type == JTokenType.Integer)
            {
                return token.Value<int>();
            }

            return ReadScale(token, fallback);
        }

        private static IReadOnlyList<double> ReadDoubleArray(JToken? token)
        {
            if (token is not JArray arr)
            {
                return Array.Empty<double>();
            }

            return arr.Select(x => ReadDouble(x, 0)).ToList();
        }

        private static IReadOnlyList<IReadOnlyList<double>> ReadPolygonArray(JToken? token)
        {
            if (token is not JArray arr || arr.Count < 3)
            {
                return Array.Empty<IReadOnlyList<double>>();
            }

            var list = new List<IReadOnlyList<double>>();
            foreach (var item in arr)
            {
                if (item is not JArray point || point.Count < 2)
                {
                    continue;
                }

                list.Add(new[] { ReadDouble(point[0], 0), ReadDouble(point[1], 0) });
            }

            return list.Count >= 3 ? list : Array.Empty<IReadOnlyList<double>>();
        }

        private static double? ReadNullableDouble(JToken? token)
        {
            if (token == null || token.Type == JTokenType.Null)
            {
                return null;
            }

            return ReadDouble(token, 0);
        }

        private static double ReadDouble(JToken? token, double fallback)
        {
            if (token == null || token.Type == JTokenType.Null)
            {
                return fallback;
            }

            if (token.Type == JTokenType.Integer || token.Type == JTokenType.Float)
            {
                return token.Value<double>();
            }

            return double.TryParse(token.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
                ? d
                : fallback;
        }

        private static bool ReadBool(JToken? token, bool fallback)
        {
            if (token == null || token.Type == JTokenType.Null)
            {
                return fallback;
            }

            if (token.Type == JTokenType.Boolean)
            {
                return token.Value<bool>();
            }

            return bool.TryParse(token.ToString(), out var b) ? b : fallback;
        }

        private static bool? ReadNullableBool(JToken? token)
        {
            if (token == null || token.Type == JTokenType.Null)
            {
                return null;
            }

            return ReadBool(token, false);
        }

        private static IReadOnlyList<StructuralPillarMeasurementLogEntry> ReadMeasurementLog(JArray? array)
        {
            if (array == null || array.Count == 0)
            {
                return Array.Empty<StructuralPillarMeasurementLogEntry>();
            }

            var list = new List<StructuralPillarMeasurementLogEntry>();
            foreach (var item in array)
            {
                if (item is not JObject obj)
                {
                    continue;
                }

                var text = obj["text"]?.ToString()?.Trim() ?? string.Empty;
                if (string.IsNullOrEmpty(text))
                {
                    continue;
                }

                list.Add(new StructuralPillarMeasurementLogEntry
                {
                    Text = text,
                    Errors = ReadStringArray(obj["errors"] as JArray)
                });
            }

            return list;
        }
    }
}
