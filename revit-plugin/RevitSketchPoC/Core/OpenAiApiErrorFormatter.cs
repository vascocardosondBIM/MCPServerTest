using Newtonsoft.Json.Linq;
using System;

namespace RevitSketchPoC.Core
{
    public static class OpenAiApiErrorFormatter
    {
        public static string FormatHttpFailure(int statusCode, string payload, string apiLabel)
        {
            var type = TryReadErrorType(payload);
            var message = TryReadErrorMessage(payload);

            if (statusCode == 429)
            {
                if (string.Equals(type, "insufficient_quota", StringComparison.OrdinalIgnoreCase) ||
                    (message != null && message.IndexOf("quota", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    return apiLabel + " (429): quota ou créditos esgotados. Verifica billing em platform.openai.com " +
                           "(Usage / Limits). Pede ao administrador da conta para recarregar ou usar outra API key.";
                }

                return apiLabel + " (429): limite de pedidos (rate limit). O plugin tentou novamente automaticamente; " +
                       "aguarda 1–2 minutos e usa «Reanalisar planta». Se persistir, experimenta gpt-4o-mini ou outro provider.";
            }

            if (statusCode == 401)
            {
                return apiLabel + " (401): API key inválida ou revogada. Confirma OpenAiApiKey em pluginsettings.json (pasta da DLL).";
            }

            if (statusCode == 403)
            {
                return apiLabel + " (403): acesso negado — o modelo pode não estar disponível para esta conta/key.";
            }

            if (!string.IsNullOrWhiteSpace(message))
            {
                return apiLabel + " (" + statusCode + "): " + message.Trim();
            }

            return apiLabel + " API error (" + statusCode + ").";
        }

        public static string AppendPayloadHint(string summary, string payload)
        {
            if (string.IsNullOrWhiteSpace(payload))
            {
                return summary;
            }

            var trimmed = payload.Trim();
            if (trimmed.Length > 600)
            {
                trimmed = trimmed.Substring(0, 600) + "…";
            }

            return summary + Environment.NewLine + Environment.NewLine + "--- resposta API ---" + Environment.NewLine + trimmed;
        }

        private static string? TryReadErrorType(string payload)
        {
            try
            {
                return JObject.Parse(payload)["error"]?["type"]?.ToString();
            }
            catch
            {
                return null;
            }
        }

        private static string? TryReadErrorMessage(string payload)
        {
            try
            {
                return JObject.Parse(payload)["error"]?["message"]?.ToString();
            }
            catch
            {
                return null;
            }
        }
    }
}
