namespace RevitSketchPoC.Chat.Contracts
{
    public sealed class ChatLlmImagePart
    {
        public string Base64 { get; set; } = string.Empty;

        public string MimeType { get; set; } = "image/png";

        /// <summary>OpenAI vision detail: low, high, or auto.</summary>
        public string? Detail { get; set; }
    }
}
