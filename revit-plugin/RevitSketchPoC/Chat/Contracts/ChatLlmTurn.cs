using System.Collections.Generic;

namespace RevitSketchPoC.Chat.Contracts
{
    /// <summary>One chat turn for the LLM API (text + optional image(s) for user turns).</summary>
    public sealed class ChatLlmTurn
    {
        public bool IsUser { get; set; }

        public string Text { get; set; } = string.Empty;

        /// <summary>Optional base64 (no data: prefix) for user image.</summary>
        public string? ImageBase64 { get; set; }

        public string? ImageMimeType { get; set; }

        /// <summary>OpenAI vision detail for <see cref="ImageBase64"/> (low/high/auto).</summary>
        public string? ImageDetail { get; set; }

        /// <summary>Additional images in the same user message (OpenAI multimodal).</summary>
        public IReadOnlyList<ChatLlmImagePart>? ExtraImages { get; set; }
    }
}
