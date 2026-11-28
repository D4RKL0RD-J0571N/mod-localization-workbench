using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using ModTranslator.Domain.Models;
using ModTranslator.Domain.Operations;
using ModTranslator.Domain.Qa;
using ModTranslator.Domain.Workflow;

namespace ModTranslator.Persistence.Sqlite;

public sealed partial class LocProjStore
{
    private const int MaxPreviewCount = 40;

    #region Batch Find/Replace, Clean, & Bulk HITL Transitions

    /// <summary>
    /// Executes dry-run or committed Find &amp; Replace across selected or filtered units with HITL &amp; QA guards.
    /// </summary>
    public DataOperationResult ExecuteFindReplace(FindReplaceRequest req, string actorLabel = "local-user")
    {
        IReadOnlyList<TranslationUnitRowDto> units = LoadUnitsForOperation(req.BranchSlug, req.Scope, req.UnitIds, req.Filter);
        IReadOnlyList<GlossaryTermDto> terms = LoadAllGlossaryTerms();
        return RunBatchTransform(units, req.DryRun, actorLabel, "Batch find/replace", (unit, tx) =>
            EvaluateFindReplaceUnit(unit, req, terms, actorLabel, tx));
    }

    /// <summary>
    /// Executes dry-run or committed text cleaning and normalization across selected or filtered units.
    /// </summary>
    public DataOperationResult ExecuteBatchClean(BatchCleanRequest req, string actorLabel = "local-user")
    {
        IReadOnlyList<TranslationUnitRowDto> units = LoadUnitsForOperation(req.BranchSlug, req.Scope, req.UnitIds, req.Filter);
        IReadOnlyList<GlossaryTermDto> terms = LoadAllGlossaryTerms();
        return RunBatchTransform(units, req.DryRun, actorLabel, "Batch text clean", (unit, tx) =>
            EvaluateCleanUnit(unit, req, terms, actorLabel, tx));
    }

    /// <summary>
    /// Executes bulk HITL state transitions (Approve, Needs Review, Lock, Unlock, Reset, Accept Clean AI Candidates).
    /// </summary>
    public DataOperationResult ExecuteBulkStateTransition(BulkStateTransitionRequest req, string actorLabel = "local-user")
    {
        IReadOnlyList<TranslationUnitRowDto> units = LoadUnitsForOperation(req.BranchSlug, req.Scope, req.UnitIds, req.Filter);
        IReadOnlyList<GlossaryTermDto> terms = LoadAllGlossaryTerms();
        return RunBatchTransform(units, req.DryRun, actorLabel, $"Bulk {req.Action}", (unit, tx) =>
            EvaluateBulkTransitionUnit(unit, req, terms, actorLabel, tx));
    }

    #endregion

    #region Glossary, Container, & Database Maintenance

    /// <summary>
    /// Deletes a single glossary entry by primary key.
    /// </summary>
    public void DeleteGlossaryTerm(long termId)
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = "DELETE FROM glossary_terms WHERE term_id = $id;";
        cmd.Parameters.AddWithValue("$id", termId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Imports TSV or CSV glossary lines (<c>source\ttarget[\tkind]</c>) into <c>glossary_terms</c>.
    /// </summary>
    public int ImportGlossaryLines(string projectId, string rawDelimitedText)
    {
        int imported = 0;
        string[] lines = rawDelimitedText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (string rawLine in lines)
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;

            string[] parts = line.Contains('\t') ? line.Split('\t') : line.Split(',');
            if (parts.Length < 2 || string.IsNullOrWhiteSpace(parts[0]) || string.IsNullOrWhiteSpace(parts[1]))
                continue;

            GlossaryTermKind kind = parts.Length > 2 && Enum.TryParse<GlossaryTermKind>(parts[2].Trim(), true, out var parsed)
                ? parsed
                : GlossaryTermKind.Preferred;
            UpsertGlossaryTerm(projectId, parts[0].Trim(), parts[1].Trim(), kind);
            imported++;
        }

        return imported;
    }

