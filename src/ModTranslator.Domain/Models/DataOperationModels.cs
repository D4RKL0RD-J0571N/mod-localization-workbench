namespace ModTranslator.Domain.Models;

/// <summary>
/// Target selection scope for batch data operations.
/// </summary>
public enum BatchScopeKind
{
    SelectedIds,
    CurrentFilter
}

/// <summary>
/// Field targeted by Find &amp; Replace operations.
/// </summary>
public enum ReplaceTargetField
{
    TargetText,
    ReviewerComment
}

/// <summary>
/// Target workflow action for bulk HITL state transitions.
/// </summary>
public enum BulkTransitionAction
{
    ApproveQaClean,
    MarkNeedsReview,
    Lock,
    Unlock,
    ResetUntranslated,
    AcceptCleanAiCandidates,
    CopySourceAndApprove
}

/// <summary>
/// Matching strategy for spreadsheet clipboard/TSV/CSV paste operations.
/// </summary>
public enum SpreadsheetPasteMode
{
    AutoDetect,
    KeyedRows,
    PositionalTargets
}

/// <summary>
/// Request payload for dry-run or committed Find &amp; Replace across selected or filtered units.
/// </summary>
public sealed record FindReplaceRequest(
    string BranchSlug,
    BatchScopeKind Scope,
    IReadOnlyList<long>? UnitIds,
    UnitQueryFilter? Filter,
    ReplaceTargetField TargetField,
    string FindPattern,
    string ReplaceWith,
    bool UseRegex = false,
    bool CaseSensitive = false,
    bool AllowApprovedEdit = false,
    bool EnforcePlaceholderParity = true,
    bool DryRun = true);

/// <summary>
/// Configurable text normalization and cleanup flags.
/// </summary>
public sealed record CleanUnitsOptions(
    bool TrimWhitespace = true,
    bool CollapseSpaces = true,
    bool NormalizeLineEndings = true,
    bool NormalizeTypography = false,
    bool StripControlChars = true,
    bool ClearIdenticalToSource = false,
    bool CopySourceIfEmpty = false);

/// <summary>
/// Request payload for batch text cleanup across selected or filtered units.
/// </summary>
public sealed record BatchCleanRequest(
    string BranchSlug,
    BatchScopeKind Scope,
    IReadOnlyList<long>? UnitIds,
    UnitQueryFilter? Filter,
    CleanUnitsOptions Options,
    bool AllowApprovedEdit = false,
    bool DryRun = true);

/// <summary>
/// Request payload for bulk workflow state transitions or accepting QA-clean AI candidates.
/// </summary>
public sealed record BulkStateTransitionRequest(
    string BranchSlug,
    BatchScopeKind Scope,
    IReadOnlyList<long>? UnitIds,
    UnitQueryFilter? Filter,
    BulkTransitionAction Action,
    bool DryRun = false,
    bool AllowApprovedEdit = false);

/// <summary>
/// Request payload for pasting Excel/TSV/CSV rows into the workbench grid.
/// </summary>
public sealed record SpreadsheetPasteRequest(
    string BranchSlug,
    SpreadsheetPasteMode Mode,
    string RawText,
    IReadOnlyList<long>? TargetUnitIds = null,
    bool ApproveApplied = false,
    bool AllowApprovedEdit = false,
    bool EnforcePlaceholderParity = true,
    bool DryRun = true);

/// <summary>
/// Request payload for propagating non-empty translations to identical untranslated source strings.
/// </summary>
public sealed record PropagateSameSourceRequest(
    string BranchSlug,
    long? SeedUnitId = null,
    bool AcrossAllBranches = false,
    bool ApprovePropagated = false);

/// <summary>
/// Result summary returned by identical-source propagation.
/// </summary>
public sealed record PropagateSameSourceResult(
    int FilledCount,
    int BranchesTouched);

/// <summary>
/// Request payload for Excel-style Fill Down across ordered checked unit IDs.
/// </summary>
public sealed record FillDownRequest(
    string BranchSlug,
    IReadOnlyList<long> OrderedUnitIds,
    bool ApproveApplied = false,
    bool AllowApprovedEdit = false,
    bool DryRun = false);

/// <summary>
/// Result summary returned by atomic revision-log Undo.
/// </summary>
public sealed record UndoOperationResult(
    int RevertedCount,
    long? FocusUnitId,
    string Summary);

/// <summary>
/// Per-unit before/after preview entry returned by dry-run or completed batch operations.
/// </summary>
public sealed record DataOperationPreviewItem(
    long UnitId,
    string FormKey,
    string Edid,
    string BeforeText,
    string AfterText,
    HitlState PrevState,
    HitlState NextState,
    string? SkippedReason = null);

/// <summary>
/// Summary report returned by Find &amp; Replace, Batch Clean, and Bulk State Transition operations.
/// </summary>
public sealed record DataOperationResult(
    int TotalEvaluated,
    int ModifiedCount,
    int SkippedProtectedCount,
    int SkippedQaGuardCount,
    bool DryRun,
    IReadOnlyList<DataOperationPreviewItem> Previews);
