using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using ModTranslator.Domain.Models;
using ModTranslator.Domain.Qa;
using ModTranslator.Domain.Workflow;

namespace ModTranslator.Persistence.Sqlite;

public sealed partial class LocProjStore
{
    private readonly DeterministicQaLinter _qaLinter = new();

    #region Human Edits, HITL Transitions, & AI Candidate Isolation

    /// <summary>
    /// Saves a human translation edit, runs deterministic QA, optionally approves, and appends an audit revision.
    /// </summary>
    public TranslationUnitRowDto SaveHumanEdit(
        string branchSlug,
        long unitId,
        string targetText,
        string reviewerComment,
        bool approve,
        string actorLabel = "local-user")
    {
        long branchId = ResolveBranchId(branchSlug);
        TranslationUnitRowDto current = LoadSingleUnit(branchId, unitId);
        if (current.PexSafetyTier == PexSafetyTier.Tier3StructuralLocked)
            throw new InvalidOperationException("Cannot edit TIER_3_STRUCTURAL_LOCKED PEX literal.");

        IReadOnlyList<GlossaryTermDto> terms = LoadAllGlossaryTerms();
        IReadOnlyList<QaIssue> issues = _qaLinter.Validate(
            current.RecordSig, current.SubrecordSig, current.StringTableKind, current.PexSafetyTier,
            current.SourceText, targetText, current.FuzDurationMs, terms);
        QaSeverity maxSev = DeterministicQaLinter.GetMaxSeverity(issues);
        HitlState nextState = HitlStateMachine.ResolveStateAfterHumanEdit(current.HitlState, targetText, approve, maxSev);

        using SqliteTransaction tx = _conn.BeginTransaction();
        SetActorContext(ActorKind.Human, actorLabel, allowProtectedEdit: true, tx);
        UpdateUnitTargetAndQa(unitId, targetText, reviewerComment, nextState, maxSev, issues, tx);
        AppendRevision(unitId, ActorKind.Human, actorLabel, current.HitlState, nextState, current.TargetText, targetText, "Human edit", tx);
        if (nextState == HitlState.Approved)
            UpsertTmFromApprovedUnit(current.SourceText, targetText, $"{current.RecordSig}:{current.SubrecordSig}", branchSlug, tx);

        tx.Commit();
        return LoadSingleUnit(branchId, unitId);
    }

    /// <summary>
    /// Transitions a unit's HITL state explicitly (e.g. Approve or Lock) enforcing QA and state machine rules.
    /// </summary>
    public TranslationUnitRowDto TransitionHitlState(string branchSlug, long unitId, HitlState targetState, string actorLabel = "local-user")
    {
        long branchId = ResolveBranchId(branchSlug);
        TranslationUnitRowDto current = LoadSingleUnit(branchId, unitId);
        if (!HitlStateMachine.CanTransition(current.HitlState, targetState, ActorKind.Human, current.QaSeverity, current.PexSafetyTier))
            throw new InvalidOperationException($"Invalid HITL transition {current.HitlState} -> {targetState} (QA={current.QaSeverity}).");

        using SqliteTransaction tx = _conn.BeginTransaction();
        SetActorContext(ActorKind.Human, actorLabel, allowProtectedEdit: true, tx);
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE translation_units SET hitl_state = $st, updated_at_utc = $now WHERE unit_id = $uid;";
        cmd.Parameters.AddWithValue("$st", ToDbHitlState(targetState));
        cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$uid", unitId);
        cmd.ExecuteNonQuery();

        AppendRevision(unitId, ActorKind.Human, actorLabel, current.HitlState, targetState, current.TargetText, current.TargetText, "State change", tx);
        if (targetState == HitlState.Approved && !string.IsNullOrWhiteSpace(current.TargetText))
            UpsertTmFromApprovedUnit(current.SourceText, current.TargetText, $"{current.RecordSig}:{current.SubrecordSig}", branchSlug, tx);

        tx.Commit();
        return LoadSingleUnit(branchId, unitId);
    }

