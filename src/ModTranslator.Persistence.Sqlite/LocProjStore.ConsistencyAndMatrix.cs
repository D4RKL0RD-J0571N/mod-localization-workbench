using Microsoft.Data.Sqlite;
using ModTranslator.Domain.Dictionaries;
using ModTranslator.Domain.Models;
using ModTranslator.Domain.Operations;
using ModTranslator.Domain.Qa;
using ModTranslator.Persistence.Sqlite.Dictionaries;

namespace ModTranslator.Persistence.Sqlite;

public sealed partial class LocProjStore
{
    #region Cross-Mod Consistency Auditor

    /// <summary>
    /// Audits a branch across all imported containers (and optional official <see cref="StackedDictionarySnapshot"/>)
    /// detecting FormKey conflicts, same-domain source-text conflicts, and official base-game divergences.
    /// </summary>
    public ConsistencyAuditReport AuditBranchConsistency(
        string branchSlug,
        StackedDictionarySnapshot? baseDictSnapshot = null,
        int maxConflicts = 250)
    {
        UnitPageResult page = QueryUnitsPage(new UnitQueryFilter(branchSlug, 0, 500_000));
        List<TranslationUnitRowDto> active = page.Rows
            .Where(u => u.DiffStatus != UpstreamDiffStatus.Removed &&
                        u.PexSafetyTier != PexSafetyTier.Tier3StructuralLocked &&
                        !string.IsNullOrWhiteSpace(u.TargetText))
            .ToList();

        List<ConsistencyConflictDto> conflicts = [];
        int fkConflicts = CollectFormKeyConflicts(active, conflicts);
        int srcConflicts = CollectSourceTextConflicts(active, conflicts);
        int officialConflicts = baseDictSnapshot is not null
            ? CollectOfficialDivergences(active, baseDictSnapshot, conflicts)
            : 0;

        List<ConsistencyConflictDto> ordered = conflicts
            .OrderBy(c => c.Kind)
            .ThenByDescending(c => c.AllUnitIds.Count)
            .Take(Math.Clamp(maxConflicts, 1, 1000))
            .ToList();

        return new ConsistencyAuditReport(branchSlug, active.Count, fkConflicts, srcConflicts, officialConflicts, ordered);
    }

    /// <summary>
    /// Unifies all non-locked units in a detected conflict onto <paramref name="chosenTargetText"/> atomically,
    /// enforcing QA and logging every modification to <c>revision_log</c>.
    /// </summary>
    public (int UpdatedCount, int SkippedLockedCount) UnifyConsistencyConflict(
        string branchSlug,
        IReadOnlyList<long> unitIds,
        string chosenTargetText,
        bool approve = false,
        string actorLabel = "consistency-unify")
    {
        if (unitIds.Count == 0 || string.IsNullOrWhiteSpace(chosenTargetText))
            return (0, 0);

        IReadOnlyList<GlossaryTermDto> terms = LoadAllGlossaryTerms();
        int updated = 0;
        int skippedLocked = 0;

        using SqliteTransaction tx = _conn.BeginTransaction();
        SetActorContext(ActorKind.Human, actorLabel, allowProtectedEdit: true, tx);

        foreach (long uid in unitIds.Distinct())
        {
            TranslationUnitRowDto? row = TryLoadUnitById(uid, tx);
            if (row is null) continue;
            if (row.HitlState == HitlState.Locked || row.PexSafetyTier == PexSafetyTier.Tier3StructuralLocked)
            {
                skippedLocked++;
                continue;
            }

            if (string.Equals(row.TargetText, chosenTargetText, StringComparison.Ordinal))
                continue;

            IReadOnlyList<QaIssue> issues = _qaLinter.Validate(
                row.RecordSig, row.SubrecordSig, row.StringTableKind, row.PexSafetyTier,
                row.SourceText, chosenTargetText, row.FuzDurationMs, terms);
            QaSeverity sev = DeterministicQaLinter.GetMaxSeverity(issues);
            HitlState next = approve && sev != QaSeverity.Error ? HitlState.Approved : HitlState.HumanEdited;

            UpdateUnitTargetAndQa(uid, chosenTargetText, row.ReviewerComment, next, sev, issues, tx);
            AppendRevision(uid, ActorKind.Human, actorLabel, row.HitlState, next, row.TargetText, chosenTargetText, "Consistency unification", tx);
            updated++;
        }

        tx.Commit();
        return (updated, skippedLocked);
    }

    private static int CollectFormKeyConflicts(List<TranslationUnitRowDto> units, List<ConsistencyConflictDto> sink)
    {
        int count = 0;
        foreach (var grp in units.Where(u => !string.IsNullOrEmpty(u.FormKey))
                     .GroupBy(u => $"{u.FormKey}|{u.RecordSig}|{u.SubrecordSig}", StringComparer.OrdinalIgnoreCase))
        {
            List<ConsistencyVariantDto> variants = BuildVariants(grp);
            if (variants.Count < 2) continue;

            TranslationUnitRowDto first = grp.First();
            SemanticDomain domain = SemanticDomainMapper.Classify(first.RecordSig, first.SubrecordSig);
            sink.Add(new ConsistencyConflictDto(
                $"FK:{grp.Key}",
                ConsistencyConflictKind.FormKeyDivergence,
                domain,
                first.FormKey,
                first.SourceText,
                grp.Select(u => u.UnitId).ToList(),
                variants));
            count++;
        }

        return count;
    }

