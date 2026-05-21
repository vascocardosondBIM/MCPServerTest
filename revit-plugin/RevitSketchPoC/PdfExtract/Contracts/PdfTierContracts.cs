using System.Collections.Generic;

namespace RevitSketchPoC.PdfExtract.Contracts
{
    /// <summary>
    /// Taxonomia operacional principal definida para a planta.
    /// </summary>
    public enum PdfPlanType
    {
        /// <summary>Com cores, elementos detalhados/separados, texto e geometria.</summary>
        Type1_ColorDetailedTextGeometry = 1,

        /// <summary>Pouca cor, mas elementos detalhados/separados, texto e geometria.</summary>
        Type2_LowColorDetailedTextGeometry = 2,

        /// <summary>Linework com camadas de cor trabalháveis e variedade textual.</summary>
        Type3_LineworkColorText = 3,

        /// <summary>Linework com camadas de cor trabalháveis e sem variedade textual.</summary>
        Type4_LineworkColorNoText = 4,

        /// <summary>Linework sem cores suficientemente relevantes, mas com variedade textual.</summary>
        Type5_LineworkNoColorText = 5,

        /// <summary>Linework sem cores suficientemente relevantes e sem variedade textual.</summary>
        Type6_LineworkNoColorNoText = 6,

        /// <summary>Raster / imagem, sem vector ou texto útil extraível.</summary>
        Type7_Raster = 7
    }

    /// <summary>
    /// Eixo 1 — variedade geométrica (prioridade máxima).
    /// Avalia se o PDF é sobretudo linework ou inclui fills/formas complexas.
    /// </summary>
    public enum PdfGeometryTier
    {
        /// <summary>Só linhas, polilinhas e bézier (sem rect, quad, hatch, outros ops).</summary>
        G0_LineworkOnly = 0,

        /// <summary>Linework + retângulos/quads, sem hatches nem ops exóticos.</summary>
        G1_LineworkPlusShapes = 1,

        /// <summary>Hatches, outros operadores, ou mix relevante de formas preenchidas.</summary>
        G2_RichVector = 2
    }

    /// <summary>
    /// Eixo 2 — variedade textual.
    /// </summary>
    public enum PdfTextTier
    {
        /// <summary>&lt; mínimo de palavras — provável má qualidade para o pipeline.</summary>
        T0_Insufficient = 0,

        /// <summary>Pouco texto (legenda mínima, etiquetas esparsas).</summary>
        T1_Sparse = 1,

        /// <summary>Texto moderado (títulos, algumas notas).</summary>
        T2_Moderate = 2,

        /// <summary>Muito texto (legendas densas, tabelas, notas).</summary>
        T3_Rich = 3
    }

    /// <summary>
    /// Eixo 3 — variedade de cor (heurística; IA visual no futuro).
    /// </summary>
    public enum PdfColorTier
    {
        /// <summary>Paleta muito reduzida (monocromático / quasi).</summary>
        C0_Monochrome = 0,

        /// <summary>Poucas cores distintas.</summary>
        C1_Low = 1,

        /// <summary>Paleta intermédia típica de plantas CAD.</summary>
        C2_Medium = 2,

        /// <summary>Muitas cores distintas na geometria.</summary>
        C3_High = 3
    }

    /// <summary>Resultado de um eixo (tier + métricas + explicação).</summary>
    public sealed class PdfTierAxisResult
    {
        public string Axis { get; set; } = string.Empty;
        public int Priority { get; set; }
        public string TierId { get; set; } = string.Empty;
        public string TierLabel { get; set; } = string.Empty;
        public string Rationale { get; set; } = string.Empty;
        public Dictionary<string, object> Signals { get; set; } = new Dictionary<string, object>();
    }

    /// <summary>
    /// Perfil completo para classificar o PDF da planta e orientar exportações futuras por tier.
    /// </summary>
    public sealed class PdfTierProfile
    {
        public string Schema { get; set; } = "pdf_extract.tier_profile.v1";
        public string ProfileJsonPath { get; set; } = string.Empty;
        public string SourceCountsPath { get; set; } = string.Empty;

        /// <summary>Chave composta ordenada por prioridade: G?-T?-C? (ex.: G0-T2-C1).</summary>
        public string ProfileKey { get; set; } = string.Empty;

        /// <summary>Tipo operacional principal (1–7) usado para o pipeline futuro.</summary>
        public PdfPlanType PlanType { get; set; }

        public int PlanTypeNumber { get; set; }
        public string PlanTypeId { get; set; } = string.Empty;
        public string PlanTypeLabel { get; set; } = string.Empty;
        public string PlanTypeDescription { get; set; } = string.Empty;
        public string PlanTypeRationale { get; set; } = string.Empty;

        public PdfGeometryTier GeometryTier { get; set; }
        public PdfTextTier TextTier { get; set; }
        public PdfColorTier ColorTier { get; set; }

        public PdfTierAxisResult Geometry { get; set; } = new PdfTierAxisResult();
        public PdfTierAxisResult Text { get; set; } = new PdfTierAxisResult();
        public PdfTierAxisResult Color { get; set; } = new PdfTierAxisResult();

        /// <summary>Resumo para UI / logs (sem decisão de export ainda).</summary>
        public string SummaryLine { get; set; } = string.Empty;

        /// <summary>Placeholder para classificação assistida por IA (futuro).</summary>
        public bool AiAssistRecommended { get; set; }

        public string? AiAssistNote { get; set; }
    }
}