    /// <summary>
    /// Records an AI candidate batch safely as <c>AI_GATEWAY</c> (writes strictly to <c>ai_candidates</c>, never to <c>translation_units</c>).
    /// </summary>
    public void InsertAiCandidatesAsGateway(
        string jobId,
        long branchId,
        string providerKind,
        string modelId,
        int totalUnits,
        int estInTok,
        IReadOnlyList<(long UnitId, string Text, string Notes, bool QaPassed, string QaJson, int InTok, int OutTok)> items,
        bool clearMcpQueue = false)
    {
        using SqliteTransaction tx = _conn.BeginTransaction();
        SetActorContext(ActorKind.AiGateway, $"{providerKind}:{modelId}", allowProtectedEdit: false, tx);
        string now = DateTime.UtcNow.ToString("O");

        using (SqliteCommand jCmd = _conn.CreateCommand())
        {
            jCmd.Transaction = tx;
            jCmd.CommandText = """
                INSERT OR REPLACE INTO ai_batch_jobs
                    (job_id, branch_id, provider_kind, model_id, prompt_template_ver, total_units, completed_units, estimated_input_tok, actual_input_tok, actual_output_tok, status, created_at_utc, updated_at_utc)
                VALUES ($jid, $bid, $prov, $mod, 'v1', $tot, $comp, $est, $inT, $outT, 'COMPLETED', $now, $now);
                """;
            jCmd.Parameters.AddWithValue("$jid", jobId);
            jCmd.Parameters.AddWithValue("$bid", branchId);
            jCmd.Parameters.AddWithValue("$prov", providerKind);
            jCmd.Parameters.AddWithValue("$mod", modelId);
            jCmd.Parameters.AddWithValue("$tot", totalUnits);
            jCmd.Parameters.AddWithValue("$comp", items.Count);
            jCmd.Parameters.AddWithValue("$est", estInTok);
            jCmd.Parameters.AddWithValue("$inT", items.Sum(i => i.InTok));
            jCmd.Parameters.AddWithValue("$outT", items.Sum(i => i.OutTok));
            jCmd.Parameters.AddWithValue("$now", now);
            jCmd.ExecuteNonQuery();
        }

        InsertCandidateRows(jobId, providerKind, modelId, items, now, tx);
        if (clearMcpQueue && items.Count > 0)
        {
            using SqliteCommand clr = _conn.CreateCommand();
            clr.Transaction = tx;
            clr.CommandText = "UPDATE translation_units SET queued_for_mcp = 0, mcp_queue_note = '', mcp_queued_at_utc = NULL WHERE branch_id = $bid AND unit_id = $uid AND queued_for_mcp = 1;";
            SqliteParameter pBid = clr.Parameters.Add("$bid", SqliteType.Integer);
            SqliteParameter pUid = clr.Parameters.Add("$uid", SqliteType.Integer);
            pBid.Value = branchId;
            foreach (var item in items)
            {
                pUid.Value = item.UnitId;
                clr.ExecuteNonQuery();
            }
        }
        tx.Commit();
    }

    /// <summary>
    /// Marks or unmarks units in the persistent MCP external-agent queue without mutating <c>target_text</c> or <c>hitl_state</c>
    /// (preserves <c>HITL_GUARD</c> immutability).
    /// </summary>
    public (int UpdatedCount, int TotalQueuedInBranch) SetUnitsMcpQueue(
        string? branchSlug,
        IReadOnlyList<long> unitIds,
        bool queued,
        string? note = null)
    {
        long branchId = ResolveBranchId(branchSlug);
        int updated = 0;
        if (unitIds.Count > 0)
        {
            string now = DateTime.UtcNow.ToString("O");
            string cleanNote = note?.Trim() ?? string.Empty;
            using SqliteTransaction tx = _conn.BeginTransaction();
            using SqliteCommand cmd = _conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = queued
                ? "UPDATE translation_units SET queued_for_mcp = 1, mcp_queue_note = $note, mcp_queued_at_utc = $now WHERE branch_id = $bid AND unit_id = $uid;"
                : "UPDATE translation_units SET queued_for_mcp = 0, mcp_queue_note = '', mcp_queued_at_utc = NULL WHERE branch_id = $bid AND unit_id = $uid;";
            SqliteParameter pBid = cmd.Parameters.Add("$bid", SqliteType.Integer);
            SqliteParameter pUid = cmd.Parameters.Add("$uid", SqliteType.Integer);
            pBid.Value = branchId;
            if (queued)
            {
                cmd.Parameters.AddWithValue("$note", cleanNote);
                cmd.Parameters.AddWithValue("$now", now);
            }

            foreach (long id in unitIds.Distinct())
            {
                pUid.Value = id;
                updated += cmd.ExecuteNonQuery();
            }

            tx.Commit();
        }

        int totalQueued = ExecuteScalarInt(
            "SELECT COUNT(*) FROM translation_units WHERE branch_id = $bid AND queued_for_mcp = 1;",
            [new SqliteParameter("$bid", branchId)]);
        return (updated, totalQueued);
    }

