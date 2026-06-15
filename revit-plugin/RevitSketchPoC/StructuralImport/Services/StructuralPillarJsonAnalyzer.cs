using RevitSketchPoC.StructuralImport.Contracts;
using System;
using System.Collections.Generic;
using System.Linq;

namespace RevitSketchPoC.StructuralImport.Services
{
    public static class StructuralPillarJsonAnalyzer
    {
        public static IReadOnlyList<string> Analyze(StructuralPillarJsonDocument doc)
        {
            var notes = new List<string>();
            if (doc.Pillars.Count == 0)
            {
                return notes;
            }

            var withGeometry = doc.Pillars.Count(p => p.GeometryBboxPx.Count >= 4);
            var withSection = doc.Pillars.Count(p => !string.IsNullOrWhiteSpace(p.Section));
            var withSectionM = doc.Pillars.Count(p =>
                p.SectionWidthM is > 0 && (p.SectionDepthM is > 0 || p.DiameterM is > 0));
            var withRotation = doc.Pillars.Count(p => p.RotationDeg.HasValue);
            var exportReady = doc.Pillars.Count(p => p.ExportReady == true);
            var exportFailed = doc.Pillars.Count(p => p.ExportReady == false);
            var circular = doc.Pillars.Count(p => StructuralPillarTypeResolver.IsCircularPillar(p));
            var special = doc.Pillars.Count(p =>
                string.Equals(p.Shape, "special", StringComparison.OrdinalIgnoreCase));

            if (doc.ExportReadyCount > 0 || doc.ExportFailedCount > 0)
            {
                notes.Add(
                    "Export: " + doc.ExportReadyCount + " prontos, " + doc.ExportFailedCount +
                    " com avisos (importa-se se section_width_m/depth_m existirem).");
            }
            else if (exportReady > 0 || exportFailed > 0)
            {
                notes.Add("Export: " + exportReady + " prontos, " + exportFailed + " com avisos.");
            }

            notes.Add(
                "Medidas: section=" + withSection + ", section_m=" + withSectionM +
                ", geometry_bbox=" + withGeometry + ", circulares=" + circular +
                (special > 0 ? ", especiais=" + special : string.Empty) + ".");

            if (withSectionM == 0 && withGeometry == 0)
            {
                notes.Add("Sem medidas por pilar — confirma section ou geometry_bbox_px no JSON.");
            }

            if (withRotation == 0)
            {
                notes.Add("Sem rotation_deg — pilares rectangulares ficam na orientação da família Revit.");
            }

            foreach (var entry in doc.MeasurementLog.Take(8))
            {
                if (entry.Errors.Count == 0)
                {
                    continue;
                }

                notes.Add(
                    "Aviso " + entry.Text + ": " + string.Join(", ", entry.Errors));
            }

            if (doc.MeasurementLog.Count > 8)
            {
                notes.Add("(+" + (doc.MeasurementLog.Count - 8) + " avisos no measurement_log)");
            }

            if (special > 0)
            {
                notes.Add(
                    special + " pilares shape=special (ex. P118) — serão colocados como rectangular; família dedicada se necessário.");
            }

            return notes;
        }
    }
}
