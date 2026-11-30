namespace ModTranslator.Domain.Models;

/// <summary>
/// Lightweight unit model produced by clean-room binary extractors prior to persistence.
/// </summary>
public sealed record ExtractedTranslationUnit(
    string StableUnitKey,
    string FormKey,
    string RecordSig,
    string Edid,
    string SubrecordSig,
    int SubrecordIndex,
    StringTableKind StringTableKind,
    uint? ExternalStringId,
    int? PexStringIndex,
    PexSafetyTier PexSafetyTier,
    string SourceText,
    string SourceHashSha256,
    string? SpeakerFormKey,
    string? QuestFormKey,
    string? DialFormKey,
    int? FuzDurationMs,
    string? MetadataNote = null);

/// <summary>
/// Virtualized grid row DTO sent to the React workbench UI.
/// </summary>
public sealed record TranslationUnitRowDto(
    long UnitId,
    string StableUnitKey,
    string FormKey,
    string RecordSig,
    string Edid,
    string SubrecordSig,
    int SubrecordIndex,
    StringTableKind StringTableKind,
    PexSafetyTier PexSafetyTier,
    string SourceText,
    string TargetText,
    HitlState HitlState,
    UpstreamDiffStatus DiffStatus,
    string? PreviousSourceText,
    QaSeverity QaSeverity,
    string QaReportJson,
    string? SpeakerFormKey,
    string? QuestFormKey,
    string? DialFormKey,
    int? FuzDurationMs,
    string ReviewerComment,
    string ContainerPath,
    string UpdatedAtUtc,
    string RereadingText = "",
    bool QueuedForMcp = false,
    string McpQueueNote = "",
    string? McpQueuedAtUtc = null);

/// <summary>
/// Single deterministic QA issue emitted by <see cref="Qa.DeterministicQaLinter"/>.
/// </summary>
public sealed record QaIssue(
    string RuleCode,
    QaSeverity Severity,
    string Message);

/// <summary>
/// Paged query parameters sent by the virtualized grid.
/// </summary>
public sealed record UnitQueryFilter(
    string BranchSlug,
    int Offset = 0,
    int Limit = 100,
    IReadOnlyList<HitlState>? HitlStates = null,
    IReadOnlyList<UpstreamDiffStatus>? DiffStatuses = null,
    IReadOnlyList<QaSeverity>? QaSeverities = null,
    IReadOnlyList<string>? RecordSigs = null,
    string? ContainerPath = null,
    string? SearchQuery = null,
    string SortField = "unitId",
    string SortDirection = "ASC",
    SearchMode SearchMode = SearchMode.Smart,
    SearchScope SearchScope = SearchScope.All,
    bool CaseSensitive = false,
    TargetPresenceFilter TargetPresence = TargetPresenceFilter.All,
    IReadOnlyList<PexSafetyTier>? PexSafetyTiers = null,
    string? IdentityFilter = null,
    string? RecordFilter = null,
    string? SourceFilter = null,
    string? TargetFilter = null,
    bool OnlyQueuedForMcp = false,
    IReadOnlyList<long>? UnitIds = null,
    IReadOnlyList<string>? FormKeys = null);

/// <summary>
/// Paged response payload containing rows and live facet counters.
/// </summary>
public sealed record UnitPageResult(
    int TotalMatched,
    IReadOnlyList<TranslationUnitRowDto> Rows,
    IReadOnlyDictionary<string, int> StateCounts,
    IReadOnlyDictionary<string, int> DiffCounts,
    IReadOnlyDictionary<string, int> QaCounts,
    IReadOnlyDictionary<string, int>? RecordCounts = null,
    int QueuedMcpCount = 0);
