using System.Collections.Generic;
using RevitSketchPoC.Core.Configuration;

namespace RevitSketchPoC.StructuralImport.Contracts
{
    public sealed class StructuralPillarJsonDocument
    {
        public string Schema { get; set; } = string.Empty;

        public string SourcePdf { get; set; } = string.Empty;

        public int SourcePage { get; set; }

        public string SourceImagePath { get; set; } = string.Empty;

        public string PillarScope { get; set; } = string.Empty;

        public int Count { get; set; }

        public int ExportReadyCount { get; set; }

        public int ExportFailedCount { get; set; }

        public IReadOnlyList<StructuralPillarMeasurementLogEntry> MeasurementLog { get; set; } =
            new List<StructuralPillarMeasurementLogEntry>();

        public StructuralPillarGeoref Georef { get; set; } = new StructuralPillarGeoref();

        public StructuralPillarAlignment? Alignment { get; set; }

        public IReadOnlyList<string> IncludeFilterLabels { get; set; } = new List<string>();

        public IReadOnlyList<StructuralPillarRecord> Pillars { get; set; } = new List<StructuralPillarRecord>();

        public bool HasStructuralGeoref =>
            Georef.ImageWidthPx > 0 &&
            Georef.ImageHeightPx > 0 &&
            Georef.MetersPerPixel > 0;
    }

    public sealed class StructuralPillarGeoref
    {
        public double OriginXm { get; set; }

        public double OriginYm { get; set; }

        public double MetersPerPixel { get; set; } = 0.01;

        public double ImageWidthPx { get; set; }

        public double ImageHeightPx { get; set; }

        /// <summary>Image Y grows downward (PNG/PDF raster default).</summary>
        public bool YAxisDown { get; set; } = true;

        public int ExportDpi { get; set; }

        public int ScaleDenominator { get; set; }

        public string CoordinateSpace { get; set; } = string.Empty;

        public bool ScaleInferredFromDefaults { get; set; }
    }

    public sealed class StructuralPillarMeasurementLogEntry
    {
        public string Text { get; set; } = string.Empty;

        public IReadOnlyList<string> Errors { get; set; } = new List<string>();
    }

    public sealed class StructuralPillarAlignment
    {
        public string PillarText { get; set; } = string.Empty;

        public double RevitXm { get; set; }

        public double RevitYm { get; set; }
    }

    public sealed class StructuralPillarRecord
    {
        public string Text { get; set; } = string.Empty;

        public double Confidence { get; set; }

        public string FilterLabel { get; set; } = string.Empty;

        /// <summary>[x0, y0, x1, y1] in plant image pixels.</summary>
        public IReadOnlyList<double> BboxPx { get; set; } = new List<double>();

        public IReadOnlyList<double> CenterPx { get; set; } = new List<double>();

        /// <summary>Caixa da geometria do pilar (se distinta da etiqueta).</summary>
        public IReadOnlyList<double> GeometryBboxPx { get; set; } = new List<double>();

        public double? RotationDeg { get; set; }

        public string Shape { get; set; } = string.Empty;

        public string Section { get; set; } = string.Empty;

        public string PillarTypeName { get; set; } = string.Empty;

        /// <summary>Família Revit sugerida no JSON (opcional).</summary>
        public string RevitFamilyHint { get; set; } = string.Empty;

        public double? SectionWidthM { get; set; }

        public double? SectionDepthM { get; set; }

        public double? DiameterM { get; set; }

        public bool? ExportReady { get; set; }

        public IReadOnlyList<string> MeasurementErrors { get; set; } = new List<string>();

        /// <summary>Polígono da geometria do pilar em px (formas C/L).</summary>
        public IReadOnlyList<IReadOnlyList<double>> GeometryPolygonPx { get; set; } =
            new List<IReadOnlyList<double>>();
    }

    public sealed class StructuralPillarTypeMapping
    {
        public string MatchPrefix { get; set; } = string.Empty;

        public string MatchFilterLabel { get; set; } = string.Empty;

        public string PillarTypeName { get; set; } = string.Empty;
    }

    public sealed class StructuralPillarImportOptions
    {
        public PluginSettings? Settings { get; set; }

        public string? LevelName { get; set; }

        public double? HeightMeters { get; set; }

        public double MinConfidence { get; set; } = 0.5;

        public StructuralPillarGeoref Georef { get; set; } = new StructuralPillarGeoref();

        public IReadOnlyList<string> IncludeFilterLabels { get; set; } = new List<string>();
    }

    public sealed class StructuralPillarImportResult
    {
        public int Created { get; set; }

        public int Skipped { get; set; }

        public int Failed { get; set; }

        public List<string> LogLines { get; set; } = new List<string>();
    }
}
