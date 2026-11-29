using ModTranslator.Domain.Dictionaries;

namespace ModTranslator.Domain.Models;

/// <summary>Classification of cross-mod consistency divergence detected in a multi-container branch.</summary>
public enum ConsistencyConflictKind
{
    FormKeyDivergence = 0,
    SourceTextDivergence = 1,
    OfficialDictionaryDivergence = 2
}

/// <summary>One competing translation variant within a <see cref="ConsistencyConflictDto"/>.</summary>
public sealed record ConsistencyVariantDto(
    string TargetText,
    int OccurrenceCount,
    IReadOnlyList<long> UnitIds,
    IReadOnlyList<string> Containers,
    bool IsOfficialBase = false);

/// <summary>Cross-mod or base-game translation conflict actionable via 1-click unification.</summary>
public sealed record ConsistencyConflictDto(
    string ConflictKey,
    ConsistencyConflictKind Kind,
    SemanticDomain Domain,
    string FormKey,
    string SourceText,
    IReadOnlyList<long> AllUnitIds,
    IReadOnlyList<ConsistencyVariantDto> Variants);

/// <summary>Summary report returned by the Cross-Mod Consistency Auditor.</summary>
public sealed record ConsistencyAuditReport(
    string BranchSlug,
    int TotalEvaluatedUnits,
    int FormKeyConflictCount,
    int SourceTextConflictCount,
    int OfficialDivergenceCount,
    IReadOnlyList<ConsistencyConflictDto> Conflicts);
