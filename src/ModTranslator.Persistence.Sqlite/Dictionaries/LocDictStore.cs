using Microsoft.Data.Sqlite;
using ModTranslator.Domain.Dictionaries;
using ModTranslator.Domain.Models;

namespace ModTranslator.Persistence.Sqlite.Dictionaries;

/// <summary>
/// Read/write store for portable <c>.locdict</c> community dictionary SQLite databases.
/// Handles high-throughput transactional ingestion, bounded FTS5/trigram indexing, and bounded N5 term-stat aggregation.
/// </summary>
public sealed class LocDictStore : IDisposable
{
    #region Fields & Construction

    private readonly SqliteConnection _conn;
    public string FilePath { get; }

    private LocDictStore(SqliteConnection conn, string filePath)
    {
        _conn = conn;
        FilePath = Path.GetFullPath(filePath);
    }

    /// <summary>Opens an existing <c>.locdict</c> or creates a new one with the supplied metadata.</summary>
    public static LocDictStore OpenOrCreate(
        string dictPath,
        string? dictId = null,
        string? displayName = null,
        string gameId = "skyrimse",
        string sourceLocale = "en",
        string targetLocale = "es",
        DictionaryTierKind tierKind = DictionaryTierKind.Community,
        string author = "",
        string description = "")
    {
        SqliteConnection conn = LocDictSchemaInitializer.OpenAndInitialize(dictPath, readOnly: false);
        LocDictStore store = new(conn, dictPath);
        if (!store.HasMetadata())
        {
            string fallbackId = Path.GetFileNameWithoutExtension(dictPath).ToLowerInvariant();
            store.UpsertMetadata(
                string.IsNullOrWhiteSpace(dictId) ? fallbackId : dictId,
                string.IsNullOrWhiteSpace(displayName) ? fallbackId : displayName,
                gameId,
                sourceLocale,
                targetLocale,
                tierKind,
                "1.0.0",
                author,
                description);
        }

        return store;
    }

    /// <summary>Opens an existing <c>.locdict</c> database strictly in read-only mode.</summary>
    public static LocDictStore OpenReadOnly(string dictPath) =>
        new(LocDictSchemaInitializer.OpenAndInitialize(dictPath, readOnly: true), dictPath);

    public void Dispose() => _conn.Dispose();

    #endregion

    #region Metadata Operations

