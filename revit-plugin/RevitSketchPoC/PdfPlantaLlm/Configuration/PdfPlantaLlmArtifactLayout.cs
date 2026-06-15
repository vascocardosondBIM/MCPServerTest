namespace RevitSketchPoC.PdfPlantaLlm.Configuration
{
    public static class PdfPlantaLlmArtifactLayout
    {
        public const string OutputSubfolder = "pdf_planta_llm";
        public const string SessionFileName = "session.json";
        public const string ZonesIndexFileName = "pdf_planta_llm_zones.json";
        public const string PreviewPagePng = "preview/page.png";
        public const string ZonesRootDir = "zones";
        public const string ZonePlantaId = "planta";
        public const string ZoneDescricaoId = "descricao";
        public const string ZonePreviewPng = "preview.png";

        public const string ColorPaletteFileName = "planta_color_palette.json";

        public const string ColorMapFileName = "planta_color_map.json";

        public const string CvGeometryFileName = "planta_cv_geometry.json";

        public const string ZoneExportRequestFileName = "zones_export_request.json";

        public const string ZoneExportMetaFileName = "zones_export_meta.json";

        public const string OcrRawFileName = "planta_ocr_raw.json";

        public const string OcrNormalizedFileName = "planta_ocr_normalized.json";

        public const string TagSpecFileName = "planta_pillar_tag_spec.json";

        public static string GetPlantaPreviewPath(string outputRoot) =>
            System.IO.Path.Combine(
                outputRoot,
                ZonesRootDir,
                ZonePlantaId,
                ZonePreviewPng);

        public static string GetDescricaoPreviewPath(string outputRoot) =>
            System.IO.Path.Combine(
                outputRoot,
                ZonesRootDir,
                ZoneDescricaoId,
                ZonePreviewPng);
    }
}
