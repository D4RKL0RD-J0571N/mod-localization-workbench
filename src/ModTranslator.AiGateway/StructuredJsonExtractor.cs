using System.Text.Json;

namespace ModTranslator.AiGateway;

/// <summary>
/// Extracts structured batch translation JSON payloads from raw HTTP, CLI, or MCP tool responses,
/// tolerating markdown code fences or surrounding conversational text.
/// </summary>
public static class StructuredJsonExtractor
{
    private static readonly JsonSerializerOptions ReadOpts = new() { PropertyNameCaseInsensitive = true };

    #region Public Extraction API

    /// <summary>
    /// Parses a structured list of <see cref="AiStructuredTranslationItem"/> from text or JSON output.
    /// </summary>
    public static IReadOnlyList<AiStructuredTranslationItem> ExtractItems(string rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
            return [];

        string candidate = UnwrapMarkdownFence(rawText.Trim());
        if (TryDeserializeEnvelopeOrArray(candidate, out var direct))
            return direct;

        string? sliced = SliceBalancedJson(candidate);
        if (!string.IsNullOrEmpty(sliced) && TryDeserializeEnvelopeOrArray(sliced, out var recovered))
            return recovered;

        throw new InvalidDataException("Model output did not contain valid JSON translations payload.");
    }

    #endregion

    #region JSON Normalization Helpers

    private static string UnwrapMarkdownFence(string text)
    {
        if (!text.StartsWith("```", StringComparison.Ordinal))
            return text;

        int firstNewline = text.IndexOf('\n');
        int lastFence = text.LastIndexOf("```", StringComparison.Ordinal);
        if (firstNewline >= 0 && lastFence > firstNewline)
            return text[(firstNewline + 1)..lastFence].Trim();

        return text;
    }

    private static bool TryDeserializeEnvelopeOrArray(string json, out IReadOnlyList<AiStructuredTranslationItem> items)
    {
        items = [];
        try
        {
            if (json.StartsWith('['))
            {
                items = JsonSerializer.Deserialize<List<AiStructuredTranslationItem>>(json, ReadOpts) ?? [];
                return true;
            }

            if (json.StartsWith('{'))
            {
                AiStructuredBatchResponse? env = JsonSerializer.Deserialize<AiStructuredBatchResponse>(json, ReadOpts);
                if (env?.Translations is not null)
                {
                    items = env.Translations;
                    return true;
                }
            }
        }
        catch (JsonException)
        {
            return false;
        }

        return false;
    }

    private static string? SliceBalancedJson(string text)
    {
        int objIdx = text.IndexOf('{');
        int arrIdx = text.IndexOf('[');
        int start = (objIdx, arrIdx) switch
        {
            ( >= 0, >= 0) => Math.Min(objIdx, arrIdx),
            ( >= 0, _) => objIdx,
            (_, >= 0) => arrIdx,
            _ => -1
        };
        if (start < 0)
            return null;

        char close = text[start] == '{' ? '}' : ']';
        int end = text.LastIndexOf(close);
        return end > start ? text[start..(end + 1)] : null;
    }

    #endregion
}
