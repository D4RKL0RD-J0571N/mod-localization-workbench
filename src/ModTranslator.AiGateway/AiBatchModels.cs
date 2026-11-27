using System.Text.Json.Serialization;

namespace ModTranslator.AiGateway;

/// <summary>
/// Supported AI inference provider adapters (HTTP endpoints, local CLI agents, and MCP tools).
/// </summary>
public enum AiProviderKind
{
    LmStudio,
    Ollama,
    Gemini,
    OpenAiCompat,
    CliAgent,
    McpClient,
    McpServer
}

/// <summary>
/// Configuration and filtering parameters for an AI batch translation job.
/// </summary>
public sealed record AiBatchRequest(
    string BranchSlug,
    AiProviderKind ProviderKind,
    string EndpointUrl,
    string ModelId,
    string? ApiKey,
    string SourceLocale,
    string TargetLocale,
    IReadOnlyList<string> RecordSigs,
    int BatchSize = 10,
    int MaxConcurrency = 2,
    int MaxUnits = 200,
    string? CliCommand = null,
    string? CliArgsTemplate = null,
    string? McpCommand = null,
    IReadOnlyList<string>? McpArgs = null,
    string? McpToolName = null);

/// <summary>
/// Pre-flight estimation displayed to the user prior to running inference.
/// </summary>
public sealed record AiPreflightEstimate(
    int EligibleUnitCount,
    int ExcludedProtectedCount,
    int ExcludedPexLockedCount,
    int BatchCount,
    int EstimatedInputTokens,
    int EstimatedOutputTokens,
    decimal EstimatedCostUsd,
    bool IsLocalEndpoint);

/// <summary>
/// Strict structured output item enforced via JSON Schema extraction.
/// </summary>
public sealed record AiStructuredTranslationItem(
    [property: JsonPropertyName("unit_id")] long UnitId,
    [property: JsonPropertyName("translated_text")] string TranslatedText,
    [property: JsonPropertyName("notes")] string Notes);

/// <summary>
/// Envelope expected from structured JSON schema responses.
/// </summary>
public sealed record AiStructuredBatchResponse(
    [property: JsonPropertyName("translations")] IReadOnlyList<AiStructuredTranslationItem> Translations);

/// <summary>
/// Internal provider invocation result carrying token usage.
/// </summary>
public sealed record AiProviderCallResult(
    IReadOnlyList<AiStructuredTranslationItem> Items,
    int InputTokens,
    int OutputTokens);

/// <summary>
/// Progress update emitted during bounded-concurrency batch execution.
/// </summary>
public sealed record AiBatchProgress(
    string JobId,
    int CompletedBatches,
    int TotalBatches,
    int CandidatesCreated,
    int QaFailedCount,
    string Status);

/// <summary>
/// Discovered local server, environment key, CLI runner, or MCP config entry.
/// </summary>
public sealed record DetectedAiEndpointDto(
    string Id,
    string Label,
    AiProviderKind ProviderKind,
    string EndpointOrCommand,
    string ArgsTemplate,
    IReadOnlyList<string> AvailableModels,
    bool IsOnline,
    bool HasEnvApiKey,
    int LatencyMs,
    string Notes);

/// <summary>
/// Tool descriptor discovered from an external MCP <c>stdio</c> server.
/// </summary>
public sealed record McpToolInfoDto(
    string Name,
    string Description,
    string InputSchemaJson);

/// <summary>
/// Result returned by live connection verification in the AI Connection Modal.
/// </summary>
public sealed record AiConnectionProbeResult(
    bool Success,
    string Message,
    IReadOnlyList<string> DiscoveredModels,
    IReadOnlyList<McpToolInfoDto> McpTools,
    int LatencyMs);

/// <summary>
/// Database constraint helpers for AI provider identifiers.
/// </summary>
public static class AiProviderMappings
{
    /// <summary>
    /// Converts <see cref="AiProviderKind"/> to the canonical SQLite <c>provider_kind</c> literal.
    /// </summary>
    public static string ToDbProviderKind(AiProviderKind kind) => kind switch
    {
        AiProviderKind.LmStudio => "LM_STUDIO",
        AiProviderKind.Ollama => "OLLAMA",
        AiProviderKind.Gemini => "GEMINI",
        AiProviderKind.OpenAiCompat => "OPENAI_COMPAT",
        AiProviderKind.CliAgent => "CLI_AGENT",
        AiProviderKind.McpClient => "MCP_CLIENT",
        AiProviderKind.McpServer => "MCP_SERVER",
        _ => "OPENAI_COMPAT"
    };
}
