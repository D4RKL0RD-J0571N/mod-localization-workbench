namespace ModTranslator.Domain.Models;

/// <summary>
/// Node inside the resolved Bethesda relational context graph.
/// </summary>
public sealed record ContextEntity(
    string FormKey,
    ContextEntityKind Kind,
    string Edid,
    string DisplayName,
    string MetadataJson);

/// <summary>
/// Directed edge linking two entities in the relational context graph.
/// </summary>
public sealed record ContextEdge(
    string FromFormKey,
    string ToFormKey,
    ContextEdgeKind Kind,
    int Ordinal = 0);

/// <summary>
/// Resolved speaker profile for dialogue and NPC context display.
/// </summary>
public sealed record SpeakerProfileDto(
    string FormKey,
    string Edid,
    string DisplayName,
    string Gender,
    string Race,
    string VoiceType);

/// <summary>
/// Resolved quest or topic summary.
/// </summary>
public sealed record QuestSummaryDto(
    string FormKey,
    string Edid,
    string DisplayName);

/// <summary>
/// Neighboring dialogue line within a shared <c>DIAL</c> topic thread.
/// </summary>
public sealed record DialogueLinePreview(
    long UnitId,
    string SpeakerName,
    string SourceText,
    string TargetText,
    bool IsCurrent);

/// <summary>
/// Ranked fuzzy or exact match retrieved from offline Translation Memory.
/// </summary>
public sealed record TmMatchDto(
    long TmId,
    string SourceText,
    string TargetText,
    double Similarity,
    string Provenance,
    string OriginBranchSlug);

/// <summary>
/// Glossary term configured for project terminology enforcement and AI slicing.
/// </summary>
public sealed record GlossaryTermDto(
    long TermId,
    string SourceTerm,
    string TargetTerm,
    string MatchMode,
    GlossaryTermKind TermKind,
    string GenderHint,
    string DomainScope,
    string Notes);

/// <summary>
/// Isolated AI translation candidate awaiting human review.
/// </summary>
public sealed record AiCandidateDto(
    long CandidateId,
    long UnitId,
    string JobId,
    string ProviderKind,
    string ModelId,
    string CandidateText,
    string RationaleNote,
    bool QaPassed,
    string QaIssuesJson,
    string Status,
    string CreatedAtUtc);

/// <summary>
/// Immutable revision log entry.
/// </summary>
public sealed record RevisionEntryDto(
    long RevId,
    long UnitId,
    string ActorKind,
    string ActorLabel,
    string PrevState,
    string NewState,
    string PrevTargetText,
    string NewTargetText,
    string Reason,
    string CreatedAtUtc);

/// <summary>
/// Tracked binary texture/video localization task (e.g., Wanted Posters).
/// </summary>
public sealed record AssetTaskDto(
    long AssetTaskId,
    string RelativeAssetPath,
    string AssetKind,
    string SourceSha256,
    string TranscribedSourceText,
    string ApprovedTargetText,
    string QaStatus,
    string? LocalizedFilePath,
    string FomodGroupKey,
    string Notes);

/// <summary>
/// Aggregated inspector view returned when selecting a unit in the workbench grid.
/// </summary>
public sealed record UnitContextInspectorDto(
    TranslationUnitRowDto Unit,
    SpeakerProfileDto? Speaker,
    QuestSummaryDto? Quest,
    string? TopicTitle,
    string? CallSiteNote,
    IReadOnlyList<DialogueLinePreview> DialogueThread,
    IReadOnlyList<TmMatchDto> TmMatches,
    IReadOnlyList<GlossaryTermDto> GlossaryHits,
    IReadOnlyList<AiCandidateDto> AiCandidates,
    IReadOnlyList<RevisionEntryDto> Revisions);
