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

        // --- Cores (eixo 3) ---
        public const int MonochromeMaxDistinctColors = 2;
        public const int LowPaletteMaxDistinctColors = 5;
        public const int MediumPaletteMaxDistinctColors = 12;

        /// <summary>Se uma cor representa ≥ esta fração das entidades com estilo, reforça C0.</summary>
        public const double DominantColorMinEntityShare = 0.80;

        /// <summary>Mínimo de cores distintas para considerar cor como camada trabalhável.</summary>
        public const int MinDistinctColorsForWorkableColorLayers = 3;
    }
}
