using Microsoft.Data.Sqlite;
using ModTranslator.Domain.Models;
using ModTranslator.Domain.Operations;
using ModTranslator.Domain.Qa;

namespace ModTranslator.Persistence.Sqlite;

public sealed partial class LocProjStore
{
    #region Identical-Source Propagation & Fill Down

    /// <summary>
    /// Copies translated text from a seed unit or all edited/approved units in the branch
    /// to matching untranslated units with identical <c>source_hash_sha256</c>.
    /// </summary>
    public PropagateSameSourceResult PropagateIdenticalSources(PropagateSameSourceRequest req, string actorLabel = "local-user")
    {
        long sourceBranchId = ResolveBranchId(req.BranchSlug);
        Dictionary<string, string> hashToTarget = BuildPropagationMap(sourceBranchId, req.SeedUnitId);
        if (hashToTarget.Count == 0)
            return new PropagateSameSourceResult(0, 0);

        List<long> targetBranchIds = req.AcrossAllBranches ? LoadAllBranchIds() : [sourceBranchId];
        IReadOnlyList<GlossaryTermDto> terms = LoadAllGlossaryTerms();
        int filled = 0;
        int branchesTouched = 0;

        using SqliteTransaction tx = _conn.BeginTransaction();
        SetActorContext(ActorKind.TmPrefill, actorLabel, allowProtectedEdit: true, tx);

        foreach (long bid in targetBranchIds)
        {
            int branchFilled = ApplyPropagationToBranch(bid, req.BranchSlug, hashToTarget, req.ApprovePropagated, terms, actorLabel, tx);
            if (branchFilled > 0) branchesTouched++;
            filled += branchFilled;
        }

        tx.Commit();
        return new PropagateSameSourceResult(filled, branchesTouched);
    }

    /// <summary>
    /// Excel-style Fill Down across ordered checked unit IDs using the first row's target (or source if empty).
    /// </summary>
    public DataOperationResult ExecuteFillDown(FillDownRequest req, string actorLabel = "local-user")
    {
        if (req.OrderedUnitIds.Count < 2)
            return new DataOperationResult(req.OrderedUnitIds.Count, 0, 0, 0, req.DryRun, []);

        long branchId = ResolveBranchId(req.BranchSlug);
        Dictionary<long, TranslationUnitRowDto> map = LoadUnitsByIds(branchId, req.OrderedUnitIds).ToDictionary(u => u.UnitId);
        if (!map.TryGetValue(req.OrderedUnitIds[0], out TranslationUnitRowDto? seed))
            return new DataOperationResult(0, 0, 0, 0, req.DryRun, []);

        string fillValue = string.IsNullOrEmpty(seed.TargetText) ? seed.SourceText : seed.TargetText;
        List<TranslationUnitRowDto> targets = req.OrderedUnitIds.Skip(1).Where(map.ContainsKey).Select(id => map[id]).ToList();
        IReadOnlyList<GlossaryTermDto> terms = LoadAllGlossaryTerms();

        return RunBatchTransform(targets, req.DryRun, actorLabel, "Spreadsheet fill down", (unit, tx) =>
            ApplyTargetValueWithApproval(unit, fillValue, req.AllowApprovedEdit, req.ApproveApplied, enforceTagParity: true, terms, actorLabel, "Spreadsheet fill down", tx));
    }

    #endregion

    #region Spreadsheet Clipboard TSV/CSV Paste