    private static int CollectSourceTextConflicts(List<TranslationUnitRowDto> units, List<ConsistencyConflictDto> sink)
    {
        int count = 0;
        foreach (var grp in units.GroupBy(u => (SemanticDomainMapper.Classify(u.RecordSig, u.SubrecordSig), StructuralNormalizer.NormalizeText(u.SourceText))))
        {
            if (string.IsNullOrEmpty(grp.Key.Item2)) continue;
            List<ConsistencyVariantDto> variants = BuildVariants(grp);
            if (variants.Count < 2) continue;

            TranslationUnitRowDto first = grp.First();
            sink.Add(new ConsistencyConflictDto(
                $"SRC:{grp.Key.Item1}:{StructuralNormalizer.ComputeSha256Hex(grp.Key.Item2)[..12]}",
                ConsistencyConflictKind.SourceTextDivergence,
                grp.Key.Item1,
                first.FormKey,
                first.SourceText,
                grp.Select(u => u.UnitId).ToList(),
                variants));
            count++;
        }

        return count;
    }

    private static int CollectOfficialDivergences(
        List<TranslationUnitRowDto> units,
        StackedDictionarySnapshot baseSnap,
        List<ConsistencyConflictDto> sink)
    {
        int count = 0;
        StackedDictionaryMatcher matcher = new(baseSnap);
        foreach (TranslationUnitRowDto u in units)
        {
            if (string.IsNullOrEmpty(u.FormKey)) continue;
            CascadeMatchResult res = matcher.EvaluateUnit(u.UnitId, u.FormKey, u.RecordSig, u.SubrecordSig, u.SourceText, DictionaryRigorConfig.Conservative);
            if (res.Level != CascadeMatchLevel.N1ExactIdentity || string.IsNullOrWhiteSpace(res.ProposedTargetText))
                continue;

            if (string.Equals(u.TargetText.Trim(), res.ProposedTargetText.Trim(), StringComparison.Ordinal))
                continue;

            sink.Add(new ConsistencyConflictDto(
                $"BASE:{u.UnitId}",
                ConsistencyConflictKind.OfficialDictionaryDivergence,
                res.Domain,
                u.FormKey,
                u.SourceText,
                [u.UnitId],
                [
                    new ConsistencyVariantDto(res.ProposedTargetText, 1, [], [res.SourceDictId ?? "Official Base"], IsOfficialBase: true),
                    new ConsistencyVariantDto(u.TargetText, 1, [u.UnitId], [u.ContainerPath], IsOfficialBase: false)
                ]));
            count++;
        }

        return count;
    }

