namespace ModTranslator.Domain.Dictionaries;

/// <summary>Formalized 6-level matching cascade levels (N1–N6).</summary>
public enum CascadeMatchLevel
{
    None = 0,
    N1ExactIdentity = 1,
    N2ExactDomain = 2,
    N3ExactGlobal = 3,
    N4Structural = 4,
    N5SubSegment = 5,
    N6LlmContextual = 6
}

/// <summary>
/// Interactive word/phrase hint produced by N5 sub-segment analysis.
/// Never auto-overwrites targets; surfaces visual chips and feeds canonical terms into N6 LLM/MCP prompts.
/// </summary>
public sealed record SubSegmentTermHint(
    string SourceTerm,
    string TargetTerm,
    SemanticDomain Domain,
    int NgramLength,
    double ConfidencePct,
    double StabilityRatio,
    double ShannonEntropy,
    int SupportCount,
    string SourceDictId);

/// <summary>Explainable evaluation result produced by <c>StackedDictionaryMatcher</c> for a single translation unit.</summary>
public sealed record CascadeMatchResult(
    long UnitId,
    CascadeMatchLevel Level,
    string? ProposedTargetText,
    double ConfidencePct,
    double StabilityRatio,
    double ShannonEntropy,
    bool EligibleForAutoFill,
    string? BlockedReason,
    string? SourceDictId,
    SemanticDomain Domain,
    IReadOnlyList<SubSegmentTermHint> SubSegmentHints);

/// <summary>Aggregate report returned after applying a stacked dictionary cascade to a project branch.</summary>
public sealed record CascadeApplySummary(
    int EvaluatedUnits,
    int AutoFilledCount,
    int N1Count,
    int N2Count,
    int N3Count,
    int N4Count,
    int N4DegradedAmbiguousCount,
    int N5HintedUnitsCount,
    int SkippedProtectedCount,
    long ElapsedMilliseconds);
