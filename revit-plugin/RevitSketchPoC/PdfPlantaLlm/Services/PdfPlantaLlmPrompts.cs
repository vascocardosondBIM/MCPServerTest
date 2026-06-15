namespace RevitSketchPoC.PdfPlantaLlm.Services
{
    internal static class PdfPlantaLlmPrompts
    {
        public const string PillarTagSpecSystemPrompt =
            "You analyze Portuguese architectural/structural PDF floor plans.\n" +
            "The user sends:\n" +
            "1) PLANTA image — structural crop where pillar labels appear (e.g. P101, P139).\n" +
            "2) DESCRIÇÃO image — legends, notes, schedules (decode how pillars are labeled; do NOT count elements here).\n\n" +
            "Goal: define how PILLAR tags (pilares) are written as TEXT on the PLANTA so OCR results can be filtered.\n" +
            "On Portuguese structural plans, pillar labels are usually P + exactly 3 digits (P101, P125, P149).\n" +
            "Prefer regex ^P\\\\d{3}$ unless the drawings clearly show another fixed width or suffix (e.g. P101A).\n\n" +
            "Respond in Portuguese if the user writes Portuguese.\n" +
            "Output EXACTLY one fenced JSON block:\n" +
            "```json\n" +
            "{\n" +
            "  \"pillar_tag\": {\n" +
            "    \"prefix\": \"P\",\n" +
            "    \"regex\": \"^P\\\\d{3}$\",\n" +
            "    \"digit_count\": 3,\n" +
            "    \"uppercase\": true,\n" +
            "    \"strip_spaces\": true,\n" +
            "    \"ocr_substitutions\": { \"I\": \"1\", \"l\": \"1\", \"O\": \"0\", \"S\": \"5\" },\n" +
            "    \"exclude_contains\": [\"CORTE\", \"PISO\", \"PAREDE\", \"ESCADA\"],\n" +
            "    \"examples\": [\"P101\", \"P139\"]\n" +
            "  },\n" +
            "  \"notes\": \"optional\"\n" +
            "}\n" +
            "```\n" +
            "Rules:\n" +
            "- regex must be valid .NET/JavaScript style (escape backslashes in JSON).\n" +
            "- exclude_contains: words that start with P but are NOT pillars (false positives).\n" +
            "- Base regex on legend in DESCRIÇÃO and visible labels on PLANTA.\n" +
            "- Do not invent patterns not supported by the drawings.";
    }
}