    /// <summary>
    /// Parses Excel-style TSV or CSV rows and applies target translations (Keyed or Positional) with preview and QA guards.
    /// </summary>
    public DataOperationResult ExecuteSpreadsheetPaste(SpreadsheetPasteRequest req, string actorLabel = "local-user")
    {
        IReadOnlyList<string[]> rows = DelimitedTableCodec.ParseRows(req.RawText);
        if (rows.Count == 0)
            return new DataOperationResult(0, 0, 0, 0, req.DryRun, []);

        long branchId = ResolveBranchId(req.BranchSlug);
        List<(TranslationUnitRowDto Unit, string NextTarget)> plan = BuildPastePlan(branchId, req, rows);
        IReadOnlyList<GlossaryTermDto> terms = LoadAllGlossaryTerms();
        int modified = 0, skippedProt = 0, skippedQa = 0;
        List<DataOperationPreviewItem> previews = [];

        using SqliteTransaction? tx = req.DryRun ? null : _conn.BeginTransaction();
        if (tx is not null)
            SetActorContext(ActorKind.Human, actorLabel, allowProtectedEdit: true, tx);

        foreach ((TranslationUnitRowDto unit, string nextTarget) in plan)
        {
            UnitEvalOutcome outcome = ApplyTargetValueWithApproval(
                unit, nextTarget, req.AllowApprovedEdit, req.ApproveApplied, req.EnforcePlaceholderParity, terms, actorLabel, "Spreadsheet paste", tx);
            if (outcome.Kind == OutcomeKind.SkippedProtected) skippedProt++;
            else if (outcome.Kind == OutcomeKind.SkippedQa) skippedQa++;
            else if (outcome.Kind == OutcomeKind.Modified) modified++;
            if (outcome.Preview is not null && previews.Count < MaxPreviewCount) previews.Add(outcome.Preview);
        }

        tx?.Commit();
        return new DataOperationResult(plan.Count, modified, skippedProt, skippedQa, req.DryRun, previews);
    }

    private List<(TranslationUnitRowDto Unit, string NextTarget)> BuildPastePlan(
        long branchId,
        SpreadsheetPasteRequest req,
        IReadOnlyList<string[]> rows)
    {
        bool looksKeyed = req.Mode == SpreadsheetPasteMode.KeyedRows ||
            (req.Mode == SpreadsheetPasteMode.AutoDetect && rows.Any(r => r.Length >= 2 && IsLikelyKeyColumn(r[0])));

        return looksKeyed
            ? BuildKeyedPastePlan(branchId, rows)
            : BuildPositionalPastePlan(branchId, req.TargetUnitIds ?? [], rows);
    }

    private List<(TranslationUnitRowDto, string)> BuildKeyedPastePlan(long branchId, IReadOnlyList<string[]> rows)
    {
        int startIdx = IsHeaderRow(rows[0]) ? 1 : 0;
        int targetCol = DetectTargetColumnIndex(rows[0]);
        Dictionary<string, TranslationUnitRowDto> byStable = new(StringComparer.Ordinal);
        Dictionary<string, TranslationUnitRowDto> byForm = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<long, TranslationUnitRowDto> byId = new();
        IndexBranchUnitsForPaste(branchId, byStable, byForm, byId);

        List<(TranslationUnitRowDto, string)> plan = [];
        for (int i = startIdx; i < rows.Count; i++)
        {
            string[] r = rows[i];
            int col = Math.Min(targetCol, r.Length - 1);
            if (r.Length < 2 || col < 1) continue;
            string key = r[0].Trim();
            TranslationUnitRowDto? unit = ResolvePasteUnit(key, byStable, byForm, byId);
            if (unit is not null) plan.Add((unit, r[col]));
        }

        return plan;
    }

    private List<(TranslationUnitRowDto, string)> BuildPositionalPastePlan(long branchId, IReadOnlyList<long> targetIds, IReadOnlyList<string[]> rows)
    {
        if (targetIds.Count == 0)
            return [];

        int startIdx = IsHeaderRow(rows[0]) ? 1 : 0;
        Dictionary<long, TranslationUnitRowDto> map = LoadUnitsByIds(branchId, targetIds).ToDictionary(u => u.UnitId);
        List<(TranslationUnitRowDto, string)> plan = [];

        for (int i = 0; i < targetIds.Count && (startIdx + i) < rows.Count; i++)
        {
            if (!map.TryGetValue(targetIds[i], out TranslationUnitRowDto? unit)) continue;
            string[] r = rows[startIdx + i];
            string nextTarget = r.Length == 1 ? r[0] : r[Math.Min(DetectTargetColumnIndex(rows[0]), r.Length - 1)];
            plan.Add((unit, nextTarget));
        }

        return plan;
    }