    /// <summary>Returns <c>true</c> if <c>dict_meta</c> has been populated.</summary>
    public bool HasMetadata()
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM dict_meta;";
        return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
    }

    /// <summary>Inserts or updates dictionary metadata inside <c>dict_meta</c>.</summary>
    public void UpsertMetadata(
        string dictId,
        string displayName,
        string gameId,
        string sourceLocale,
        string targetLocale,
        DictionaryTierKind tierKind,
        string version,
        string author,
        string description)
    {
        string now = DateTime.UtcNow.ToString("O");
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO dict_meta
                (dict_id, display_name, game_id, source_locale, target_locale, tier_kind, version, author, description, created_at_utc, updated_at_utc)
            VALUES ($id, $name, $game, $src, $dst, $tier, $ver, $author, $desc, $now, $now)
            ON CONFLICT(dict_id) DO UPDATE SET
                display_name = excluded.display_name,
                game_id = excluded.game_id,
                source_locale = excluded.source_locale,
                target_locale = excluded.target_locale,
                tier_kind = excluded.tier_kind,
                version = excluded.version,
                author = excluded.author,
                description = excluded.description,
                updated_at_utc = excluded.updated_at_utc;
            """;
        cmd.Parameters.AddWithValue("$id", dictId);
        cmd.Parameters.AddWithValue("$name", displayName);
        cmd.Parameters.AddWithValue("$game", gameId);
        cmd.Parameters.AddWithValue("$src", sourceLocale);
        cmd.Parameters.AddWithValue("$dst", targetLocale);
        cmd.Parameters.AddWithValue("$tier", ToDbTier(tierKind));
        cmd.Parameters.AddWithValue("$ver", version);
        cmd.Parameters.AddWithValue("$author", author);
        cmd.Parameters.AddWithValue("$desc", description);
        cmd.Parameters.AddWithValue("$now", now);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Reads dictionary metadata alongside live entry and N5 term-stat counts.</summary>
    public DictionaryMetadataDto GetMetadata()
    {
        int entryCount = QueryScalarInt("SELECT COUNT(*) FROM dict_entries;");
        int termStatCount = QueryScalarInt("SELECT COUNT(*) FROM dict_term_stats;");

        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = """
            SELECT dict_id, display_name, game_id, source_locale, target_locale, tier_kind, version, author, description, updated_at_utc
            FROM dict_meta LIMIT 1;
            """;
        using SqliteDataReader r = cmd.ExecuteReader();
        if (!r.Read())
            throw new InvalidDataException($"Dictionary database has no metadata row: {FilePath}");

        return new DictionaryMetadataDto(
            r.GetString(0),
            r.GetString(1),
            r.GetString(2),
            r.GetString(3),
            r.GetString(4),
            ParseDbTier(r.GetString(5)),
            r.GetString(6),
            r.GetString(7),
            r.GetString(8),
            entryCount,
            termStatCount,
            FilePath,
            r.GetString(9));
    }

    #endregion

    #region Ingestion & Bounded Index Rebuild

    /// <summary>
    /// Bulk-ingests aligned entries inside one SQLite transaction and optionally rebuilds FTS5,
    /// bounded trigram FTS (&lt;= 256 chars, no BOOK:DESC), and bounded N5 <c>dict_term_stats</c>.
    /// </summary>
    public int IngestEntries(
        string containerName,
        DictionarySourceKind sourceKind,
        string sourceSha256,
        IReadOnlyList<DictionaryEntryInput> entries,
        bool rebuildIndexes = true)
    {
        int written = 0;
        using (SqliteTransaction tx = _conn.BeginTransaction())
        {
            long sourceId = InsertSourceRecord(tx, containerName, sourceKind, sourceSha256, entries.Count);
            using SqliteCommand upsert = BuildUpsertCommand(tx);

            foreach (DictionaryEntryInput entry in entries)
            {
                string srcNorm = StructuralNormalizer.NormalizeText(entry.SourceText);
                if (string.IsNullOrEmpty(srcNorm) || string.IsNullOrWhiteSpace(entry.TargetText))
                    continue;

                string srcHash = StructuralNormalizer.ComputeSha256Hex(srcNorm);
                StructuralSkeletonResult skel = StructuralNormalizer.BuildStructuralSkeleton(entry.SourceText);

                upsert.Parameters["$sid"].Value = sourceId;
                upsert.Parameters["$fk"].Value = entry.FormKey ?? string.Empty;
                upsert.Parameters["$rec"].Value = entry.RecordSig ?? string.Empty;
                upsert.Parameters["$sub"].Value = entry.SubrecordSig ?? string.Empty;
                upsert.Parameters["$dom"].Value = SemanticDomainMapper.ToDbValue(entry.Domain);
                upsert.Parameters["$src"].Value = entry.SourceText;
                upsert.Parameters["$norm"].Value = srcNorm;
                upsert.Parameters["$hash"].Value = srcHash;
                upsert.Parameters["$skel"].Value = skel.Slots.Count > 0 ? skel.Skeleton : string.Empty;
                upsert.Parameters["$shash"].Value = skel.SkeletonHash;
                upsert.Parameters["$dst"].Value = entry.TargetText;
                upsert.Parameters["$qw"].Value = entry.QualityWeight;
                upsert.ExecuteNonQuery();
                written++;
            }

            TouchUpdatedAt(tx);
            tx.Commit();
        }

        if (rebuildIndexes)
            RebuildSearchAndTermStats();

        return written;
    }

    /// <summary>Harvests only <c>APPROVED</c> and <c>LOCKED</c> units from a <see cref="LocProjStore"/>.</summary>
    public int HarvestApprovedFromLocProj(LocProjStore locProj, string? branchSlug = null)
    {
        ProjectSummaryDto summary = locProj.GetProjectSummary();
        IEnumerable<BranchSummaryDto> branches = string.IsNullOrWhiteSpace(branchSlug)
            ? summary.Branches
            : summary.Branches.Where(b => b.BranchSlug.Equals(branchSlug, StringComparison.OrdinalIgnoreCase));

        List<DictionaryEntryInput> entries = [];
        foreach (BranchSummaryDto branch in branches)
        {
            UnitPageResult page = locProj.QueryUnitsPage(new UnitQueryFilter(
                branch.BranchSlug,
                0,
                250_000,
                HitlStates: [HitlState.Approved, HitlState.Locked]));

            foreach (TranslationUnitRowDto u in page.Rows)
            {
                if (string.IsNullOrWhiteSpace(u.SourceText) || string.IsNullOrWhiteSpace(u.TargetText))
                    continue;

                SemanticDomain domain = SemanticDomainMapper.Classify(u.RecordSig, u.SubrecordSig);
                entries.Add(new DictionaryEntryInput(u.FormKey, u.RecordSig, u.SubrecordSig, domain, u.SourceText, u.TargetText, 1.0));
            }
        }

        return IngestEntries(summary.Name, DictionarySourceKind.LocProjApproved, string.Empty, entries, rebuildIndexes: true);
    }

    /// <summary>
    /// Rebuilds <c>dict_entries_fts</c>, bounded <c>dict_entries_trigram_fts</c> (&lt;= 256 chars, excluding BOOK:DESC/CNAM),
    /// and bounded N5 <c>dict_term_stats</c> (short terminological domains only, stopwords filtered).
    /// </summary>
    public void RebuildSearchAndTermStats()
    {
        using SqliteTransaction tx = _conn.BeginTransaction();
        ExecuteNonQuery(tx, "INSERT INTO dict_entries_fts(dict_entries_fts) VALUES('rebuild');");
        RebuildBoundedTrigramIndex(tx);
        RebuildBoundedTermStats(tx);
        TouchUpdatedAt(tx);
        tx.Commit();
    }

    /// <summary>Compacts the database for portable single-file community sharing.</summary>
    public void CompactForDistribution()
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE); VACUUM;";
        cmd.ExecuteNonQuery();
    }

    private void RebuildBoundedTrigramIndex(SqliteTransaction tx)
    {
        ExecuteNonQuery(tx, "DELETE FROM dict_entries_trigram_fts;");
        ExecuteNonQuery(tx, """
            INSERT INTO dict_entries_trigram_fts(rowid, source_text)
            SELECT entry_id, source_text
            FROM dict_entries
            WHERE length(source_text) <= 256
              AND NOT (record_sig = 'BOOK' AND subrecord_sig IN ('DESC', 'CNAM'));
            """);
    }

    private void RebuildBoundedTermStats(SqliteTransaction tx)
    {
        ExecuteNonQuery(tx, "DELETE FROM dict_term_stats;");

        // Map: (Domain, SourceTermNorm) -> (DisplaySample, NgramLen, Dict<TargetTerm, SupportCount>)
        Dictionary<(SemanticDomain Domain, string Norm), (string Display, int Len, Dictionary<string, int> Targets)> agg = new();

        using (SqliteCommand scan = _conn.CreateCommand())
        {
            scan.Transaction = tx;
            scan.CommandText = """
                SELECT semantic_domain, record_sig, subrecord_sig, source_text, target_text, occurrence_count
                FROM dict_entries
                WHERE semantic_domain IN ('ITEMS', 'NAMES_ACTORS', 'PLACES', 'MAGIC_PERKS', 'UI_SCRIPTS')
                  AND length(source_text) <= 80;
                """;
            using SqliteDataReader r = scan.ExecuteReader();
            while (r.Read())
            {
                SemanticDomain domain = SemanticDomainMapper.ParseDbValue(r.GetString(0));
                string recSig = r.GetString(1);
                string subSig = r.GetString(2);
                string src = r.GetString(3);
                string dst = r.GetString(4).Trim();
                int count = Math.Max(1, r.GetInt32(5));

                if (!StructuralNormalizer.ShouldIndexForTermStats(domain, recSig, subSig, src, out IReadOnlyList<string> tokens))
                    continue;

                if (tokens.Count > 5)
                    continue;

                string phraseNorm = string.Join(' ', tokens);
                if (tokens.Count == 1 && StructuralNormalizer.IsIsolatedStopword(phraseNorm))
                    continue;

                var key = (domain, phraseNorm);
                if (!agg.TryGetValue(key, out var bucket))
                {
                    bucket = (src.Trim(), tokens.Count, new Dictionary<string, int>(StringComparer.Ordinal));
                    agg[key] = bucket;
                }

                bucket.Targets[dst] = bucket.Targets.GetValueOrDefault(dst) + count;
            }
        }

        WriteAggregatedTermStats(tx, agg);
    }

    private void WriteAggregatedTermStats(
        SqliteTransaction tx,
        Dictionary<(SemanticDomain Domain, string Norm), (string Display, int Len, Dictionary<string, int> Targets)> agg)
    {
        using SqliteCommand ins = _conn.CreateCommand();
        ins.Transaction = tx;
        ins.CommandText = """
            INSERT INTO dict_term_stats
                (semantic_domain, ngram_len, source_term_norm, source_term_display, target_term, support_count, total_domain_count, stability_ratio, shannon_entropy)
            VALUES ($dom, $len, $norm, $disp, $dst, $sup, $tot, $stab, $ent);
            """;
        ins.Parameters.Add("$dom", SqliteType.Text);
        ins.Parameters.Add("$len", SqliteType.Integer);
        ins.Parameters.Add("$norm", SqliteType.Text);
        ins.Parameters.Add("$disp", SqliteType.Text);
        ins.Parameters.Add("$dst", SqliteType.Text);
        ins.Parameters.Add("$sup", SqliteType.Integer);
        ins.Parameters.Add("$tot", SqliteType.Integer);
        ins.Parameters.Add("$stab", SqliteType.Real);
        ins.Parameters.Add("$ent", SqliteType.Real);

        foreach (((SemanticDomain domain, string norm), (string display, int len, Dictionary<string, int> targets)) in agg)
        {
            int total = targets.Values.Sum();
            double entropy = ComputeShannonEntropy(targets.Values, total);

            foreach ((string targetTerm, int support) in targets)
            {
                ins.Parameters["$dom"].Value = SemanticDomainMapper.ToDbValue(domain);
                ins.Parameters["$len"].Value = len;
                ins.Parameters["$norm"].Value = norm;
                ins.Parameters["$disp"].Value = display;
                ins.Parameters["$dst"].Value = targetTerm;
                ins.Parameters["$sup"].Value = support;
                ins.Parameters["$tot"].Value = total;
                ins.Parameters["$stab"].Value = Math.Round((double)support / total, 6);
                ins.Parameters["$ent"].Value = Math.Round(entropy, 6);
                ins.ExecuteNonQuery();
            }
        }
    }

    private static double ComputeShannonEntropy(IEnumerable<int> counts, int total)
    {
        if (total <= 0) return 0.0;
        double h = 0.0;
        foreach (int c in counts)
        {
            if (c <= 0) continue;
            double p = (double)c / total;
            h -= p * Math.Log2(p);
        }

        return h;
    }

    #endregion

    #region Queries & Export Readers

    /// <summary>Interactive FTS5 search over <c>dict_entries</c> for the Dictionary Manager UI.</summary>
    public IReadOnlyList<PortableDictionaryEntry> SearchEntries(string query, SemanticDomain? domain = null, int limit = 50)
    {
        string trimmed = (query ?? string.Empty).Trim();
        int safeLimit = Math.Clamp(limit, 1, 500);
        List<PortableDictionaryEntry> results = [];

        using SqliteCommand cmd = _conn.CreateCommand();
        if (string.IsNullOrEmpty(trimmed))
        {
            cmd.CommandText = domain.HasValue
                ? "SELECT form_key, record_sig, subrecord_sig, semantic_domain, source_text, target_text, quality_weight FROM dict_entries WHERE semantic_domain = $dom ORDER BY occurrence_count DESC, entry_id ASC LIMIT $lim;"
                : "SELECT form_key, record_sig, subrecord_sig, semantic_domain, source_text, target_text, quality_weight FROM dict_entries ORDER BY occurrence_count DESC, entry_id ASC LIMIT $lim;";
        }
        else
        {
            string ftsQuery = BuildSafeFtsQuery(trimmed);
            cmd.CommandText = domain.HasValue
                ? """
                  SELECT e.form_key, e.record_sig, e.subrecord_sig, e.semantic_domain, e.source_text, e.target_text, e.quality_weight
                  FROM dict_entries_fts f
                  JOIN dict_entries e ON e.entry_id = f.rowid
                  WHERE dict_entries_fts MATCH $q AND e.semantic_domain = $dom
                  ORDER BY bm25(dict_entries_fts), e.occurrence_count DESC
                  LIMIT $lim;
                  """
                : """
                  SELECT e.form_key, e.record_sig, e.subrecord_sig, e.semantic_domain, e.source_text, e.target_text, e.quality_weight
                  FROM dict_entries_fts f
                  JOIN dict_entries e ON e.entry_id = f.rowid
                  WHERE dict_entries_fts MATCH $q
                  ORDER BY bm25(dict_entries_fts), e.occurrence_count DESC
                  LIMIT $lim;
                  """;
            cmd.Parameters.AddWithValue("$q", ftsQuery);
        }

        if (domain.HasValue)
            cmd.Parameters.AddWithValue("$dom", SemanticDomainMapper.ToDbValue(domain.Value));
        cmd.Parameters.AddWithValue("$lim", safeLimit);

        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
        {
            results.Add(new PortableDictionaryEntry(
                r.GetString(0), r.GetString(1), r.GetString(2),
                r.GetString(3), r.GetString(4), r.GetString(5), r.GetDouble(6)));
        }

        return results;
    }

    /// <summary>Exports all dictionary entries for community JSON/TSV/TMX serialization.</summary>
    public IReadOnlyList<PortableDictionaryEntry> ExportAllEntries()
    {
        List<PortableDictionaryEntry> results = [];
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT form_key, record_sig, subrecord_sig, semantic_domain, source_text, target_text, quality_weight FROM dict_entries ORDER BY entry_id ASC;";
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
        {
            results.Add(new PortableDictionaryEntry(
                r.GetString(0), r.GetString(1), r.GetString(2),
                r.GetString(3), r.GetString(4), r.GetString(5), r.GetDouble(6)));
        }

        return results;
    }

    /// <summary>Returns the count of entries indexed inside the bounded trigram FTS5 table (useful for diagnostics/tests).</summary>
    public int GetTrigramRowCount() => QueryScalarInt("SELECT COUNT(*) FROM dict_entries_trigram_fts;");

    /// <summary>Internal reader used by <see cref="StackedDictionaryMatcher"/> to load an in-memory batch snapshot.</summary>
    internal SqliteConnection Connection => _conn;

    #endregion

    #region Private SQL Helpers

    private long InsertSourceRecord(
        SqliteTransaction tx,
        string containerName,
        DictionarySourceKind kind,
        string sha256,
        int count)
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO dict_sources (container_name, source_kind, source_sha256, entry_count, harvested_at_utc)
            VALUES ($name, $kind, $sha, $cnt, $now);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$name", containerName);
        cmd.Parameters.AddWithValue("$kind", ToDbSourceKind(kind));
        cmd.Parameters.AddWithValue("$sha", sha256);
        cmd.Parameters.AddWithValue("$cnt", count);
        cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    private SqliteCommand BuildUpsertCommand(SqliteTransaction tx)
    {
        SqliteCommand cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO dict_entries
                (source_id, form_key, record_sig, subrecord_sig, semantic_domain, source_text, source_norm, source_norm_hash, structural_skeleton, structural_hash, target_text, occurrence_count, quality_weight)
            VALUES ($sid, $fk, $rec, $sub, $dom, $src, $norm, $hash, $skel, $shash, $dst, 1, $qw)
            ON CONFLICT(form_key, record_sig, subrecord_sig, source_norm_hash, target_text) DO UPDATE SET
                occurrence_count = dict_entries.occurrence_count + 1,
                quality_weight = MAX(dict_entries.quality_weight, excluded.quality_weight);
            """;
        cmd.Parameters.Add("$sid", SqliteType.Integer);
        cmd.Parameters.Add("$fk", SqliteType.Text);
        cmd.Parameters.Add("$rec", SqliteType.Text);
        cmd.Parameters.Add("$sub", SqliteType.Text);
        cmd.Parameters.Add("$dom", SqliteType.Text);
        cmd.Parameters.Add("$src", SqliteType.Text);
        cmd.Parameters.Add("$norm", SqliteType.Text);
        cmd.Parameters.Add("$hash", SqliteType.Text);
        cmd.Parameters.Add("$skel", SqliteType.Text);
        cmd.Parameters.Add("$shash", SqliteType.Text);
        cmd.Parameters.Add("$dst", SqliteType.Text);
        cmd.Parameters.Add("$qw", SqliteType.Real);
        return cmd;
    }

    private void TouchUpdatedAt(SqliteTransaction tx)
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE dict_meta SET updated_at_utc = $now;";
        cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    private int QueryScalarInt(string sql)
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    private void ExecuteNonQuery(SqliteTransaction tx, string sql)
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static string BuildSafeFtsQuery(string input)
    {
        string[] parts = input.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join(" AND ", parts.Select(p => $"\"{p.Replace("\"", "\"\"")}\"*"));
    }

    private static string ToDbTier(DictionaryTierKind tier) => tier switch
    {
        DictionaryTierKind.Personal => "PERSONAL",
        DictionaryTierKind.OfficialBase => "OFFICIAL_BASE",
        DictionaryTierKind.WorkspaceHistory => "WORKSPACE_HISTORY",
        _ => "COMMUNITY"
    };

    public static DictionaryTierKind ParseDbTier(string? val) => (val ?? string.Empty).ToUpperInvariant() switch
    {
        "PERSONAL" => DictionaryTierKind.Personal,
        "OFFICIAL_BASE" => DictionaryTierKind.OfficialBase,
        "WORKSPACE_HISTORY" => DictionaryTierKind.WorkspaceHistory,
        _ => DictionaryTierKind.Community
    };

    private static string ToDbSourceKind(DictionarySourceKind kind) => kind switch
    {
        DictionarySourceKind.BaseGameBsa => "BASE_GAME_BSA",
        DictionarySourceKind.PluginPair => "PLUGIN_PAIR",
        DictionarySourceKind.LocProjApproved => "LOCPROJ_APPROVED",
        DictionarySourceKind.JsonImport => "JSON_IMPORT",
        DictionarySourceKind.TsvImport => "TSV_IMPORT",
        _ => "TMX_IMPORT"
    };

    #endregion
}
