using RevitSketchPoC.Core;
using RevitSketchPoC.Core.Configuration;
using RevitSketchPoC.Sketch.Contracts;
using System;
using System.IO;
using System.Threading.Tasks;

namespace RevitSketchPoC.Sketch.Services
{
    /// <summary>Sketch → BIM via OpenAI <c>/v1/chat/completions</c> (ex. gpt-4o).</summary>
    public sealed class OpenAiSketchInterpreter : ISketchInterpreter
    {
        private const string DefaultChatUrl = "https://api.openai.com/v1/chat/completions";

        private readonly PluginSettings _settings;

        public OpenAiSketchInterpreter(PluginSettings settings)
        {
            _settings = settings;
        }

        public async Task<SketchInterpretation> InterpretAsync(SketchToBimRequest request)
        {
            var (base64, mimeType) = ResolveImage(request);
            var prompt = SketchLlmPrompts.BuildForSketchRequest(request);
            var url = OpenAiCompatibleHttpChat.NormalizeChatCompletionsUrl(
                _settings.OpenAiChatCompletionsUrl,
                DefaultChatUrl);
            var model = string.IsNullOrWhiteSpace(_settings.OpenAiModel) ? "gpt-4o" : _settings.OpenAiModel.Trim();
            var dataUrl = "data:" + mimeType + ";base64," + base64;

            var messages = new object[]
            {
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new { type = "text", text = prompt },
                        new { type = "image_url", image_url = new { url = dataUrl } }
                    }
                }
            };

            var assistantText = await OpenAiCompatibleHttpChat.CompleteAsync(
                    _settings.OpenAiApiKey,
                    url,
                    model,
                    messages,
                    apiErrorLabel: "OpenAI")
                .ConfigureAwait(true);

            var jsonBlock = SketchInterpretationParser.ExtractJsonObjectFromAssistantText(assistantText);
            return SketchInterpretationParser.DeserializeAndValidate(jsonBlock);
        }

        private static (string Base64, string MimeType) ResolveImage(SketchToBimRequest request)
        {
            if (!string.IsNullOrWhiteSpace(request.ImageBase64))
            {
                return (request.ImageBase64, string.IsNullOrWhiteSpace(request.MimeType) ? "image/png" : request.MimeType);
            }

            if (string.IsNullOrWhiteSpace(request.ImagePath))
            {
                throw new InvalidOperationException("Provide imagePath or imageBase64.");
            }

            if (!File.Exists(request.ImagePath))
            {
                throw new FileNotFoundException("Sketch image file not found.", request.ImagePath);
            }

            var bytes = File.ReadAllBytes(request.ImagePath);
            var ext = Path.GetExtension(request.ImagePath)?.ToLowerInvariant();
            var mimeType = ext == ".jpg" || ext == ".jpeg" ? "image/jpeg" : "image/png";
            return (Convert.ToBase64String(bytes), mimeType);
        }
    }
}
