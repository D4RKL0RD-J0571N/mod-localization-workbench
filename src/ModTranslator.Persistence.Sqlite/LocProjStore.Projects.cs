using System.Text.Json;
using Microsoft.Data.Sqlite;
using ModTranslator.Domain.Models;
using ModTranslator.Domain.Workflow;

namespace ModTranslator.Persistence.Sqlite;

/// <summary>
/// Summary metadata for an open <c>.locproj</c> project and its branches.
/// </summary>
public sealed record ProjectSummaryDto(
    string ProjectId,
    string Name,
    string GameId,
    string SourceLocale,
    string TargetLocale,
    IReadOnlyList<BranchSummaryDto> Branches);

/// <summary>
/// Summary metadata for a project branch (e.g. <c>v1.0</c>, <c>v2.0</c>).
/// </summary>
public sealed record BranchSummaryDto(
    long BranchId,
    string BranchSlug,
    string DisplayName,
    string UpstreamVersion,
    bool IsPrimary,
    int TotalUnits,
    int TranslatedUnits,
    int ApprovedUnits,
    IReadOnlyList<string> Containers);

/// <summary>
/// Primary SQLite repository for <c>.locproj</c> persistence (project &amp; branch lifecycle).
/// </summary>
public sealed partial class LocProjStore : IDisposable
{
    private readonly SqliteConnection _conn;

    public string DatabasePath { get; }

    public LocProjStore(string dbPath)
    {
        DatabasePath = Path.GetFullPath(dbPath);
        _conn = SchemaInitializer.OpenAndInitialize(DatabasePath);
    }

    public void Dispose() => _conn.Dispose();

    #region Project & Branch Setup