    private static List<ConsistencyVariantDto> BuildVariants(IEnumerable<TranslationUnitRowDto> group) =>
        group
            .GroupBy(u => u.TargetText.Trim(), StringComparer.Ordinal)
            .Select(g => new ConsistencyVariantDto(
                g.Key,
                g.Count(),
                g.Select(u => u.UnitId).ToList(),
                g.Select(u => u.ContainerPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList()))
            .OrderByDescending(v => v.OccurrenceCount)
            .ToList();

    #endregion

    #region Exportable Replacement Matrix

    /// <summary>
    /// Runs an ordered <see cref="ReplacementMatrixPreset"/> in dry-run preview or atomic commit mode
    /// with full <c>revision_log</c> undo tracking and strict <c>LOCKED</c>/PEX-Tier-3 protection.
    /// </summary>
    public ReplacementMatrixResult ApplyReplacementMatrix(
        string branchSlug,
        ReplacementMatrixPreset preset,
        bool dryRun,
        IReadOnlyList<long>? selectedIds = null,
        bool allowEditApproved = false)
    {
        UnitPageResult page = QueryUnitsPage(new UnitQueryFilter(branchSlug, 0, 500_000));
        HashSet<long>? scope = selectedIds is { Count: > 0 } ? [.. selectedIds] : null;
        IReadOnlyList<GlossaryTermDto> terms = LoadAllGlossaryTerms();

        List<ReplacementMatrixPreviewItem> previews = [];
        List<(TranslationUnitRowDto Row, string AfterText, List<string> Rules)> pending = [];
        int evaluated = 0, skippedProtected = 0;

        foreach (TranslationUnitRowDto row in page.Rows)
        {
            if (scope is not null && !scope.Contains(row.UnitId)) continue;
            if (string.IsNullOrEmpty(row.TargetText)) continue;

            if (row.HitlState == HitlState.Locked ||
                (!allowEditApproved && row.HitlState == HitlState.Approved) ||
                row.PexSafetyTier == PexSafetyTier.Tier3StructuralLocked)
            {
                skippedProtected++;
                continue;
            }

            evaluated++;
            SemanticDomain dom = SemanticDomainMapper.Classify(row.RecordSig, row.SubrecordSig);
            (string after, List<string> matchedRules) = ReplacementMatrixEngine.ApplyToText(row.TargetText, dom, preset.Rules);
            if (matchedRules.Count == 0 || string.Equals(after, row.TargetText, StringComparison.Ordinal))
                continue;

            pending.Add((row, after, matchedRules));
            if (previews.Count < 200)
                previews.Add(new ReplacementMatrixPreviewItem(row.UnitId, row.FormKey, row.Edid, row.TargetText, after, matchedRules));
        }

        if (!dryRun && pending.Count > 0)
        {
            using SqliteTransaction tx = _conn.BeginTransaction();
            SetActorContext(ActorKind.Human, $"matrix:{preset.PresetId}", allowProtectedEdit: allowEditApproved, tx);
            string reason = $"Replacement Matrix: {preset.DisplayName}";

            foreach ((TranslationUnitRowDto row, string after, List<string> rules) in pending)
            {
                IReadOnlyList<QaIssue> issues = _qaLinter.Validate(
                    row.RecordSig, row.SubrecordSig, row.StringTableKind, row.PexSafetyTier,
                    row.SourceText, after, row.FuzDurationMs, terms);
                QaSeverity sev = DeterministicQaLinter.GetMaxSeverity(issues);
                HitlState next = row.HitlState == HitlState.Approved && sev != QaSeverity.Error
                    ? HitlState.Approved
                    : (sev == QaSeverity.Error ? HitlState.NeedsReview : HitlState.HumanEdited);

                UpdateUnitTargetAndQa(row.UnitId, after, row.ReviewerComment, next, sev, issues, tx);
                AppendRevision(row.UnitId, ActorKind.Human, $"matrix:{preset.PresetId}", row.HitlState, next, row.TargetText, after, $"{reason} [{string.Join(", ", rules)}]", tx);
            }

            tx.Commit();
        }

        return new ReplacementMatrixResult(evaluated, pending.Count, skippedProtected, dryRun, previews);
    }

    #endregion

    #region Side-by-Side Rereading Comparison Column

    /// <summary>
    /// Populates the non-destructive <c>rereading_text</c> column from a second translation aligned by
    /// <c>StableUnitKey</c> first, then normalized source text fallback (never alters <c>target_text</c> or HITL state).
    /// </summary>
    public int LoadRereadingReference(
        string branchSlug,
        IReadOnlyDictionary<string, string> targetByStableKey,
        IReadOnlyDictionary<string, string>? targetBySourceNorm = null)
    {
        UnitPageResult page = QueryUnitsPage(new UnitQueryFilter(branchSlug, 0, 500_000));
        int populated = 0;

        using SqliteTransaction tx = _conn.BeginTransaction();
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE translation_units SET rereading_text = $txt WHERE unit_id = $uid;";
        var pTxt = cmd.Parameters.Add("$txt", SqliteType.Text);
        var pUid = cmd.Parameters.Add("$uid", SqliteType.Integer);

        foreach (TranslationUnitRowDto row in page.Rows)
        {
            string? reference = null;
            if (!targetByStableKey.TryGetValue(row.StableUnitKey, out reference) && targetBySourceNorm is not null)
            {
                string norm = StructuralNormalizer.NormalizeText(row.SourceText);
                targetBySourceNorm.TryGetValue(norm, out reference);
            }

            if (string.IsNullOrWhiteSpace(reference)) continue;
            pTxt.Value = reference;
            pUid.Value = row.UnitId;
            cmd.ExecuteNonQuery();
            populated++;
        }

        tx.Commit();
        return populated;
    }

    /// <summary>Clears the <c>rereading_text</c> comparison overlay for a branch.</summary>
    public void ClearRereadingReference(string branchSlug)
    {
        long branchId = ResolveBranchId(branchSlug);
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = "UPDATE translation_units SET rereading_text = '' WHERE branch_id = $bid;";
        cmd.Parameters.AddWithValue("$bid", branchId);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Adopts a unit's <c>rereading_text</c> as its active <c>target_text</c> via normal human-edit QA &amp; audit flow.</summary>
    public TranslationUnitRowDto AdoptRereadingText(string branchSlug, long unitId, bool approve)
    {
        long branchId = ResolveBranchId(branchSlug);
        TranslationUnitRowDto row = LoadSingleUnit(branchId, unitId);
        if (string.IsNullOrWhiteSpace(row.RereadingText))
            throw new InvalidOperationException("Selected unit has no rereading reference text to adopt.");

        return SaveHumanEdit(branchSlug, unitId, row.RereadingText, row.ReviewerComment, approve, "rereading-adopt");
    }

    #endregion
}