    /// <summary>Clears all <c>queued_for_mcp</c> flags in a branch.</summary>
    public int ClearMcpQueue(string? branchSlug)
    {
        long branchId = ResolveBranchId(branchSlug);
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = "UPDATE translation_units SET queued_for_mcp = 0, mcp_queue_note = '', mcp_queued_at_utc = NULL WHERE branch_id = $bid AND queued_for_mcp = 1;";
        cmd.Parameters.AddWithValue("$bid", branchId);
        return cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Accepts an <c>ai_candidates</c> suggestion as a human reviewer, updating <c>translation_units</c>.
    /// </summary>
    public TranslationUnitRowDto AcceptAiCandidate(string branchSlug, long candidateId, bool approveImmediately, string actorLabel = "local-user")
    {
        (long unitId, string text) = LoadCandidateText(candidateId);
        TranslationUnitRowDto updated = SaveHumanEdit(branchSlug, unitId, text, string.Empty, approveImmediately, actorLabel);
        MarkCandidateStatus(candidateId, "ACCEPTED");
        return updated;
    }

    /// <summary>
    /// Rejects an <c>ai_candidates</c> suggestion without altering <c>translation_units</c>.
    /// </summary>
    public void RejectAiCandidate(long candidateId) => MarkCandidateStatus(candidateId, "REJECTED");

    /// <summary>
    /// Applies deterministic N1–N4 dictionary cascade suggestions into <c>MT_SUGGESTED</c> inside one transaction.
    /// Runs with <c>allowProtectedEdit = false</c> so SQLite <c>HITL_GUARD</c> strictly protects <c>APPROVED</c>/<c>LOCKED</c> units.
    /// </summary>
    public int ApplyDictionarySuggestionsBatch(IReadOnlyList<(long UnitId, string TargetText, string Reason)> suggestions)
    {
        if (suggestions.Count == 0)
            return 0;

        IReadOnlyList<GlossaryTermDto> terms = LoadAllGlossaryTerms();
        int applied = 0;
        using SqliteTransaction tx = _conn.BeginTransaction();
        SetActorContext(ActorKind.TmPrefill, "dictionary-cascade", allowProtectedEdit: false, tx);

        foreach ((long unitId, string targetText, string reason) in suggestions)
        {
            if (string.IsNullOrWhiteSpace(targetText))
                continue;

            TranslationUnitRowDto? current = TryLoadUnitById(unitId, tx);
            if (current is null ||
                current.HitlState is HitlState.HumanEdited or HitlState.Approved or HitlState.Locked ||
                current.PexSafetyTier == PexSafetyTier.Tier3StructuralLocked)
            {
                continue;
            }

            IReadOnlyList<QaIssue> issues = _qaLinter.Validate(
                current.RecordSig, current.SubrecordSig, current.StringTableKind, current.PexSafetyTier,
                current.SourceText, targetText, current.FuzDurationMs, terms);
            QaSeverity sev = DeterministicQaLinter.GetMaxSeverity(issues);

            UpdateUnitTargetAndQa(unitId, targetText, current.ReviewerComment, HitlState.MtSuggested, sev, issues, tx);
            AppendRevision(unitId, ActorKind.TmPrefill, "dictionary-cascade", current.HitlState, HitlState.MtSuggested, current.TargetText, targetText, reason, tx);
            applied++;
        }

        tx.Commit();
        return applied;
    }

    private TranslationUnitRowDto? TryLoadUnitById(long unitId, SqliteTransaction tx)
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"""
            SELECT {UnitSelectColumns}
            FROM translation_units u
            JOIN source_containers c ON c.container_id = u.container_id
            WHERE u.unit_id = $uid;
            """;
        cmd.Parameters.AddWithValue("$uid", unitId);
        using SqliteDataReader r = cmd.ExecuteReader();
        return r.Read() ? MapUnitRow(r) : null;
    }

