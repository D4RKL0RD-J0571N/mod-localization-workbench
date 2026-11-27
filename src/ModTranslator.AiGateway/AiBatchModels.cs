using System.Text.Json.Serialization;

namespace ModTranslator.AiGateway;

/// <summary>
/// Supported AI inference provider adapters (local and cloud).
/// </summary>
public enum AiProviderKind
{
    LmStudio,
    Ollama,
    Gemini,
    OpenAiCompat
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
    int MaxUnits = 200);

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
/// Strict structured output item enforced via .NET 9 <c>JsonSchemaExporter</c>.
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
