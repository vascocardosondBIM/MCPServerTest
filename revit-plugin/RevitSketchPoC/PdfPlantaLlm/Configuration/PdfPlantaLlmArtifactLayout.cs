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
