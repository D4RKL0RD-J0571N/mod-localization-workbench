using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;

namespace ModTranslator.AiGateway;

/// <summary>
/// Provider adapter for the Google Gemini <c>generateContent</c> REST API with structured JSON schema output.
/// </summary>
public sealed class GeminiRestProvider
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(4) };
    private static readonly JsonNode ResponseSchemaNode = JsonSchemaExporter.GetJsonSchemaAsNode(
        JsonSerializerOptions.Default,
        typeof(AiStructuredBatchResponse));

    #region Public Inference Call

    /// <summary>
    /// Executes one structured translation batch against Gemini <c>generateContent</c>.
    /// </summary>
    public async Task<AiProviderCallResult> TranslateBatchAsync(
        AiBatchRequest config,
        string systemPrompt,
        string userPrompt,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(config.ApiKey))
            throw new InvalidOperationException("Gemini API key is required for Gemini provider.");

        string baseUrl = string.IsNullOrWhiteSpace(config.EndpointUrl)
            ? "https://generativelanguage.googleapis.com/v1beta"
            : config.EndpointUrl.TrimEnd('/');
        string url = $"{baseUrl}/models/{config.ModelId}:generateContent?key={Uri.EscapeDataString(config.ApiKey)}";

        object payload = new
        {
            systemInstruction = new { parts = new[] { new { text = systemPrompt } } },
            contents = new[] { new { role = "user", parts = new[] { new { text = userPrompt } } } },
            generationConfig = new
            {
                temperature = 0.2,
                responseMimeType = "application/json",
                responseSchema = ResponseSchemaNode
            }
        };

        using HttpResponseMessage res = await Http.PostAsync(
            url,
            new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
            ct);

        string raw = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
            throw new InvalidOperationException($"Gemini error ({(int)res.StatusCode}): {raw}");

        return ParseGeminiResponse(raw);
    }

    private static AiProviderCallResult ParseGeminiResponse(string rawJson)
    {
        using JsonDocument doc = JsonDocument.Parse(rawJson);
        JsonElement root = doc.RootElement;
        string text = root.GetProperty("candidates")[0]
            .GetProperty("content")
            .GetProperty("parts")[0]
            .GetProperty("text")
            .GetString() ?? "{}";

        int inTok = 0;
        int outTok = 0;
        if (root.TryGetProperty("usageMetadata", out JsonElement usage))
        {
            inTok = usage.TryGetProperty("promptTokenCount", out JsonElement pt) ? pt.GetInt32() : 0;
            outTok = usage.TryGetProperty("candidatesTokenCount", out JsonElement ct) ? ct.GetInt32() : 0;
        }

        AiStructuredBatchResponse? parsed = JsonSerializer.Deserialize<AiStructuredBatchResponse>(text);
        return new AiProviderCallResult(parsed?.Translations ?? [], inTok, outTok);
    }

    #endregion
}