    #endregion

    #region Atomic Revision-Log Undo

    /// <summary>
    /// Reverts the most recent edit or batch operation on a branch using immutable <c>revision_log</c> snapshots.
    /// </summary>
    public UndoOperationResult UndoLastOperation(string branchSlug, string actorLabel = "local-user")
    {
        long branchId = ResolveBranchId(branchSlug);
        List<(long RevId, long UnitId, string PrevState, string PrevTarget, string Reason)> group = LoadLatestUndoGroup(branchId);
        if (group.Count == 0)
            return new UndoOperationResult(0, null, "Nothing to undo.");

        IReadOnlyList<GlossaryTermDto> terms = LoadAllGlossaryTerms();
        using SqliteTransaction tx = _conn.BeginTransaction();
        SetActorContext(ActorKind.Human, actorLabel, allowProtectedEdit: true, tx);

        int reverted = 0;
        foreach (var item in group)
        {
            TranslationUnitRowDto current = LoadSingleUnit(branchId, item.UnitId);
            HitlState targetState = ParseHitlState(item.PrevState);
            IReadOnlyList<QaIssue> issues = _qaLinter.Validate(
                current.RecordSig, current.SubrecordSig, current.StringTableKind, current.PexSafetyTier,
                current.SourceText, item.PrevTarget, current.FuzDurationMs, terms);
            QaSeverity sev = DeterministicQaLinter.GetMaxSeverity(issues);
            UpdateUnitTargetAndQa(current.UnitId, item.PrevTarget, current.ReviewerComment, targetState, sev, issues, tx);
            AppendRevision(current.UnitId, ActorKind.Human, actorLabel, current.HitlState, targetState, current.TargetText, item.PrevTarget, "Undo", tx);
            reverted++;
        }

        tx.Commit();
        return new UndoOperationResult(reverted, group[0].UnitId, $"Undid {reverted} change(s) from '{group[0].Reason}'.");
    }

    private List<(long RevId, long UnitId, string PrevState, string PrevTarget, string Reason)> LoadLatestUndoGroup(long branchId)
    {
        using SqliteCommand head = _conn.CreateCommand();
        head.CommandText = """
            SELECT r.actor_kind, r.reason, r.created_at_utc
            FROM revision_log r
            JOIN translation_units u ON u.unit_id = r.unit_id
            WHERE u.branch_id = $bid AND r.reason <> 'Undo'
            ORDER BY r.rev_id DESC LIMIT 1;
            """;
        head.Parameters.AddWithValue("$bid", branchId);
        using SqliteDataReader hr = head.ExecuteReader();
        if (!hr.Read()) return [];
        string actorKind = hr.GetString(0);
        string reason = hr.GetString(1);
        DateTime anchorUtc = DateTime.Parse(hr.GetString(2), null, System.Globalization.DateTimeStyles.RoundtripKind);
        hr.Close();

        return ReadMatchingUndoRows(branchId, actorKind, reason, anchorUtc);
    }

    private List<(long, long, string, string, string)> ReadMatchingUndoRows(long branchId, string actorKind, string reason, DateTime anchorUtc)
    {
        List<(long, long, string, string, string)> rows = [];
        HashSet<long> seenUnits = [];
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = """
            SELECT r.rev_id, r.unit_id, r.prev_state, r.prev_target_text, r.reason, r.created_at_utc
            FROM revision_log r
            JOIN translation_units u ON u.unit_id = r.unit_id
            WHERE u.branch_id = $bid AND r.reason <> 'Undo'
            ORDER BY r.rev_id DESC LIMIT 500;
            """;
        cmd.Parameters.AddWithValue("$bid", branchId);
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
        {
            DateTime ts = DateTime.Parse(r.GetString(5), null, System.Globalization.DateTimeStyles.RoundtripKind);
            if (r.GetString(4) != reason || Math.Abs((anchorUtc - ts).TotalSeconds) > 2.0)
                break;
            long uid = r.GetInt64(1);
            if (seenUnits.Add(uid))
                rows.Add((r.GetInt64(0), uid, r.GetString(2), r.GetString(3), reason));
            if (actorKind == "HUMAN" && reason is "Human edit" or "State change")
                break;
        }

        return rows;
    }

