using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;

namespace ModTranslator.AiGateway;

/// <summary>
/// Provider adapter for OpenAI-compatible endpoints (LM Studio <c>localhost:1234/v1</c>,
/// Ollama <c>localhost:11434/v1</c>, and OpenAI) using .NET 9 <see cref="JsonSchemaExporter"/>.
/// </summary>
public sealed class OpenAiCompatibleProvider
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(4) };
    private static readonly JsonNode ResponseSchemaNode = JsonSchemaExporter.GetJsonSchemaAsNode(
        JsonSerializerOptions.Default,
        typeof(AiStructuredBatchResponse));

    #region Public Inference Call

    /// <summary>
    /// Executes one structured-output translation batch against an OpenAI-compatible chat endpoint.
    /// </summary>
    public async Task<AiProviderCallResult> TranslateBatchAsync(
        AiBatchRequest config,
        string systemPrompt,
        string userPrompt,
        CancellationToken ct)
    {
        string url = $"{config.EndpointUrl.TrimEnd('/')}/chat/completions";
        object body = BuildRequestBody(config.ModelId, systemPrompt, userPrompt);

        using HttpRequestMessage req = new(HttpMethod.Post, url)
        {
            Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
        };

        string? apiKey = !string.IsNullOrWhiteSpace(config.ApiKey)
            ? config.ApiKey
            : Environment.GetEnvironmentVariable("OPENAI_API_KEY") ?? Environment.GetEnvironmentVariable("OPENROUTER_API_KEY");

        if (!string.IsNullOrWhiteSpace(apiKey))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        using HttpResponseMessage res = await Http.SendAsync(req, ct);
        string raw = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
            throw new InvalidOperationException($"AI endpoint error ({(int)res.StatusCode}): {raw}");

        return ParseResponse(raw);
    }

    #endregion

    #region Payload & Parsing Helpers

    private static object BuildRequestBody(string modelId, string systemPrompt, string userPrompt) => new
    {
        model = modelId,
        temperature = 0.2,
        messages = new object[]
        {
            new { role = "system", content = systemPrompt },
            new { role = "user", content = userPrompt }
        },
        response_format = new
        {
            type = "json_schema",
            json_schema = new
            {
                name = "bethesda_translation_batch",
                strict = true,
                schema = ResponseSchemaNode
            }
        }
    };

    private static AiProviderCallResult ParseResponse(string rawJson)
    {
        using JsonDocument doc = JsonDocument.Parse(rawJson);
        JsonElement root = doc.RootElement;
        string content = root.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "{}";

        int inTok = 0;
        int outTok = 0;
        if (root.TryGetProperty("usage", out JsonElement usage))
        {
            inTok = usage.TryGetProperty("prompt_tokens", out JsonElement pt) ? pt.GetInt32() : 0;
            outTok = usage.TryGetProperty("completion_tokens", out JsonElement ct) ? ct.GetInt32() : 0;
        }

        IReadOnlyList<AiStructuredTranslationItem> items = StructuredJsonExtractor.ExtractItems(content);
        return new AiProviderCallResult(items, inTok, outTok);
    }

    #endregion
}
