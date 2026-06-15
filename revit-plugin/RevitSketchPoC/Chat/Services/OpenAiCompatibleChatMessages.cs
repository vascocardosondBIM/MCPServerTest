using RevitSketchPoC.Chat.Contracts;
using System.Collections.Generic;

namespace RevitSketchPoC.Chat.Services
{
    internal static class OpenAiCompatibleChatMessages
    {
        public static List<object> Build(string systemPrompt, IReadOnlyList<ChatLlmTurn> turns)
        {
            var messages = new List<object>
            {
                new { role = "system", content = systemPrompt }
            };

            foreach (var turn in turns)
            {
                var trimmed = turn.Text?.Trim();
                if (string.IsNullOrEmpty(trimmed) && string.IsNullOrEmpty(turn.ImageBase64))
                {
                    continue;
                }

                var text = string.IsNullOrEmpty(trimmed) ? "(image attached)" : trimmed;
                if (turn.IsUser && !string.IsNullOrEmpty(turn.ImageBase64))
                {
                    var mime = string.IsNullOrWhiteSpace(turn.ImageMimeType) ? "image/png" : turn.ImageMimeType.Trim();
                    var dataUrl = "data:" + mime + ";base64," + turn.ImageBase64;
                    messages.Add(new
                    {
                        role = "user",
                        content = new object[]
                        {
                            new { type = "text", text },
                            new { type = "image_url", image_url = new { url = dataUrl } }
                        }
                    });
                }
                else
                {
                    messages.Add(new
                    {
                        role = turn.IsUser ? "user" : "assistant",
                        content = text
                    });
                }
            }

            return messages;
        }
    }
}