    #endregion

    #region Private Helpers

    private Dictionary<string, string> BuildPropagationMap(long branchId, long? seedUnitId)
    {
        Dictionary<string, string> map = new(StringComparer.Ordinal);
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = seedUnitId.HasValue
            ? "SELECT source_hash_sha256, target_text FROM translation_units WHERE branch_id = $bid AND unit_id = $uid AND target_text <> '';"
            : """
              SELECT source_hash_sha256, target_text FROM translation_units
              WHERE branch_id = $bid AND hitl_state IN ('APPROVED', 'LOCKED', 'HUMAN_EDITED') AND target_text <> ''
              ORDER BY CASE hitl_state WHEN 'LOCKED' THEN 0 WHEN 'APPROVED' THEN 1 ELSE 2 END, unit_id ASC;
              """;
        cmd.Parameters.AddWithValue("$bid", branchId);
        if (seedUnitId.HasValue) cmd.Parameters.AddWithValue("$uid", seedUnitId.Value);
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
            map.TryAdd(r.GetString(0), r.GetString(1));
        return map;
    }

    private List<long> LoadAllBranchIds()
    {
        List<long> ids = [];
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT branch_id FROM project_branches ORDER BY branch_id ASC;";
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read()) ids.Add(r.GetInt64(0));
        return ids;
    }

    private int ApplyPropagationToBranch(
        long branchId,
        string sourceBranchSlug,
        Dictionary<string, string> hashToTarget,
        bool approvePropagated,
        IReadOnlyList<GlossaryTermDto> terms,
        string actorLabel,
        SqliteTransaction tx)
    {
        List<(TranslationUnitRowDto Unit, string Hash)> candidates = LoadUntranslatedCandidatesWithHash(branchId, tx);
        int filled = 0;
        foreach ((TranslationUnitRowDto unit, string hash) in candidates)
        {
            if (!hashToTarget.TryGetValue(hash, out string? nextTarget)) continue;
            UnitEvalOutcome outcome = ApplyTargetValueWithApproval(
                unit, nextTarget, allowApprovedEdit: false, approvePropagated, enforceTagParity: true, terms, actorLabel, $"Propagate from {sourceBranchSlug}", tx);
            if (outcome.Kind == OutcomeKind.Modified) filled++;
        }

        return filled;
    }

    private List<(TranslationUnitRowDto, string)> LoadUntranslatedCandidatesWithHash(long branchId, SqliteTransaction tx)
    {
        List<(TranslationUnitRowDto, string)> list = [];
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"""
            SELECT {UnitSelectColumns}, u.source_hash_sha256
            FROM translation_units u
            JOIN source_containers c ON c.container_id = u.container_id
            WHERE u.branch_id = $bid
              AND u.hitl_state IN ('UNTRANSLATED', 'NEEDS_REVIEW')
              AND u.target_text = ''
              AND u.pex_safety_tier <> 'TIER_3_STRUCTURAL_LOCKED'
              AND u.upstream_diff_status <> 'REMOVED';
            """;
        cmd.Parameters.AddWithValue("$bid", branchId);
        using SqliteDataReader r = cmd.ExecuteReader();
        int hashOrd = r.GetOrdinal("source_hash_sha256");
        while (r.Read()) list.Add((MapUnitRow(r), r.GetString(hashOrd)));
        return list;
    }

    private UnitEvalOutcome ApplyTargetValueWithApproval(
        TranslationUnitRowDto unit,
        string after,
        bool allowApprovedEdit,
        bool approveApplied,
        bool enforceTagParity,
        IReadOnlyList<GlossaryTermDto> terms,
        string actorLabel,
        string reason,
        SqliteTransaction? tx)
    {
        if (IsProtectedForMutation(unit, allowApprovedEdit))
            return Skipped(OutcomeKind.SkippedProtected, unit, unit.TargetText, "Locked/approved guard");

        IReadOnlyList<QaIssue> issues = _qaLinter.Validate(
            unit.RecordSig, unit.SubrecordSig, unit.StringTableKind, unit.PexSafetyTier, unit.SourceText, after, unit.FuzDurationMs, terms);
        QaSeverity sev = DeterministicQaLinter.GetMaxSeverity(issues);
        if (enforceTagParity && issues.Any(i => i.RuleCode == "QA_TAG_PARITY"))
            return Skipped(OutcomeKind.SkippedQa, unit, after, "Blocked by placeholder parity guard");

        HitlState nextState = ResolveTargetState(unit.HitlState, after, approveApplied, sev);
        if (unit.TargetText == after && unit.HitlState == nextState)
            return Unchanged();

        if (tx is not null)
        {
            UpdateUnitTargetAndQa(unit.UnitId, after, unit.ReviewerComment, nextState, sev, issues, tx);
            AppendRevision(unit.UnitId, ActorKind.Human, actorLabel, unit.HitlState, nextState, unit.TargetText, after, reason, tx);
        }

        return Modified(unit, unit.TargetText, after, unit.HitlState, nextState);
    }

    private static HitlState ResolveTargetState(HitlState current, string after, bool approveApplied, QaSeverity sev)
    {
        if (string.IsNullOrWhiteSpace(after)) return HitlState.Untranslated;
        if (approveApplied && sev != QaSeverity.Error) return HitlState.Approved;
        return current == HitlState.Approved && sev != QaSeverity.Error ? HitlState.Approved : HitlState.HumanEdited;
    }

    private void IndexBranchUnitsForPaste(
        long branchId,
        Dictionary<string, TranslationUnitRowDto> byStable,
        Dictionary<string, TranslationUnitRowDto> byForm,
        Dictionary<long, TranslationUnitRowDto> byId)
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = $"SELECT {UnitSelectColumns} FROM translation_units u JOIN source_containers c ON c.container_id = u.container_id WHERE u.branch_id = $bid;";
        cmd.Parameters.AddWithValue("$bid", branchId);
        foreach (TranslationUnitRowDto u in ReadUnitList(cmd))
        {
            byStable[u.StableUnitKey] = u;
            byForm.TryAdd(u.FormKey, u);
            byId[u.UnitId] = u;
        }
    }

    private static TranslationUnitRowDto? ResolvePasteUnit(
        string key,
        Dictionary<string, TranslationUnitRowDto> byStable,
        Dictionary<string, TranslationUnitRowDto> byForm,
        Dictionary<long, TranslationUnitRowDto> byId)
    {
        if (byStable.TryGetValue(key, out var u1)) return u1;
        if (byForm.TryGetValue(key, out var u2)) return u2;
        return long.TryParse(key, out long id) && byId.TryGetValue(id, out var u3) ? u3 : null;
    }

    private static bool IsLikelyKeyColumn(string cell) =>
        cell.Contains('|') || cell.Contains(':') || long.TryParse(cell.Trim(), out _);

    private static bool IsHeaderRow(string[] row) =>
        row.Length > 0 && row[0].Trim() is "StableUnitKey" or "UnitId" or "Key" or "FormKey";

    private static int DetectTargetColumnIndex(string[] firstRow)
    {
        for (int i = 0; i < firstRow.Length; i++)
        {
            if (firstRow[i].Trim().Equals("TargetText", StringComparison.OrdinalIgnoreCase) ||
                firstRow[i].Trim().Equals("Target", StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return firstRow.Length >= 7 ? 6 : 1;
    }

    #endregion
}
