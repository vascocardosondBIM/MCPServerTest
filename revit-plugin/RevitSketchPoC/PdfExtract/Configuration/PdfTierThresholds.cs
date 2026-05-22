namespace RevitSketchPoC.PdfExtract.Configuration
{
    /// <summary>
    /// Limiares heurísticos para classificação em tiers (ajustáveis sem mudar o schema).
    /// </summary>
    public static class PdfTierThresholds
    {
        // --- Texto (eixo 2) ---
        /// <summary>Abaixo disto: T0 — improvável servir para o efeito pretendido.</summary>
        public const int MinWordsForViableText = 10;

        /// <summary>Texto suficiente para dizer que há variedade textual operacional.</summary>
        public const int MinWordsForTextVariety = 10;

        public const int SparseTextWordsMax = 99;
        public const int ModerateTextWordsMax = 499;

        // --- Geometria (eixo 1) ---
        /// <summary>Abaixo disto, se também não houver texto, tratamos como raster/não vector útil.</summary>
        public const int MinLineworkForVectorPlan = 5;

        /// <summary>Máx. entidades “não-linework” para ainda considerar G0 puro.</summary>
        public const int LineworkOnlyMaxNonLineworkEntities = 0;

        /// <summary>Parte de linework (linhas+polilinhas+bézier) no total geométrico para G1 dominante.</summary>
        public const double LineworkDominantMinRatio = 0.85;

        /// <summary>Hatches ou outros ops &gt; 0 forçam pelo menos G2.</summary>
        public const int RichVectorMinHatches = 1;

        public const int RichVectorMinOtherOps = 1;

        /// <summary>Rect+quad representam ≥ esta fração do total geom → tendência G2.</summary>
        public const double ShapeHeavyMinRatioOfGeometry = 0.20;

        // --- Cores (eixo 3) — vector ---
        public const int MonochromeMaxDistinctColors = 2;
        public const int LowPaletteMaxDistinctColors = 5;
        public const int MediumPaletteMaxDistinctColors = 12;

        /// <summary>Mínimo de entidades com uma cor para contar como “significativa” no vector.</summary>
        public const int MinEntitiesPerSignificantColor = 8;

        /// <summary>Mínimo de cores significativas (vector ou pixel) para paleta trabalhável.</summary>
        public const int MinSignificantColorsForWorkablePalette = 3;

        // --- Cores (eixo 3) — pixels na preview da planta ---
        public const int PixelColorToleranceRgb = 24;
        public const int PixelSampleStep = 3;

        /// <summary>Área mínima (0–1) de uma cor no recorte planta para ser significativa.</summary>
        public const double MinPixelAreaRatioSignificant = 0.008;

        /// <summary>Mínimo de amostras de pixel após clustering para validar uma cor.</summary>
        public const int MinPixelSamplesPerColor = 40;
    }
}