    /// <summary>
    /// Creates or updates the singleton project metadata row.
    /// </summary>
    public void EnsureProject(string projectId, string name, string gameId = "skyrimse", string sourceLocale = "en", string targetLocale = "es")
    {
        string now = DateTime.UtcNow.ToString("O");
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO project_meta (project_id, name, game_id, source_locale, target_locale, default_encoding, schema_version, created_at_utc, updated_at_utc)
            VALUES ($id, $name, $game, $src, $dst, 'utf8', 1, $now, $now)
            ON CONFLICT(project_id) DO UPDATE SET name = excluded.name, updated_at_utc = excluded.updated_at_utc;
            """;
        cmd.Parameters.AddWithValue("$id", projectId);
        cmd.Parameters.AddWithValue("$name", name);
        cmd.Parameters.AddWithValue("$game", gameId);
        cmd.Parameters.AddWithValue("$src", sourceLocale);
        cmd.Parameters.AddWithValue("$dst", targetLocale);
        cmd.Parameters.AddWithValue("$now", now);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Creates or retrieves a branch row and returns its primary <c>branch_id</c>.
    /// </summary>
    public long EnsureBranch(string projectId, string branchSlug, string displayName, string upstreamVersion, bool isPrimary = false)
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO project_branches (project_id, branch_slug, display_name, upstream_version, is_primary, created_at_utc)
            VALUES ($pid, $slug, $disp, $ver, $prim, $now)
            ON CONFLICT(branch_slug) DO UPDATE SET display_name = excluded.display_name, upstream_version = excluded.upstream_version;
            SELECT branch_id FROM project_branches WHERE branch_slug = $slug;
            """;
        cmd.Parameters.AddWithValue("$pid", projectId);
        cmd.Parameters.AddWithValue("$slug", branchSlug);
        cmd.Parameters.AddWithValue("$disp", displayName);
        cmd.Parameters.AddWithValue("$ver", upstreamVersion);
        cmd.Parameters.AddWithValue("$prim", isPrimary ? 1 : 0);
        cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    /// <summary>
    /// Returns high-level project and per-branch progress summary.
    /// </summary>
    public ProjectSummaryDto GetProjectSummary()
    {
        using SqliteCommand pCmd = _conn.CreateCommand();
        pCmd.CommandText = "SELECT project_id, name, game_id, source_locale, target_locale FROM project_meta LIMIT 1;";
        using SqliteDataReader pReader = pCmd.ExecuteReader();
        if (!pReader.Read())
            throw new InvalidOperationException("No project_meta found in database.");

        string pid = pReader.GetString(0);
        string name = pReader.GetString(1);
        string gameId = pReader.GetString(2);
        string src = pReader.GetString(3);
        string dst = pReader.GetString(4);
        List<BranchSummaryDto> branches = LoadBranchSummaries(pid);
        return new ProjectSummaryDto(pid, name, gameId, src, dst, branches);
    }

    private List<BranchSummaryDto> LoadBranchSummaries(string projectId)
    {
        List<BranchSummaryDto> list = [];
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = """
            SELECT b.branch_id, b.branch_slug, b.display_name, b.upstream_version, b.is_primary,
                   COUNT(u.unit_id),
                   SUM(CASE WHEN u.target_text <> '' THEN 1 ELSE 0 END),
                   SUM(CASE WHEN u.hitl_state IN ('APPROVED', 'LOCKED') THEN 1 ELSE 0 END)
            FROM project_branches b
            LEFT JOIN translation_units u ON u.branch_id = b.branch_id
            WHERE b.project_id = $pid
            GROUP BY b.branch_id
            ORDER BY b.is_primary DESC, b.branch_id ASC;
            """;
        cmd.Parameters.AddWithValue("$pid", projectId);
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
        {
            long bid = r.GetInt64(0);
            list.Add(new BranchSummaryDto(
                bid, r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt32(4) == 1,
                r.GetInt32(5), r.IsDBNull(6) ? 0 : r.GetInt32(6), r.IsDBNull(7) ? 0 : r.GetInt32(7),
                LoadBranchContainers(bid)));
        }

        return list;
    }

    private IReadOnlyList<string> LoadBranchContainers(long branchId)
    {
        List<string> containers = [];
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT relative_path FROM source_containers WHERE branch_id = $bid ORDER BY container_id ASC;";
        cmd.Parameters.AddWithValue("$bid", branchId);
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
            containers.Add(r.GetString(0));
        return containers;
    }

    /// <summary>
    /// Returns container metadata including stored origin disk paths for a branch.
    /// </summary>
    public IReadOnlyList<(string RelativePath, string ContainerKind, string Sha256Hex, string? SourceFilePath)> GetBranchContainerPaths(string branchSlug)
    {
        long branchId = ResolveBranchId(branchSlug);
        List<(string, string, string, string?)> items = [];
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT relative_path, container_kind, sha256_hex, source_file_path FROM source_containers WHERE branch_id = $bid ORDER BY container_id ASC;";
        cmd.Parameters.AddWithValue("$bid", branchId);
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
            items.Add((r.GetString(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3)));
        return items;
    }

    #endregion

    #region Branch Import, 4-Way Diff, & Legacy Hydration

    /// <summary>
    /// Imports a container's extracted units and context graph, applying 4-way diffing if units already exist.
    /// </summary>
    public (int Added, int Unchanged, int Modified, int Removed) ImportContainerBundle(
        long branchId,
        string relativePath,
        ContainerKind containerKind,
        long byteSize,
        string sha256Hex,
        uint? tes4Flags,
        IReadOnlyList<string> masters,
        IReadOnlyList<ExtractedTranslationUnit> units,
        IReadOnlyList<ContextEntity> entities,
        IReadOnlyList<ContextEdge> edges,
        string? sourceFilePath = null)
    {
        using SqliteTransaction tx = _conn.BeginTransaction();
        SetActorContext(ActorKind.UpstreamDiff, "upstream-import", allowProtectedEdit: true, tx);

        long containerId = UpsertContainer(branchId, relativePath, containerKind, byteSize, sha256Hex, tes4Flags, masters, sourceFilePath, tx);
        InsertContextGraph(branchId, entities, edges, tx);
        (int added, int unchanged, int modified, int removed) = UpsertUnitsWithDiff(branchId, containerId, units, tx);

        tx.Commit();
        return (added, unchanged, modified, removed);
    }

    /// <summary>
    /// Hydrates translations onto a branch from an older translated plugin,
    /// marking units with tag-parity QA errors as <see cref="HitlState.NeedsReview"/>.
    /// </summary>
    public int HydrateFromLegacyUnits(
        long branchId,
        IReadOnlyList<ExtractedTranslationUnit> legacyTranslatedUnits,
        string actorLabel)
    {
        IReadOnlyList<GlossaryTermDto> terms = LoadAllGlossaryTerms();
        using SqliteTransaction tx = _conn.BeginTransaction();
        SetActorContext(ActorKind.PluginPairHarvest, actorLabel, allowProtectedEdit: false, tx);

        Dictionary<string, UntranslatedUnitSeed> existing = LoadUntranslatedSeedMap(branchId, tx);
        int hydrated = 0;

        foreach (ExtractedTranslationUnit legacy in legacyTranslatedUnits)
        {
            if (string.IsNullOrWhiteSpace(legacy.SourceText)) continue;
            if (!existing.TryGetValue(legacy.StableUnitKey, out UntranslatedUnitSeed? seed)) continue;
            if (string.Equals(legacy.SourceText, seed.SourceText, StringComparison.Ordinal)) continue;

            ApplyHydratedTranslation(seed, legacy.SourceText, actorLabel, terms, tx);
            hydrated++;
        }

        tx.Commit();
        return hydrated;
    }

    /// <summary>
    /// Copies <c>APPROVED</c>, <c>LOCKED</c>, or <c>HUMAN_EDITED</c> translations between two branches
    /// wherever both <c>stable_unit_key</c> and <c>source_hash_sha256</c> are identical.
    /// </summary>
    public int PropagateMatchingTranslations(long sourceBranchId, long targetBranchId)
    {
        using SqliteTransaction tx = _conn.BeginTransaction();
        SetActorContext(ActorKind.TmPrefill, "branch-sync", allowProtectedEdit: false, tx);

        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE translation_units AS dst
            SET target_text = src.target_text,
                hitl_state = CASE WHEN src.hitl_state IN ('APPROVED', 'LOCKED') THEN 'APPROVED' ELSE 'HUMAN_EDITED' END,
                updated_at_utc = $now
            FROM translation_units AS src
            WHERE dst.branch_id = $dstBranch
              AND src.branch_id = $srcBranch
              AND dst.stable_unit_key = src.stable_unit_key
              AND dst.source_hash_sha256 = src.source_hash_sha256
              AND dst.hitl_state = 'UNTRANSLATED'
              AND src.hitl_state IN ('HUMAN_EDITED', 'APPROVED', 'LOCKED')
              AND src.target_text <> '';
            """;
        cmd.Parameters.AddWithValue("$dstBranch", targetBranchId);
        cmd.Parameters.AddWithValue("$srcBranch", sourceBranchId);
        cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        int rows = cmd.ExecuteNonQuery();
        tx.Commit();
        return rows;
    }

    #endregion

    #region Private Persistence Helpers

    private long UpsertContainer(
        long branchId,
        string relativePath,
        ContainerKind kind,
        long byteSize,
        string sha256,
        uint? tes4Flags,
        IReadOnlyList<string> masters,
        string? sourceFilePath,
        SqliteTransaction tx)
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO source_containers (branch_id, relative_path, container_kind, byte_size, sha256_hex, tes4_flags, masters_json, source_file_path, imported_at_utc)
            VALUES ($bid, $path, $kind, $size, $sha, $flags, $masters, $spath, $now)
            ON CONFLICT(branch_id, relative_path) DO UPDATE SET
                byte_size = excluded.byte_size,
                sha256_hex = excluded.sha256_hex,
                tes4_flags = excluded.tes4_flags,
                masters_json = excluded.masters_json,
                source_file_path = COALESCE(excluded.source_file_path, source_containers.source_file_path),
                imported_at_utc = excluded.imported_at_utc;
            SELECT container_id FROM source_containers WHERE branch_id = $bid AND relative_path = $path;
            """;
        cmd.Parameters.AddWithValue("$bid", branchId);
        cmd.Parameters.AddWithValue("$path", relativePath);
        cmd.Parameters.AddWithValue("$kind", ToDbContainerKind(kind));
        cmd.Parameters.AddWithValue("$size", byteSize);
        cmd.Parameters.AddWithValue("$sha", sha256);
        cmd.Parameters.AddWithValue("$flags", tes4Flags.HasValue ? (object)(long)tes4Flags.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("$masters", JsonSerializer.Serialize(masters));
        cmd.Parameters.AddWithValue("$spath", string.IsNullOrWhiteSpace(sourceFilePath) ? DBNull.Value : Path.GetFullPath(sourceFilePath));
        cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    private static string ToDbContainerKind(ContainerKind kind) => kind switch
    {
        ContainerKind.SkyUiTxt => "SKYUI_TXT",
        ContainerKind.McmJson => "MCM_JSON",
        ContainerKind.FomodXml => "FOMOD_XML",
        ContainerKind.DsdJson => "DSD_JSON",
        ContainerKind.GenericJson => "GENERIC_JSON",
        ContainerKind.GenericXml => "GENERIC_XML",
        ContainerKind.AssetDds => "ASSET_DDS",
        ContainerKind.AssetPng => "ASSET_PNG",
        _ => kind.ToString().ToUpperInvariant()
    };

    private void InsertContextGraph(long branchId, IReadOnlyList<ContextEntity> entities, IReadOnlyList<ContextEdge> edges, SqliteTransaction tx)
    {
        if (entities.Count == 0 && edges.Count == 0)
            return;

        using SqliteCommand eCmd = _conn.CreateCommand();
        eCmd.Transaction = tx;
        eCmd.CommandText = """
            INSERT INTO context_entities (branch_id, form_key, entity_kind, edid, display_name, metadata_json)
            VALUES ($bid, $fk, $kind, $edid, $name, $meta)
            ON CONFLICT(branch_id, form_key, entity_kind) DO UPDATE SET
                edid = excluded.edid, display_name = excluded.display_name, metadata_json = excluded.metadata_json;
            """;
        var pFk = eCmd.Parameters.Add("$fk", SqliteType.Text);
        var pKind = eCmd.Parameters.Add("$kind", SqliteType.Text);
        var pEdid = eCmd.Parameters.Add("$edid", SqliteType.Text);
        var pName = eCmd.Parameters.Add("$name", SqliteType.Text);
        var pMeta = eCmd.Parameters.Add("$meta", SqliteType.Text);
        eCmd.Parameters.AddWithValue("$bid", branchId);

        foreach (ContextEntity entity in entities)
        {
            pFk.Value = entity.FormKey;
            pKind.Value = ToDbEntityKind(entity.Kind);
            pEdid.Value = entity.Edid;
            pName.Value = entity.DisplayName;
            pMeta.Value = entity.MetadataJson;
            eCmd.ExecuteNonQuery();
        }

        InsertEdges(branchId, edges, tx);
    }

    private void InsertEdges(long branchId, IReadOnlyList<ContextEdge> edges, SqliteTransaction tx)
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO context_edges (branch_id, from_form_key, to_form_key, edge_kind, ordinal) VALUES ($bid, $from, $to, $kind, $ord);";
        cmd.Parameters.AddWithValue("$bid", branchId);
        var pFrom = cmd.Parameters.Add("$from", SqliteType.Text);
        var pTo = cmd.Parameters.Add("$to", SqliteType.Text);
        var pKind = cmd.Parameters.Add("$kind", SqliteType.Text);
        var pOrd = cmd.Parameters.Add("$ord", SqliteType.Integer);

        foreach (ContextEdge edge in edges)
        {
            pFrom.Value = edge.FromFormKey;
            pTo.Value = edge.ToFormKey;
            pKind.Value = ToDbEdgeKind(edge.Kind);
            pOrd.Value = edge.Ordinal;
            cmd.ExecuteNonQuery();
        }
    }

    private (int Added, int Unchanged, int Modified, int Removed) UpsertUnitsWithDiff(
        long branchId,
        long containerId,
        IReadOnlyList<ExtractedTranslationUnit> units,
        SqliteTransaction tx)
    {
        Dictionary<string, (long UnitId, string Src, string Hash, string Target, HitlState State)> existing = LoadExistingForContainer(branchId, containerId, tx);
        HashSet<string> incomingKeys = new(StringComparer.Ordinal);
        int added = 0, unchanged = 0, modified = 0;

        foreach (ExtractedTranslationUnit u in units)
        {
            incomingKeys.Add(u.StableUnitKey);
            if (existing.TryGetValue(u.StableUnitKey, out var old))
            {
                UpstreamDiffOutcome diff = UpstreamDiffClassifier.ClassifyExisting(u.SourceText, u.SourceHashSha256, old.Src, old.Hash, old.Target, old.State);
                UpdateExistingUnit(old.UnitId, u, diff, tx);
                if (diff.DiffStatus == UpstreamDiffStatus.Unchanged) unchanged++;
                else modified++;
            }
            else
            {
                InsertNewUnit(branchId, containerId, u, existing.Count > 0 ? UpstreamDiffStatus.Added : UpstreamDiffStatus.Base, tx);
                added++;
            }
        }

        int removed = MarkRemovedUnits(existing, incomingKeys, tx);
        return (added, unchanged, modified, removed);
    }

    private Dictionary<string, (long, string, string, string, HitlState)> LoadExistingForContainer(long branchId, long containerId, SqliteTransaction tx)
    {
        Dictionary<string, (long, string, string, string, HitlState)> map = new(StringComparer.Ordinal);
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT stable_unit_key, unit_id, source_text, source_hash_sha256, target_text, hitl_state FROM translation_units WHERE branch_id = $bid AND container_id = $cid;";
        cmd.Parameters.AddWithValue("$bid", branchId);
        cmd.Parameters.AddWithValue("$cid", containerId);
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
        {
            map[r.GetString(0)] = (r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetString(4), ParseHitlState(r.GetString(5)));
        }

        return map;
    }

    private void InsertNewUnit(long branchId, long containerId, ExtractedTranslationUnit u, UpstreamDiffStatus diffStatus, SqliteTransaction tx)
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO translation_units (
                branch_id, container_id, stable_unit_key, form_key, record_sig, edid, subrecord_sig, subrecord_index,
                string_table_kind, external_string_id, pex_string_index, pex_safety_tier,
                source_text, source_hash_sha256, target_text, hitl_state, upstream_diff_status,
                speaker_form_key, quest_form_key, dial_form_key, fuz_duration_ms, reviewer_comment, updated_at_utc)
            VALUES (
                $bid, $cid, $skey, $fk, $rsig, $edid, $ssig, $sidx,
                $tkind, $extId, $pexIdx, $ptier,
                $src, $shash, '', 'UNTRANSLATED', $diff,
                $spk, $qst, $dial, $fuz, $note, $now);
            """;
        BindUnitParameters(cmd, branchId, containerId, u, diffStatus);
        cmd.ExecuteNonQuery();
    }

    private void UpdateExistingUnit(long unitId, ExtractedTranslationUnit u, UpstreamDiffOutcome diff, SqliteTransaction tx)
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE translation_units
            SET source_text = $src, source_hash_sha256 = $shash, hitl_state = $state,
                upstream_diff_status = $diff, previous_source_text = $prevSrc,
                speaker_form_key = $spk, quest_form_key = $qst, dial_form_key = $dial,
                fuz_duration_ms = $fuz, updated_at_utc = $now
            WHERE unit_id = $uid;
            """;
        cmd.Parameters.AddWithValue("$uid", unitId);
        cmd.Parameters.AddWithValue("$src", u.SourceText);
        cmd.Parameters.AddWithValue("$shash", u.SourceHashSha256);
        cmd.Parameters.AddWithValue("$state", ToDbHitlState(diff.ResultingHitlState));
        cmd.Parameters.AddWithValue("$diff", ToDbDiffStatus(diff.DiffStatus));
        cmd.Parameters.AddWithValue("$prevSrc", (object?)diff.PreviousSourceText ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$spk", (object?)u.SpeakerFormKey ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$qst", (object?)u.QuestFormKey ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$dial", (object?)u.DialFormKey ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$fuz", u.FuzDurationMs.HasValue ? (object)u.FuzDurationMs.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    private int MarkRemovedUnits(Dictionary<string, (long UnitId, string Src, string Hash, string Target, HitlState State)> existing, HashSet<string> incomingKeys, SqliteTransaction tx)
    {
        int removed = 0;
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE translation_units SET upstream_diff_status = 'REMOVED' WHERE unit_id = $uid;";
        var pUid = cmd.Parameters.Add("$uid", SqliteType.Integer);

        foreach ((string key, var old) in existing)
        {
            if (incomingKeys.Contains(key)) continue;
            pUid.Value = old.UnitId;
            cmd.ExecuteNonQuery();
            removed++;
        }

        return removed;
    }

    private void BindUnitParameters(SqliteCommand cmd, long branchId, long containerId, ExtractedTranslationUnit u, UpstreamDiffStatus diffStatus)
    {
        cmd.Parameters.AddWithValue("$bid", branchId);
        cmd.Parameters.AddWithValue("$cid", containerId);
        cmd.Parameters.AddWithValue("$skey", u.StableUnitKey);
        cmd.Parameters.AddWithValue("$fk", u.FormKey);
        cmd.Parameters.AddWithValue("$rsig", u.RecordSig);
        cmd.Parameters.AddWithValue("$edid", u.Edid);
        cmd.Parameters.AddWithValue("$ssig", u.SubrecordSig);
        cmd.Parameters.AddWithValue("$sidx", u.SubrecordIndex);
        cmd.Parameters.AddWithValue("$tkind", ToDbTableKind(u.StringTableKind));
        cmd.Parameters.AddWithValue("$extId", u.ExternalStringId.HasValue ? (object)(long)u.ExternalStringId.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("$pexIdx", u.PexStringIndex.HasValue ? (object)u.PexStringIndex.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("$ptier", ToDbPexTier(u.PexSafetyTier));
        cmd.Parameters.AddWithValue("$src", u.SourceText);
        cmd.Parameters.AddWithValue("$shash", u.SourceHashSha256);
        cmd.Parameters.AddWithValue("$diff", ToDbDiffStatus(diffStatus));
        cmd.Parameters.AddWithValue("$spk", (object?)u.SpeakerFormKey ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$qst", (object?)u.QuestFormKey ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$dial", (object?)u.DialFormKey ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$fuz", u.FuzDurationMs.HasValue ? (object)u.FuzDurationMs.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("$note", u.MetadataNote ?? string.Empty);
        cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
    }

    private sealed record UntranslatedUnitSeed(
        long UnitId,
        string RecordSig,
        string SubrecordSig,
        StringTableKind TableKind,
        PexSafetyTier PexTier,
        string SourceText,
        int? FuzDurationMs);

    private Dictionary<string, UntranslatedUnitSeed> LoadUntranslatedSeedMap(long branchId, SqliteTransaction tx)
    {
        Dictionary<string, UntranslatedUnitSeed> map = new(StringComparer.Ordinal);
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT stable_unit_key, unit_id, record_sig, subrecord_sig, string_table_kind, pex_safety_tier, source_text, fuz_duration_ms
            FROM translation_units WHERE branch_id = $bid AND hitl_state = 'UNTRANSLATED';
            """;
        cmd.Parameters.AddWithValue("$bid", branchId);
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
        {
            map[r.GetString(0)] = new UntranslatedUnitSeed(
                r.GetInt64(1), r.GetString(2), r.GetString(3),
                ParseTableKind(r.GetString(4)), ParsePexTier(r.GetString(5)),
                r.GetString(6), r.IsDBNull(7) ? null : r.GetInt32(7));
        }

        return map;
    }

    private void ApplyHydratedTranslation(
        UntranslatedUnitSeed seed,
        string targetText,
        string actorLabel,
        IReadOnlyList<GlossaryTermDto> terms,
        SqliteTransaction tx)
    {
        IReadOnlyList<QaIssue> issues = _qaLinter.Validate(
            seed.RecordSig, seed.SubrecordSig, seed.TableKind, seed.PexTier, seed.SourceText, targetText, seed.FuzDurationMs, terms);
        QaSeverity sev = Domain.Qa.DeterministicQaLinter.GetMaxSeverity(issues);
        HitlState nextState = sev == QaSeverity.Error ? HitlState.NeedsReview : HitlState.HumanEdited;

        UpdateUnitTargetAndQa(seed.UnitId, targetText, string.Empty, nextState, sev, issues, tx);
        AppendRevision(seed.UnitId, ActorKind.PluginPairHarvest, actorLabel, HitlState.Untranslated, nextState, string.Empty, targetText, "Legacy FormKey alignment", tx);
    }

    #endregion
}