    /// <summary>
    /// Runs deterministic QA across every non-empty unit in a branch and persists updated severity flags.
    /// </summary>
    public (int Checked, int Errors, int Warnings) RunQaAcrossBranch(string branchSlug)
    {
        long branchId = ResolveBranchId(branchSlug);
        IReadOnlyList<GlossaryTermDto> terms = LoadAllGlossaryTerms();
        List<TranslationUnitRowDto> units = LoadExportUnits(branchSlug, new HashSet<HitlState>
        {
            HitlState.Untranslated, HitlState.MtSuggested, HitlState.NeedsReview, HitlState.HumanEdited, HitlState.Approved, HitlState.Locked
        }).ToList();

        int errors = 0, warnings = 0;
        using SqliteTransaction tx = _conn.BeginTransaction();
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE translation_units SET qa_severity = $sev, qa_report_json = $rep WHERE unit_id = $uid;";
        var pUid = cmd.Parameters.Add("$uid", SqliteType.Integer);
        var pSev = cmd.Parameters.Add("$sev", SqliteType.Text);
        var pRep = cmd.Parameters.Add("$rep", SqliteType.Text);

        foreach (TranslationUnitRowDto u in units)
        {
            IReadOnlyList<QaIssue> issues = _qaLinter.Validate(u.RecordSig, u.SubrecordSig, u.StringTableKind, u.PexSafetyTier, u.SourceText, u.TargetText, u.FuzDurationMs, terms);
            QaSeverity sev = DeterministicQaLinter.GetMaxSeverity(issues);
            if (sev == QaSeverity.Error) errors++;
            else if (sev == QaSeverity.Warn) warnings++;
            pUid.Value = u.UnitId;
            pSev.Value = sev.ToString().ToUpperInvariant();
            pRep.Value = JsonSerializer.Serialize(issues);
            cmd.ExecuteNonQuery();
        }

        tx.Commit();
        return (units.Count, errors, warnings);
    }

    #endregion

    #region Glossary, TM, & Poster Asset Tasks