    /// <summary>
    /// Removes an imported source container and cascades deletion of its units in SQLite.
    /// </summary>
    public bool RemoveContainer(string branchSlug, string relativePath)
    {
        long branchId = ResolveBranchId(branchSlug);
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = "DELETE FROM source_containers WHERE branch_id = $bid AND relative_path = $path;";
        cmd.Parameters.AddWithValue("$bid", branchId);
        cmd.Parameters.AddWithValue("$path", relativePath);
        return cmd.ExecuteNonQuery() > 0;
    }

    /// <summary>
    /// Rebuilds the FTS5 index, checkpoints WAL, and vacuums the <c>.locproj</c> database.
    /// </summary>
    public long OptimizeDatabase()
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO translation_units_fts(translation_units_fts) VALUES('rebuild');
            INSERT INTO tm_trigram_fts(tm_trigram_fts) VALUES('rebuild');
            PRAGMA wal_checkpoint(TRUNCATE);
            VACUUM;
            """;
        cmd.ExecuteNonQuery();
        return new FileInfo(DatabasePath).Length;
    }

    #endregion

    #region Private Evaluation Helpers

    private DataOperationResult RunBatchTransform(
        IReadOnlyList<TranslationUnitRowDto> units,
        bool dryRun,
        string actorLabel,
        string reason,
        Func<TranslationUnitRowDto, SqliteTransaction?, UnitEvalOutcome> evaluator)
    {
        int modified = 0, skippedProt = 0, skippedQa = 0;
        List<DataOperationPreviewItem> previews = [];

        using SqliteTransaction? tx = dryRun ? null : _conn.BeginTransaction();
        if (tx is not null)
            SetActorContext(ActorKind.QaBatchFix, actorLabel, allowProtectedEdit: true, tx);

        foreach (TranslationUnitRowDto unit in units)
        {
            UnitEvalOutcome outcome = evaluator(unit, tx);
            if (outcome.Kind == OutcomeKind.SkippedProtected) skippedProt++;
            else if (outcome.Kind == OutcomeKind.SkippedQa) skippedQa++;
            else if (outcome.Kind == OutcomeKind.Modified) modified++;

            if (outcome.Preview is not null && previews.Count < MaxPreviewCount)
                previews.Add(outcome.Preview);
        }

        tx?.Commit();
        return new DataOperationResult(units.Count, modified, skippedProt, skippedQa, dryRun, previews);
    }

    private UnitEvalOutcome EvaluateFindReplaceUnit(
        TranslationUnitRowDto unit,
        FindReplaceRequest req,
        IReadOnlyList<GlossaryTermDto> terms,
        string actorLabel,
        SqliteTransaction? tx)
    {
        if (IsProtectedForMutation(unit, req.AllowApprovedEdit, allowSameCommentOnly: req.TargetField == ReplaceTargetField.ReviewerComment))
            return Skipped(OutcomeKind.SkippedProtected, unit, unit.TargetText, "Locked/approved guard");

        string before = req.TargetField == ReplaceTargetField.ReviewerComment ? unit.ReviewerComment : unit.TargetText;
        (string after, bool changed) = TextCleaningEngine.ApplyFindReplace(before, req);
        if (!changed)
            return Unchanged();

        if (req.TargetField == ReplaceTargetField.ReviewerComment)
        {
            if (tx is not null)
                UpdateUnitCommentOnly(unit.UnitId, after, tx);
            return Modified(unit, before, after, unit.HitlState, unit.HitlState);
        }

        return CommitTargetMutation(unit, before, after, req.EnforcePlaceholderParity, terms, ActorKind.QaBatchFix, actorLabel, "Batch find/replace", tx);
    }

    private UnitEvalOutcome EvaluateCleanUnit(
        TranslationUnitRowDto unit,
        BatchCleanRequest req,
        IReadOnlyList<GlossaryTermDto> terms,
        string actorLabel,
        SqliteTransaction? tx)
    {
        if (IsProtectedForMutation(unit, req.AllowApprovedEdit))
            return Skipped(OutcomeKind.SkippedProtected, unit, unit.TargetText, "Locked/approved guard");

        string after = TextCleaningEngine.ApplyClean(unit.SourceText, unit.TargetText, req.Options);
        if (string.Equals(after, unit.TargetText, StringComparison.Ordinal))
            return Unchanged();

        return CommitTargetMutation(unit, unit.TargetText, after, enforceTagParity: true, terms, ActorKind.QaBatchFix, actorLabel, "Batch text clean", tx);
    }

    private UnitEvalOutcome EvaluateBulkTransitionUnit(
        TranslationUnitRowDto unit,
        BulkStateTransitionRequest req,
        IReadOnlyList<GlossaryTermDto> terms,
        string actorLabel,
        SqliteTransaction? tx)
    {
        if (unit.PexSafetyTier == PexSafetyTier.Tier3StructuralLocked)
            return Skipped(OutcomeKind.SkippedProtected, unit, unit.TargetText, "TIER_3 PEX locked");

        return req.Action switch
        {
            BulkTransitionAction.AcceptCleanAiCandidates => EvaluateAcceptAiCandidate(unit, terms, actorLabel, tx),
            BulkTransitionAction.ResetUntranslated => EvaluateResetUntranslated(unit, terms, actorLabel, tx),
            BulkTransitionAction.CopySourceAndApprove => EvaluateCopySourceAndApprove(unit, req.AllowApprovedEdit, terms, actorLabel, tx),
            _ => EvaluatePureStateChange(unit, req.Action, actorLabel, tx)
        };
    }

    private UnitEvalOutcome EvaluateCopySourceAndApprove(
        TranslationUnitRowDto unit,
        bool allowApprovedEdit,
        IReadOnlyList<GlossaryTermDto> terms,
        string actorLabel,
        SqliteTransaction? tx)
    {
        if (IsProtectedForMutation(unit, allowApprovedEdit))
            return Skipped(OutcomeKind.SkippedProtected, unit, unit.TargetText, "Locked/approved guard");

        string after = unit.SourceText;
        IReadOnlyList<QaIssue> issues = _qaLinter.Validate(
            unit.RecordSig, unit.SubrecordSig, unit.StringTableKind, unit.PexSafetyTier,
            unit.SourceText, after, unit.FuzDurationMs, terms);
        QaSeverity sev = DeterministicQaLinter.GetMaxSeverity(issues);
        HitlState nextState = !string.IsNullOrWhiteSpace(after) && sev != QaSeverity.Error
            ? HitlState.Approved
            : HitlState.HumanEdited;

        if (unit.TargetText == after && unit.HitlState == nextState)
            return Unchanged();

        if (tx is not null)
        {
            UpdateUnitTargetAndQa(unit.UnitId, after, unit.ReviewerComment, nextState, sev, issues, tx);
            AppendRevision(unit.UnitId, ActorKind.Human, actorLabel, unit.HitlState, nextState, unit.TargetText, after, "Copy source as final approved", tx);
            if (nextState == HitlState.Approved && !string.IsNullOrWhiteSpace(after))
                UpsertTmFromApprovedUnit(unit.SourceText, after, $"{unit.RecordSig}:{unit.SubrecordSig}", string.Empty, tx);
        }

        return Modified(unit, unit.TargetText, after, unit.HitlState, nextState);
    }

    private UnitEvalOutcome EvaluateAcceptAiCandidate(
        TranslationUnitRowDto unit,
        IReadOnlyList<GlossaryTermDto> terms,
        string actorLabel,
        SqliteTransaction? tx)
    {
        if (unit.HitlState is HitlState.Approved or HitlState.Locked or HitlState.HumanEdited)
            return Skipped(OutcomeKind.SkippedProtected, unit, unit.TargetText, "Already human-owned");

        (long cid, string text)? cand = LoadLatestCleanCandidate(unit.UnitId, tx);
        if (cand is null)
            return Unchanged();

        UnitEvalOutcome outcome = CommitTargetMutation(unit, unit.TargetText, cand.Value.text, true, terms, ActorKind.AiCandidateAccept, actorLabel, "Accept QA-clean AI candidate", tx);
        if (outcome.Kind == OutcomeKind.Modified && tx is not null)
            MarkCandidateStatus(cand.Value.cid, "ACCEPTED", tx);
        return outcome;
    }

    private UnitEvalOutcome EvaluateResetUntranslated(
        TranslationUnitRowDto unit,
        IReadOnlyList<GlossaryTermDto> terms,
        string actorLabel,
        SqliteTransaction? tx)
    {
        if (unit.HitlState == HitlState.Locked)
            return Skipped(OutcomeKind.SkippedProtected, unit, unit.TargetText, "Locked unit");
        if (string.IsNullOrEmpty(unit.TargetText) && unit.HitlState == HitlState.Untranslated)
            return Unchanged();

        return CommitTargetMutation(unit, unit.TargetText, string.Empty, enforceTagParity: false, terms, ActorKind.Human, actorLabel, "Reset to untranslated", tx);
    }

    private UnitEvalOutcome EvaluatePureStateChange(
        TranslationUnitRowDto unit,
        BulkTransitionAction action,
        string actorLabel,
        SqliteTransaction? tx)
    {
        HitlState? next = ResolveBulkNextState(unit, action);
        if (next is null)
            return action == BulkTransitionAction.ApproveQaClean && unit.QaSeverity == QaSeverity.Error
                ? Skipped(OutcomeKind.SkippedQa, unit, unit.TargetText, "QA Error blocks approval")
                : Unchanged();

        if (!HitlStateMachine.CanTransition(unit.HitlState, next.Value, ActorKind.Human, unit.QaSeverity, unit.PexSafetyTier))
            return Skipped(OutcomeKind.SkippedQa, unit, unit.TargetText, "State rule blocked transition");

        if (tx is not null)
        {
            UpdateUnitStateOnly(unit.UnitId, next.Value, tx);
            AppendRevision(unit.UnitId, ActorKind.Human, actorLabel, unit.HitlState, next.Value, unit.TargetText, unit.TargetText, $"Bulk {action}", tx);
        }

        return Modified(unit, unit.TargetText, unit.TargetText, unit.HitlState, next.Value);
    }

    private static HitlState? ResolveBulkNextState(TranslationUnitRowDto unit, BulkTransitionAction action) => action switch
    {
        BulkTransitionAction.ApproveQaClean when !string.IsNullOrWhiteSpace(unit.TargetText) && unit.QaSeverity != QaSeverity.Error && unit.HitlState is not HitlState.Approved and not HitlState.Locked => HitlState.Approved,
        BulkTransitionAction.MarkNeedsReview when unit.HitlState != HitlState.NeedsReview && unit.HitlState != HitlState.Locked => HitlState.NeedsReview,
        BulkTransitionAction.Lock when unit.HitlState != HitlState.Locked && !string.IsNullOrWhiteSpace(unit.TargetText) => HitlState.Locked,
        BulkTransitionAction.Unlock when unit.HitlState == HitlState.Locked => unit.QaSeverity != QaSeverity.Error ? HitlState.Approved : HitlState.HumanEdited,
        _ => null
    };

    private UnitEvalOutcome CommitTargetMutation(
        TranslationUnitRowDto unit,
        string before,
        string after,
        bool enforceTagParity,
        IReadOnlyList<GlossaryTermDto> terms,
        ActorKind actorKind,
        string actorLabel,
        string reason,
        SqliteTransaction? tx)
    {
        IReadOnlyList<QaIssue> issues = _qaLinter.Validate(
            unit.RecordSig, unit.SubrecordSig, unit.StringTableKind, unit.PexSafetyTier,
            unit.SourceText, after, unit.FuzDurationMs, terms);
        QaSeverity sev = DeterministicQaLinter.GetMaxSeverity(issues);
        if (enforceTagParity && issues.Any(i => i.RuleCode == "QA_TAG_PARITY"))
            return Skipped(OutcomeKind.SkippedQa, unit, after, "Blocked by placeholder parity guard");

        HitlState nextState = string.IsNullOrWhiteSpace(after)
            ? HitlState.Untranslated
            : (unit.HitlState == HitlState.Approved && sev != QaSeverity.Error ? HitlState.Approved : HitlState.HumanEdited);

        if (tx is not null)
        {
            UpdateUnitTargetAndQa(unit.UnitId, after, unit.ReviewerComment, nextState, sev, issues, tx);
            AppendRevision(unit.UnitId, actorKind, actorLabel, unit.HitlState, nextState, before, after, reason, tx);
        }

        return Modified(unit, before, after, unit.HitlState, nextState);
    }

    private static bool IsProtectedForMutation(TranslationUnitRowDto unit, bool allowApprovedEdit, bool allowSameCommentOnly = false)
    {
        if (unit.PexSafetyTier == PexSafetyTier.Tier3StructuralLocked)
            return true;
        if (!allowSameCommentOnly && unit.HitlState == HitlState.Locked)
            return true;
        return !allowApprovedEdit && unit.HitlState == HitlState.Approved;
    }

    private (long CandidateId, string Text)? LoadLatestCleanCandidate(long unitId, SqliteTransaction? tx)
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT candidate_id, candidate_text FROM ai_candidates WHERE unit_id = $uid AND status = 'PENDING_REVIEW' AND qa_passed = 1 ORDER BY candidate_id DESC LIMIT 1;";
        cmd.Parameters.AddWithValue("$uid", unitId);
        using SqliteDataReader r = cmd.ExecuteReader();
        return r.Read() ? (r.GetInt64(0), r.GetString(1)) : null;
    }

    private void UpdateUnitCommentOnly(long unitId, string comment, SqliteTransaction tx)
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE translation_units SET reviewer_comment = $cmt, updated_at_utc = $now WHERE unit_id = $uid;";
        cmd.Parameters.AddWithValue("$cmt", comment);
        cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$uid", unitId);
        cmd.ExecuteNonQuery();
    }

    private void UpdateUnitStateOnly(long unitId, HitlState next, SqliteTransaction tx)
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE translation_units SET hitl_state = $st, updated_at_utc = $now WHERE unit_id = $uid;";
        cmd.Parameters.AddWithValue("$st", ToDbHitlState(next));
        cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$uid", unitId);
        cmd.ExecuteNonQuery();
    }

    private void MarkCandidateStatus(long candidateId, string status, SqliteTransaction tx)
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE ai_candidates SET status = $st WHERE candidate_id = $cid;";
        cmd.Parameters.AddWithValue("$st", status);
        cmd.Parameters.AddWithValue("$cid", candidateId);
        cmd.ExecuteNonQuery();
    }

    private enum OutcomeKind { Unchanged, Modified, SkippedProtected, SkippedQa }
    private sealed record UnitEvalOutcome(OutcomeKind Kind, DataOperationPreviewItem? Preview);

    private static UnitEvalOutcome Unchanged() => new(OutcomeKind.Unchanged, null);
    private static UnitEvalOutcome Modified(TranslationUnitRowDto u, string before, string after, HitlState prev, HitlState next) =>
        new(OutcomeKind.Modified, new DataOperationPreviewItem(u.UnitId, u.FormKey, u.Edid, before, after, prev, next));
    private static UnitEvalOutcome Skipped(OutcomeKind kind, TranslationUnitRowDto u, string candidate, string reason) =>
        new(kind, new DataOperationPreviewItem(u.UnitId, u.FormKey, u.Edid, u.TargetText, candidate, u.HitlState, u.HitlState, reason));

    #endregion
}
