using Autodesk.Revit.DB;
using RevitSketchPoC.RevitOperations.Shared;
using RevitSketchPoC.StructuralImport.Contracts;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitSketchPoC.StructuralImport.Services
{
    /// <summary>Formas especiais (C/L) via DirectShape extruído a partir do polígono exportado.</summary>
    public static class StructuralPillarDirectShapeBuilder
    {
        private const double MinEdgeFeet = 0.05;

        public static bool CanBuild(StructuralPillarRecord pillar) =>
            StructuralPillarTypeResolver.ResolveShapeKind(pillar) == PillarFamilyShapeKind.Special &&
            pillar.GeometryPolygonPx.Count >= 3;

        public static Element Create(
            Document doc,
            Level level,
            StructuralPillarRecord pillar,
            StructuralPillarGeoref georef,
            double heightMeters,
            string label)
        {
            var profileFeet = PolygonToProfileFeet(pillar, georef, level.Elevation);
            if (profileFeet.Count < 3)
            {
                throw new InvalidOperationException(
                    "Polígono inválido para \"" + pillar.Text + "\" — confirma geometry_polygon_px no JSON.");
            }

            var loop = BuildCurveLoop(profileFeet);
            var heightFeet = RevitInternalUnits.MetersToFeet(heightMeters);
            if (heightFeet <= MinEdgeFeet)
            {
                heightFeet = RevitInternalUnits.MetersToFeet(3.0);
            }

            Solid solid;
            try
            {
                solid = GeometryCreationUtilities.CreateExtrusionGeometry(
                    new List<CurveLoop> { loop },
                    XYZ.BasisZ,
                    heightFeet);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    "Extrusão falhou para \"" + pillar.Text + "\": " + ex.Message);
            }

            var category = Category.GetCategory(doc, BuiltInCategory.OST_StructuralColumns)
                           ?? Category.GetCategory(doc, BuiltInCategory.OST_GenericModel);
            if (category == null)
            {
                throw new InvalidOperationException("Categoria estrutural indisponível para DirectShape.");
            }

            var shape = DirectShape.CreateElement(doc, category.Id);
            shape.SetShape(new List<GeometryObject> { solid });
            shape.Name = label;

            try
            {
                shape.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)?.Set(label);
            }
            catch
            {
                // optional
            }

            return shape;
        }

        private static List<XYZ> PolygonToProfileFeet(
            StructuralPillarRecord pillar,
            StructuralPillarGeoref georef,
            double elevationFeet)
        {
            var points = new List<XYZ>();
            foreach (var point in pillar.GeometryPolygonPx)
            {
                if (point.Count < 2)
                {
                    continue;
                }

                var (xM, yM) = StructuralPillarPlanMapper.PixelToPlanMeters(point[0], point[1], georef);
                points.Add(new XYZ(
                    RevitInternalUnits.MetersToFeet(xM),
                    RevitInternalUnits.MetersToFeet(yM),
                    elevationFeet));
            }

            return SimplifyCollinear(points);
        }

        private static CurveLoop BuildCurveLoop(IReadOnlyList<XYZ> points)
        {
            var loop = new CurveLoop();
            for (var i = 0; i < points.Count; i++)
            {
                var a = points[i];
                var b = points[(i + 1) % points.Count];
                if (a.DistanceTo(b) < MinEdgeFeet)
                {
                    continue;
                }

                loop.Append(Line.CreateBound(a, b));
            }

            if (loop.Count() < 3)
            {
                throw new InvalidOperationException("Polígono degenerado após simplificação.");
            }

            return loop;
        }

        private static List<XYZ> SimplifyCollinear(List<XYZ> points)
        {
            if (points.Count <= 3)
            {
                return points;
            }

            var simplified = new List<XYZ>();
            for (var i = 0; i < points.Count; i++)
            {
                var prev = points[(i + points.Count - 1) % points.Count];
                var cur = points[i];
                var next = points[(i + 1) % points.Count];
                var v1 = (cur - prev).Normalize();
                var v2 = (next - cur).Normalize();
                if (v1.IsAlmostEqualTo(v2) || v1.IsAlmostEqualTo(v2.Negate()))
                {
                    continue;
                }

                simplified.Add(cur);
            }

            return simplified.Count >= 3 ? simplified : points;
        }
    }
}