    /// <summary>
    /// Inserts or updates a glossary term for terminology enforcement and AI batch slicing.
    /// </summary>
    public void UpsertGlossaryTerm(string projectId, string sourceTerm, string targetTerm, GlossaryTermKind kind, string genderHint = "ANY", string notes = "")
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO glossary_terms (project_id, source_term, target_term, match_mode, term_kind, gender_hint, domain_scope, notes)
            VALUES ($pid, $src, $dst, 'CASE_INSENSITIVE', $kind, $gen, 'GLOBAL', $notes)
            ON CONFLICT(project_id, source_term, term_kind, domain_scope) DO UPDATE SET
                target_term = excluded.target_term, gender_hint = excluded.gender_hint, notes = excluded.notes;
            """;
        cmd.Parameters.AddWithValue("$pid", projectId);
        cmd.Parameters.AddWithValue("$src", sourceTerm);
        cmd.Parameters.AddWithValue("$dst", targetTerm);
        cmd.Parameters.AddWithValue("$kind", ToDbGlossaryKind(kind));
        cmd.Parameters.AddWithValue("$gen", genderHint);
        cmd.Parameters.AddWithValue("$notes", notes);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Loads all configured glossary terms.
    /// </summary>
    public IReadOnlyList<GlossaryTermDto> LoadAllGlossaryTerms()
    {
        List<GlossaryTermDto> list = [];
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT term_id, source_term, target_term, match_mode, term_kind, gender_hint, domain_scope, notes FROM glossary_terms ORDER BY source_term;";
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new GlossaryTermDto(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3),
                ParseGlossaryKind(r.GetString(4)), r.GetString(5), r.GetString(6), r.GetString(7)));
        }
        return list;
    }

    /// <summary>
    /// Seeds or updates a rasterized texture/asset localization task.
    /// </summary>
    public void UpsertAssetTask(long branchId, string relPath, string assetKind, string srcSha, string srcText, string dstText, string qaStatus, string notes)
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO asset_localization_tasks
                (branch_id, relative_asset_path, asset_kind, source_sha256, transcribed_source_text, approved_target_text, qa_status, fomod_group_key, notes)
            VALUES ($bid, $path, $kind, $sha, $src, $dst, $qa, 'Posters_Translated', $notes)
            ON CONFLICT(branch_id, relative_asset_path) DO UPDATE SET
                transcribed_source_text = excluded.transcribed_source_text,
                approved_target_text = excluded.approved_target_text,
                qa_status = excluded.qa_status,
                notes = excluded.notes;
            """;
        cmd.Parameters.AddWithValue("$bid", branchId);
        cmd.Parameters.AddWithValue("$path", relPath);
        cmd.Parameters.AddWithValue("$kind", assetKind);
        cmd.Parameters.AddWithValue("$sha", srcSha);
        cmd.Parameters.AddWithValue("$src", srcText);
        cmd.Parameters.AddWithValue("$dst", dstText);
        cmd.Parameters.AddWithValue("$qa", qaStatus);
        cmd.Parameters.AddWithValue("$notes", notes);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Lists all tracked asset localization tasks for a branch.
    /// </summary>
    public IReadOnlyList<AssetTaskDto> LoadAssetTasks(string branchSlug)
    {
        long branchId = ResolveBranchId(branchSlug);
        List<AssetTaskDto> list = [];
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = """
            SELECT asset_task_id, relative_asset_path, asset_kind, source_sha256, transcribed_source_text, approved_target_text, qa_status, localized_file_path, fomod_group_key, notes
            FROM asset_localization_tasks WHERE branch_id = $bid ORDER BY relative_asset_path;
            """;
        cmd.Parameters.AddWithValue("$bid", branchId);
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new AssetTaskDto(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3),
                r.GetString(4), r.GetString(5), r.GetString(6), r.IsDBNull(7) ? null : r.GetString(7), r.GetString(8), r.GetString(9)));
        }
        return list;
    }

    /// <summary>
    /// Updates transcribed text, Spanish approval text, and QA status on an asset localization task.
    /// </summary>
    public void UpdateAssetTask(long assetTaskId, string transcribedSource, string approvedTarget, string qaStatus, string notes)
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = """
            UPDATE asset_localization_tasks
            SET transcribed_source_text = $src, approved_target_text = $dst, qa_status = $qa, notes = $notes
            WHERE asset_task_id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", assetTaskId);
        cmd.Parameters.AddWithValue("$src", transcribedSource);
        cmd.Parameters.AddWithValue("$dst", approvedTarget);
        cmd.Parameters.AddWithValue("$qa", qaStatus);
        cmd.Parameters.AddWithValue("$notes", notes);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Inserts harvested pairs into <c>translation_memory</c>.
    /// </summary>
    public void UpsertTmEntries(string projectId, string sourceLocale, string targetLocale, string originBranchSlug, string provenance, IEnumerable<(string Src, string Hash, string Ctx, string Dst)> entries)
    {
        using SqliteTransaction tx = _conn.BeginTransaction();
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO translation_memory (project_id, source_locale, target_locale, source_text, source_norm_hash, context_sig, target_text, provenance, origin_branch_slug, updated_at_utc)
            VALUES ($pid, $sl, $tl, $src, $hash, $ctx, $dst, $prov, $br, $now)
            ON CONFLICT(project_id, source_locale, target_locale, source_norm_hash, context_sig) DO UPDATE SET
                target_text = excluded.target_text, usage_count = translation_memory.usage_count + 1, updated_at_utc = excluded.updated_at_utc;
            """;
        cmd.Parameters.AddWithValue("$pid", projectId);
        cmd.Parameters.AddWithValue("$sl", sourceLocale);
        cmd.Parameters.AddWithValue("$tl", targetLocale);
        cmd.Parameters.AddWithValue("$prov", provenance);
        cmd.Parameters.AddWithValue("$br", originBranchSlug);
        cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        var pSrc = cmd.Parameters.Add("$src", SqliteType.Text);
        var pHash = cmd.Parameters.Add("$hash", SqliteType.Text);
        var pCtx = cmd.Parameters.Add("$ctx", SqliteType.Text);
        var pDst = cmd.Parameters.Add("$dst", SqliteType.Text);

        foreach (var e in entries)
        {
            pSrc.Value = e.Src;
            pHash.Value = e.Hash;
            pCtx.Value = e.Ctx;
            pDst.Value = e.Dst;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    #endregion

    #region Private Actor Context, Revision, & Enum Mappers

    /// <summary>
    /// Updates the singleton <c>session_actor_context</c> row enforced by SQLite <c>BEFORE UPDATE</c> triggers.
    /// </summary>
    public void SetActorContext(ActorKind actorKind, string actorLabel, bool allowProtectedEdit, SqliteTransaction? tx = null)
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE session_actor_context SET actor_kind = $ak, actor_label = $al, allow_protected_edit = $ape WHERE singleton_id = 1;";
        cmd.Parameters.AddWithValue("$ak", ToDbActorKind(actorKind));
        cmd.Parameters.AddWithValue("$al", actorLabel);
        cmd.Parameters.AddWithValue("$ape", allowProtectedEdit ? 1 : 0);
        cmd.ExecuteNonQuery();
    }

    private void UpdateUnitTargetAndQa(long unitId, string targetText, string comment, HitlState state, QaSeverity sev, IReadOnlyList<QaIssue> issues, SqliteTransaction tx)
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE translation_units
            SET target_text = $tgt, reviewer_comment = $cmt, hitl_state = $st,
                qa_severity = $sev, qa_report_json = $rep, updated_at_utc = $now
            WHERE unit_id = $uid;
            """;
        cmd.Parameters.AddWithValue("$uid", unitId);
        cmd.Parameters.AddWithValue("$tgt", targetText);
        cmd.Parameters.AddWithValue("$cmt", comment);
        cmd.Parameters.AddWithValue("$st", ToDbHitlState(state));
        cmd.Parameters.AddWithValue("$sev", sev.ToString().ToUpperInvariant());
        cmd.Parameters.AddWithValue("$rep", JsonSerializer.Serialize(issues));
        cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    private void AppendRevision(long unitId, ActorKind actorKind, string actorLabel, HitlState prev, HitlState next, string prevText, string nextText, string reason, SqliteTransaction tx)
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO revision_log (unit_id, actor_kind, actor_label, prev_state, new_state, prev_target_text, new_target_text, reason, created_at_utc)
            VALUES ($uid, $ak, $al, $ps, $ns, $pt, $nt, $rsn, $now);
            """;
        cmd.Parameters.AddWithValue("$uid", unitId);
        cmd.Parameters.AddWithValue("$ak", ToDbActorKind(actorKind));
        cmd.Parameters.AddWithValue("$al", actorLabel);
        cmd.Parameters.AddWithValue("$ps", ToDbHitlState(prev));
        cmd.Parameters.AddWithValue("$ns", ToDbHitlState(next));
        cmd.Parameters.AddWithValue("$pt", prevText);
        cmd.Parameters.AddWithValue("$nt", nextText);
        cmd.Parameters.AddWithValue("$rsn", reason);
        cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    private void UpsertTmFromApprovedUnit(string sourceText, string targetText, string contextSig, string branchSlug, SqliteTransaction tx)
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO translation_memory (project_id, source_locale, target_locale, source_text, source_norm_hash, context_sig, target_text, provenance, origin_branch_slug, updated_at_utc)
            SELECT project_id, source_locale, target_locale, $src, $hash, $ctx, $dst, 'HUMAN_APPROVED', $br, $now
            FROM project_meta LIMIT 1
            ON CONFLICT(project_id, source_locale, target_locale, source_norm_hash, context_sig) DO UPDATE SET
                target_text = excluded.target_text, usage_count = translation_memory.usage_count + 1, updated_at_utc = excluded.updated_at_utc;
            """;
        cmd.Parameters.AddWithValue("$src", sourceText);
        cmd.Parameters.AddWithValue("$hash", Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sourceText))));
        cmd.Parameters.AddWithValue("$ctx", contextSig);
        cmd.Parameters.AddWithValue("$dst", targetText);
        cmd.Parameters.AddWithValue("$br", branchSlug);
        cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    private void InsertCandidateRows(string jobId, string providerKind, string modelId, IReadOnlyList<(long UnitId, string Text, string Notes, bool QaPassed, string QaJson, int InTok, int OutTok)> items, string now, SqliteTransaction tx)
    {
        using SqliteCommand cCmd = _conn.CreateCommand();
        cCmd.Transaction = tx;
        cCmd.CommandText = """
            INSERT INTO ai_candidates (unit_id, job_id, provider_kind, model_id, candidate_text, rationale_note, token_input, token_output, qa_passed, qa_issues_json, status, created_at_utc)
            VALUES ($uid, $jid, $prov, $mod, $txt, $note, $inT, $outT, $qap, $qaj, 'PENDING_REVIEW', $now);
            """;
        cCmd.Parameters.AddWithValue("$jid", jobId);
        cCmd.Parameters.AddWithValue("$prov", providerKind);
        cCmd.Parameters.AddWithValue("$mod", modelId);
        cCmd.Parameters.AddWithValue("$now", now);
        var pUid = cCmd.Parameters.Add("$uid", SqliteType.Integer);
        var pTxt = cCmd.Parameters.Add("$txt", SqliteType.Text);
        var pNote = cCmd.Parameters.Add("$note", SqliteType.Text);
        var pIn = cCmd.Parameters.Add("$inT", SqliteType.Integer);
        var pOut = cCmd.Parameters.Add("$outT", SqliteType.Integer);
        var pQap = cCmd.Parameters.Add("$qap", SqliteType.Integer);
        var pQaj = cCmd.Parameters.Add("$qaj", SqliteType.Text);

        foreach (var item in items)
        {
            pUid.Value = item.UnitId;
            pTxt.Value = item.Text;
            pNote.Value = item.Notes;
            pIn.Value = item.InTok;
            pOut.Value = item.OutTok;
            pQap.Value = item.QaPassed ? 1 : 0;
            pQaj.Value = item.QaJson;
            cCmd.ExecuteNonQuery();
        }
    }

    private (long UnitId, string Text) LoadCandidateText(long candidateId)
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT unit_id, candidate_text FROM ai_candidates WHERE candidate_id = $cid;";
        cmd.Parameters.AddWithValue("$cid", candidateId);
        using SqliteDataReader r = cmd.ExecuteReader();
        if (!r.Read()) throw new KeyNotFoundException($"AI candidate {candidateId} not found.");
        return (r.GetInt64(0), r.GetString(1));
    }

    private void MarkCandidateStatus(long candidateId, string status)
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = "UPDATE ai_candidates SET status = $st WHERE candidate_id = $cid;";
        cmd.Parameters.AddWithValue("$st", status);
        cmd.Parameters.AddWithValue("$cid", candidateId);
        cmd.ExecuteNonQuery();
    }

    private static string ToDbHitlState(HitlState s) => s switch
    {
        HitlState.Untranslated => "UNTRANSLATED",
        HitlState.MtSuggested => "MT_SUGGESTED",
        HitlState.NeedsReview => "NEEDS_REVIEW",
        HitlState.HumanEdited => "HUMAN_EDITED",
        HitlState.Approved => "APPROVED",
        HitlState.Locked => "LOCKED",
        _ => "UNTRANSLATED"
    };

    private static HitlState ParseHitlState(string s) => s switch
    {
        "MT_SUGGESTED" => HitlState.MtSuggested,
        "NEEDS_REVIEW" => HitlState.NeedsReview,
        "HUMAN_EDITED" => HitlState.HumanEdited,
        "APPROVED" => HitlState.Approved,
        "LOCKED" => HitlState.Locked,
        _ => HitlState.Untranslated
    };

    private static string ToDbDiffStatus(UpstreamDiffStatus d) => d switch
    {
        UpstreamDiffStatus.Unchanged => "UNCHANGED",
        UpstreamDiffStatus.SourceModified => "SOURCE_MODIFIED",
        UpstreamDiffStatus.Added => "ADDED",
        UpstreamDiffStatus.Removed => "REMOVED",
        _ => "BASE"
    };

    private static UpstreamDiffStatus ParseDiffStatus(string s) => s switch
    {
        "UNCHANGED" => UpstreamDiffStatus.Unchanged,
        "SOURCE_MODIFIED" => UpstreamDiffStatus.SourceModified,
        "ADDED" => UpstreamDiffStatus.Added,
        "REMOVED" => UpstreamDiffStatus.Removed,
        _ => UpstreamDiffStatus.Base
    };

    private static string ToDbTableKind(StringTableKind k) => k.ToString().ToUpperInvariant();
    private static StringTableKind ParseTableKind(string s) => Enum.TryParse<StringTableKind>(s, true, out var res) ? res : StringTableKind.None;

    private static string ToDbPexTier(PexSafetyTier t) => t switch
    {
        PexSafetyTier.Tier1UiSafe => "TIER_1_UI_SAFE",
        PexSafetyTier.Tier2ReviewGated => "TIER_2_REVIEW_GATED",
        PexSafetyTier.Tier3StructuralLocked => "TIER_3_STRUCTURAL_LOCKED",
        _ => "NA"
    };

    private static PexSafetyTier ParsePexTier(string s) => s switch
    {
        "TIER_1_UI_SAFE" => PexSafetyTier.Tier1UiSafe,
        "TIER_2_REVIEW_GATED" => PexSafetyTier.Tier2ReviewGated,
        "TIER_3_STRUCTURAL_LOCKED" => PexSafetyTier.Tier3StructuralLocked,
        _ => PexSafetyTier.Na
    };

    private static string ToDbActorKind(ActorKind a) => a switch
    {
        ActorKind.PluginPairHarvest => "PLUGIN_PAIR_HARVEST",
        ActorKind.TmPrefill => "TM_PREFILL",
        ActorKind.UpstreamDiff => "UPSTREAM_DIFF",
        ActorKind.AiCandidateAccept => "AI_CANDIDATE_ACCEPT",
        ActorKind.QaBatchFix => "QA_BATCH_FIX",
        ActorKind.AiGateway => "AI_GATEWAY",
        _ => "HUMAN"
    };

    private static string ToDbEntityKind(ContextEntityKind k) => k.ToString().ToUpperInvariant();

    private static string ToDbEdgeKind(ContextEdgeKind k) => k switch
    {
        ContextEdgeKind.VoiceType => "VOICE_TYPE",
        ContextEdgeKind.OwningQuest => "OWNING_QUEST",
        ContextEdgeKind.TopicParent => "TOPIC_PARENT",
        ContextEdgeKind.TopicLinkTo => "TOPIC_LINK_TO",
        ContextEdgeKind.SharedInfo => "SHARED_INFO",
        ContextEdgeKind.MagicEffect => "MAGIC_EFFECT",
        ContextEdgeKind.QuestAlias => "QUEST_ALIAS",
        _ => k.ToString().ToUpperInvariant()
    };

    private static string ToDbGlossaryKind(GlossaryTermKind k) => k switch
    {
        GlossaryTermKind.DoNotTranslate => "DO_NOT_TRANSLATE",
        GlossaryTermKind.Forbidden => "FORBIDDEN",
        _ => "PREFERRED"
    };

    private static GlossaryTermKind ParseGlossaryKind(string s) => s switch
    {
        "DO_NOT_TRANSLATE" => GlossaryTermKind.DoNotTranslate,
        "FORBIDDEN" => GlossaryTermKind.Forbidden,
        _ => GlossaryTermKind.Preferred
    };

    #endregion
}
