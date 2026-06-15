namespace RevitSketchPoC.StructuralImport.Contracts
{
    /// <summary>Secção resolvida de um pilar (metros internos; etiqueta legível para nome de tipo).</summary>
    public sealed class StructuralPillarSectionSpec
    {
        public bool IsCircular { get; set; }

        /// <summary>Maior dimensão da secção rectangular (m).</summary>
        public double WidthM { get; set; }

        /// <summary>Menor dimensão da secção rectangular (m).</summary>
        public double DepthM { get; set; }

        /// <summary>Diâmetro para pilares circulares (m).</summary>
        public double DiameterM { get; set; }

        public string Source { get; set; } = string.Empty;

        public string DisplayLabel => IsCircular
            ? FormatDiameterLabel(DiameterM)
            : FormatRectLabel(WidthM, DepthM);

        public string CacheKey => IsCircular
            ? "C:" + Millimeters(DiameterM)
            : "R:" + Millimeters(WidthM) + "x" + Millimeters(DepthM);

        public bool IsValid =>
            IsCircular ? DiameterM > 1e-6 : WidthM > 1e-6 && DepthM > 1e-6;

        private static int Millimeters(double meters) =>
            (int)System.Math.Round(meters * 1000.0);

        private static string FormatRectLabel(double widthM, double depthM)
        {
            var wCm = System.Math.Round(widthM * 100.0);
            var dCm = System.Math.Round(depthM * 100.0);
            return wCm.ToString(System.Globalization.CultureInfo.InvariantCulture) + "x" +
                   dCm.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string FormatDiameterLabel(double diameterM)
        {
            var cm = System.Math.Round(diameterM * 100.0);
            return "Ø" + cm.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
