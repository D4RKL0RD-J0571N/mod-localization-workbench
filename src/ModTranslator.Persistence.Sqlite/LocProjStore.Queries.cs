using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using ModTranslator.Domain.Models;

namespace ModTranslator.Persistence.Sqlite;

public sealed partial class LocProjStore
{
    private const string UnitSelectColumns = """
        u.unit_id, u.stable_unit_key, u.form_key, u.record_sig, u.edid, u.subrecord_sig, u.subrecord_index,
        u.string_table_kind, u.pex_safety_tier, u.source_text, u.target_text, u.hitl_state,
        u.upstream_diff_status, u.previous_source_text, u.qa_severity, u.qa_report_json,
        u.speaker_form_key, u.quest_form_key, u.dial_form_key, u.fuz_duration_ms, u.reviewer_comment,
        c.relative_path, u.updated_at_utc, u.rereading_text,
        u.queued_for_mcp, u.mcp_queue_note, u.mcp_queued_at_utc
        """;

    #region Virtualized Grid & Facet Queries

    /// <summary>
    /// Queries paged translation units with multi-mode search, filtering, sorting, and live facet counts.
    /// </summary>
    public UnitPageResult QueryUnitsPage(UnitQueryFilter filter)
    {
        ValidateQueryFilter(filter);
        long branchId = ResolveBranchId(filter.BranchSlug);
        List<SqliteParameter> parameters = [];
        string whereClause = BuildFilterWhereClause(branchId, filter, parameters, out bool usesFtsJoin);
        string fromClause = BuildFromClause(usesFtsJoin);

        int total = ExecuteScalarInt($"SELECT COUNT(*) {fromClause} {whereClause};", parameters);
        List<TranslationUnitRowDto> rows = LoadUnitRows(fromClause, whereClause, filter, parameters);
        Dictionary<string, int> stateCounts = LoadFacetCounts(branchId, "hitl_state");
        Dictionary<string, int> diffCounts = LoadFacetCounts(branchId, "upstream_diff_status");
        Dictionary<string, int> qaCounts = LoadFacetCounts(branchId, "qa_severity");
        Dictionary<string, int> recordCounts = LoadFacetCounts(branchId, "record_sig");
        int queuedMcpCount = ExecuteScalarInt(
            "SELECT COUNT(*) FROM translation_units WHERE branch_id = $bid AND queued_for_mcp = 1;",
            [new SqliteParameter("$bid", branchId)]);

        return new UnitPageResult(total, rows, stateCounts, diffCounts, qaCounts, recordCounts, queuedMcpCount);
    }

    /// <summary>
    /// Returns all units matching a branch and optional HITL state whitelist (used for DSD/ESP/PEX exports).
    /// </summary>
    public IReadOnlyList<TranslationUnitRowDto> LoadExportUnits(string branchSlug, IReadOnlySet<HitlState> allowedStates)
    {
        long branchId = ResolveBranchId(branchSlug);
        string inClause = string.Join(",", allowedStates.Select(s => $"'{ToDbHitlState(s)}'"));
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT {UnitSelectColumns}
            FROM translation_units u
            JOIN source_containers c ON c.container_id = u.container_id
            WHERE u.branch_id = $bid AND u.hitl_state IN ({inClause}) AND u.upstream_diff_status <> 'REMOVED'
            ORDER BY u.unit_id ASC;
            """;
        cmd.Parameters.AddWithValue("$bid", branchId);
        return ReadUnitList(cmd);
    }

    /// <summary>
    /// Selects untranslated, AI-eligible units (never returning APPROVED, LOCKED, HUMAN_EDITED, or TIER_3 PEX).
    /// </summary>
    public (IReadOnlyList<TranslationUnitRowDto> Eligible, int ExcludedProtected, int ExcludedPexLocked) QueryAiEligibleUnits(
        string branchSlug,
        IReadOnlyList<string> recordSigs,
        int maxUnits)
    {
        long branchId = ResolveBranchId(branchSlug);
        int protectedCount = ExecuteScalarInt(
            "SELECT COUNT(*) FROM translation_units WHERE branch_id = $bid AND hitl_state IN ('APPROVED','LOCKED','HUMAN_EDITED');",
            [new SqliteParameter("$bid", branchId)]);
        int pexLocked = ExecuteScalarInt(
            "SELECT COUNT(*) FROM translation_units WHERE branch_id = $bid AND pex_safety_tier = 'TIER_3_STRUCTURAL_LOCKED';",
            [new SqliteParameter("$bid", branchId)]);

        string recFilter = recordSigs.Count > 0
            ? $"AND u.record_sig IN ({string.Join(",", recordSigs.Select((_, i) => $"$r{i}"))})"
            : string.Empty;

        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT {UnitSelectColumns}
            FROM translation_units u
            JOIN source_containers c ON c.container_id = u.container_id
            WHERE u.branch_id = $bid
              AND u.hitl_state IN ('UNTRANSLATED', 'NEEDS_REVIEW')
              AND u.pex_safety_tier <> 'TIER_3_STRUCTURAL_LOCKED'
              AND u.upstream_diff_status <> 'REMOVED'
              {recFilter}
            ORDER BY u.quest_form_key, u.dial_form_key, u.unit_id
            LIMIT $lim;
            """;
        cmd.Parameters.AddWithValue("$bid", branchId);
        cmd.Parameters.AddWithValue("$lim", maxUnits);
        for (int i = 0; i < recordSigs.Count; i++)
            cmd.Parameters.AddWithValue($"$r{i}", recordSigs[i]);

        return (ReadUnitList(cmd), protectedCount, pexLocked);
    }

    /// <summary>
    /// Loads all units matching either an explicit ID list or the active filter (without paging limits).
    /// </summary>
    public IReadOnlyList<TranslationUnitRowDto> LoadUnitsForOperation(
        string branchSlug,
        BatchScopeKind scope,
        IReadOnlyList<long>? unitIds,
        UnitQueryFilter? filter)
    {
        long branchId = ResolveBranchId(branchSlug);
        if (scope == BatchScopeKind.SelectedIds)
            return LoadUnitsByIds(branchId, unitIds ?? []);

        UnitQueryFilter effective = (filter ?? new UnitQueryFilter(branchSlug)) with { BranchSlug = branchSlug };
        ValidateQueryFilter(effective);
        List<SqliteParameter> parameters = [];
        string whereClause = BuildFilterWhereClause(branchId, effective, parameters, out bool usesFts);
        string fromClause = BuildFromClause(usesFts);

        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = $"SELECT {UnitSelectColumns} {fromClause} {whereClause} ORDER BY u.unit_id ASC;";
        foreach (SqliteParameter param in parameters)
            cmd.Parameters.Add(new SqliteParameter(param.ParameterName, param.Value));

        return ReadUnitList(cmd);
    }

    #endregion

    #region Relational Context Inspector & Fuzzy TM

    /// <summary>
    /// Retrieves full relational context, dialogue thread, fuzzy TM, glossary hits, AI candidates, and audit history.
    /// </summary>
    public UnitContextInspectorDto GetUnitInspector(string branchSlug, long unitId)
    {
        long branchId = ResolveBranchId(branchSlug);
        TranslationUnitRowDto unit = LoadSingleUnit(branchId, unitId);
        SpeakerProfileDto? speaker = LoadSpeakerProfile(branchId, unit.SpeakerFormKey);
        QuestSummaryDto? quest = LoadQuestSummary(branchId, unit.QuestFormKey);
        string? topicTitle = LoadTopicTitle(branchId, unit.DialFormKey);
        List<DialogueLinePreview> thread = LoadDialogueThread(branchId, unit.DialFormKey, unit.UnitId);
        List<TmMatchDto> tm = QueryFuzzyTm(unit.SourceText);
        List<GlossaryTermDto> glossary = LoadMatchingGlossaryTerms(unit.SourceText);
        List<AiCandidateDto> candidates = LoadCandidatesForUnit(unit.UnitId);
        List<RevisionEntryDto> revisions = LoadRevisionsForUnit(unit.UnitId);

        string? callSite = unit.StringTableKind == StringTableKind.Pex ? unit.ReviewerComment : null;
        return new UnitContextInspectorDto(unit, speaker, quest, topicTitle, callSite, thread, tm, glossary, candidates, revisions);
    }

    private List<TmMatchDto> QueryFuzzyTm(string sourceText)
    {
        if (string.IsNullOrWhiteSpace(sourceText) || sourceText.Length < 3)
            return [];

        string query = string.Join(" OR ", sourceText.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new string(w.Where(char.IsLetterOrDigit).ToArray()))
            .Where(w => w.Length >= 3)
            .Take(6)
            .Select(w => $"\"{w}\""));
        if (string.IsNullOrEmpty(query))
            return [];

        List<(long Id, string Src, string Dst, string Prov, string Branch)> raw = [];
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = """
            SELECT m.tm_id, m.source_text, m.target_text, m.provenance, m.origin_branch_slug
            FROM tm_trigram_fts f
            JOIN translation_memory m ON m.tm_id = f.rowid
            WHERE tm_trigram_fts MATCH $q
            LIMIT 25;
            """;
        cmd.Parameters.AddWithValue("$q", query);
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
            raw.Add((r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4)));

        return raw.Select(x => new TmMatchDto(x.Id, x.Src, x.Dst, ComputeSimilarity(sourceText, x.Src), x.Prov, x.Branch))
            .Where(m => m.Similarity >= 0.45)
            .OrderByDescending(m => m.Similarity)
            .Take(6)
            .ToList();
    }

    private static double ComputeSimilarity(string a, string b)
    {
        if (a == b) return 1.0;
        int maxLen = Math.Max(a.Length, b.Length);
        return maxLen == 0 ? 1.0 : Math.Max(0, 1.0 - (LevenshteinDistance(a, b) / (double)maxLen));
    }

    private static int LevenshteinDistance(string s, string t)
    {
        int n = Math.Min(s.Length, 256), m = Math.Min(t.Length, 256);
        int[] prev = new int[m + 1];
        int[] curr = new int[m + 1];
        for (int j = 0; j <= m; j++) prev[j] = j;
        for (int i = 1; i <= n; i++)
        {
            curr[0] = i;
            for (int j = 1; j <= m; j++)
                curr[j] = Math.Min(Math.Min(curr[j - 1] + 1, prev[j] + 1), prev[j - 1] + (s[i - 1] == t[j - 1] ? 0 : 1));
            (prev, curr) = (curr, prev);
        }
        return prev[m];
    }

    #endregion

    #region Dynamic Filter & Search Builders

    private static void ValidateQueryFilter(UnitQueryFilter filter)
    {
        if (filter.SearchMode == SearchMode.Regex && !string.IsNullOrWhiteSpace(filter.SearchQuery))
        {
            try { _ = new Regex(filter.SearchQuery, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250)); }
            catch (ArgumentException ex) { throw new ArgumentException($"Invalid regular expression: {ex.Message}", ex); }
        }
    }

    private static string BuildFromClause(bool usesFtsJoin) => usesFtsJoin
        ? "FROM translation_units u JOIN source_containers c ON c.container_id = u.container_id JOIN translation_units_fts fts ON fts.rowid = u.unit_id"
        : "FROM translation_units u JOIN source_containers c ON c.container_id = u.container_id";

    private static string BuildFilterWhereClause(long branchId, UnitQueryFilter filter, List<SqliteParameter> p, out bool usesFtsJoin)
    {
        StringBuilder sb = new("WHERE u.branch_id = $bid ");
        p.Add(new SqliteParameter("$bid", branchId));

        usesFtsJoin = AppendSearchPredicate(filter, p, sb);
        AppendFacetPredicates(filter, p, sb);
        AppendTargetPresencePredicate(filter.TargetPresence, sb);
        AppendColumnQuickFilters(filter, p, sb);
        return sb.ToString();
    }

    private static bool AppendSearchPredicate(UnitQueryFilter filter, List<SqliteParameter> p, StringBuilder sb)
    {
        string raw = filter.SearchQuery?.Trim() ?? string.Empty;
        if (raw.Length == 0)
            return false;

        if (filter.SearchMode == SearchMode.Fts5 && filter.SearchScope != SearchScope.Identity)
        {
            string? ftsExpr = BuildSafeFts5Query(raw);
            if (!string.IsNullOrEmpty(ftsExpr))
            {
                string colPrefix = filter.SearchScope switch
                {
                    SearchScope.Source => "{source_text} : ",
                    SearchScope.Target => "{target_text} : ",
                    SearchScope.Notes => "{reviewer_comment} : ",
                    _ => string.Empty
                };
                sb.Append("AND translation_units_fts MATCH $fts ");
                p.Add(new SqliteParameter("$fts", $"{colPrefix}{ftsExpr}"));
                return true;
            }
        }

        int cs = filter.CaseSensitive ? 1 : 0;
        if (filter.SearchMode == SearchMode.Smart)
            AppendSmartTokenPredicates(raw, filter.SearchScope, cs, p, sb);
        else
        {
            string fn = filter.SearchMode switch
            {
                SearchMode.Regex => "mt_regex",
                SearchMode.Exact => "mt_exact",
                _ => "mt_contains"
            };
            p.Add(new SqliteParameter("$sq0", raw));
            sb.Append($"AND ({BuildScopeExpr(filter.SearchScope, fn, "$sq0", cs)}) ");
        }

        return false;
    }

    private static void AppendSmartTokenPredicates(string raw, SearchScope scope, int cs, List<SqliteParameter> p, StringBuilder sb)
    {
        List<string> tokens = TokenizeSmartQuery(raw);
        for (int i = 0; i < tokens.Count; i++)
        {
            string param = $"$sq{i}";
            p.Add(new SqliteParameter(param, tokens[i]));
            sb.Append($"AND ({BuildScopeExpr(scope, "mt_contains", param, cs)}) ");
        }
    }

    private static List<string> TokenizeSmartQuery(string query)
    {
        List<string> tokens = [];
        foreach (Match m in Regex.Matches(query, "\"([^\"]+)\"|\\S+"))
        {
            string val = m.Groups[1].Success ? m.Groups[1].Value : m.Value;
            if (!string.IsNullOrWhiteSpace(val))
                tokens.Add(val);
        }
        return tokens;
    }

    private static string BuildScopeExpr(SearchScope scope, string fn, string paramName, int cs)
    {
        IReadOnlyList<string> cols = scope switch
        {
            SearchScope.Source => ["u.source_text"],
            SearchScope.Target => ["u.target_text"],
            SearchScope.Identity => ["u.form_key", "u.edid", "u.stable_unit_key", "(u.record_sig || ':' || u.subrecord_sig)"],
            SearchScope.Notes => ["u.reviewer_comment"],
            _ => ["u.source_text", "u.target_text", "u.edid", "u.form_key", "u.stable_unit_key", "(u.record_sig || ':' || u.subrecord_sig)", "u.reviewer_comment"]
        };
        return string.Join(" OR ", cols.Select(c => $"{fn}({c}, {paramName}, {cs}) = 1"));
    }

    private static string? BuildSafeFts5Query(string raw)
    {
        List<string> words = [];
        foreach (Match m in Regex.Matches(raw, @"[\p{L}\p{N}_']+"))
            words.Add($"\"{m.Value.Replace("\"", "\"\"")}\"*");

        return words.Count == 0 ? null : string.Join(" AND ", words);
    }

    private static void AppendFacetPredicates(UnitQueryFilter filter, List<SqliteParameter> p, StringBuilder sb)
    {
        if (filter.HitlStates is { Count: > 0 })
            sb.Append($"AND u.hitl_state IN ({string.Join(",", filter.HitlStates.Select(s => $"'{ToDbHitlState(s)}'"))}) ");

        if (filter.DiffStatuses is { Count: > 0 })
            sb.Append($"AND u.upstream_diff_status IN ({string.Join(",", filter.DiffStatuses.Select(d => $"'{ToDbDiffStatus(d)}'"))}) ");

        if (filter.QaSeverities is { Count: > 0 })
            sb.Append($"AND u.qa_severity IN ({string.Join(",", filter.QaSeverities.Select(q => $"'{q.ToString().ToUpperInvariant()}'"))}) ");

        if (filter.PexSafetyTiers is { Count: > 0 })
            sb.Append($"AND u.pex_safety_tier IN ({string.Join(",", filter.PexSafetyTiers.Select(t => $"'{ToDbPexTier(t)}'"))}) ");

        if (filter.RecordSigs is { Count: > 0 })
        {
            string holders = string.Join(",", filter.RecordSigs.Select((sig, idx) =>
            {
                string key = $"$rs{idx}";
                p.Add(new SqliteParameter(key, sig));
                return key;
            }));
            sb.Append($"AND u.record_sig IN ({holders}) ");
        }

        if (!string.IsNullOrWhiteSpace(filter.ContainerPath))
        {
            sb.Append("AND c.relative_path = $cpath ");
            p.Add(new SqliteParameter("$cpath", filter.ContainerPath));
        }

        if (filter.OnlyQueuedForMcp)
            sb.Append("AND u.queued_for_mcp = 1 ");

        if (filter.UnitIds is { Count: > 0 })
        {
            string idHolders = string.Join(",", filter.UnitIds.Take(100).Select((id, idx) =>
            {
                string key = $"$uid{idx}";
                p.Add(new SqliteParameter(key, id));
                return key;
            }));
            sb.Append($"AND u.unit_id IN ({idHolders}) ");
        }

        if (filter.FormKeys is { Count: > 0 })
        {
            string fkHolders = string.Join(",", filter.FormKeys.Take(100).Select((fk, idx) =>
            {
                string key = $"$fk{idx}";
                p.Add(new SqliteParameter(key, fk));
                return key;
            }));
            sb.Append($"AND u.form_key IN ({fkHolders}) ");
        }
    }

    private static void AppendTargetPresencePredicate(TargetPresenceFilter presence, StringBuilder sb)
    {
        string? clause = presence switch
        {
            TargetPresenceFilter.Empty => "u.target_text = ''",
            TargetPresenceFilter.Translated => "u.target_text <> ''",
            TargetPresenceFilter.IdenticalToSource => "u.target_text <> '' AND u.target_text = u.source_text",
            TargetPresenceFilter.HasPlaceholders => "mt_regex(u.source_text, '<(?:Alias|Global|Token|mag|dur|bur|font)|\\[pagebreak\\]|%[-+#0]*\\d*(?:\\.\\d+)?[sdfox]|\\\\n', 0) = 1",
            TargetPresenceFilter.HasPendingCandidates => "EXISTS (SELECT 1 FROM ai_candidates ac WHERE ac.unit_id = u.unit_id AND ac.status = 'PENDING_REVIEW')",
            _ => null
        };
        if (clause is not null)
            sb.Append($"AND ({clause}) ");
    }

    private static void AppendColumnQuickFilters(UnitQueryFilter filter, List<SqliteParameter> p, StringBuilder sb)
    {
        int cs = filter.CaseSensitive ? 1 : 0;
        AppendColumnPredicate(filter.IdentityFilter, "(mt_contains(u.form_key, $cfId, $cs) = 1 OR mt_contains(u.edid, $cfId, $cs) = 1 OR mt_contains(u.stable_unit_key, $cfId, $cs) = 1)", "$cfId", cs, p, sb);
        AppendColumnPredicate(filter.RecordFilter, "mt_contains((u.record_sig || ':' || u.subrecord_sig), $cfRec, $cs) = 1", "$cfRec", cs, p, sb);
        AppendColumnPredicate(filter.SourceFilter, "mt_contains(u.source_text, $cfSrc, $cs) = 1", "$cfSrc", cs, p, sb);
        AppendColumnPredicate(filter.TargetFilter, "mt_contains(u.target_text, $cfTgt, $cs) = 1", "$cfTgt", cs, p, sb);
    }

    private static void AppendColumnPredicate(string? raw, string sqlTemplate, string paramName, int cs, List<SqliteParameter> p, StringBuilder sb)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return;

        p.Add(new SqliteParameter(paramName, raw.Trim()));
        sb.Append($"AND {sqlTemplate.Replace("$cs", cs.ToString())} ");
    }

    #endregion

    #region Row & Context Readers

    private List<TranslationUnitRowDto> LoadUnitRows(string fromClause, string whereClause, UnitQueryFilter filter, List<SqliteParameter> parameters)
    {
        string orderCol = filter.SortField switch
        {
            "formKey" => "u.form_key",
            "edid" => "u.edid",
            "hitlState" => "u.hitl_state",
            "diffStatus" => "u.upstream_diff_status",
            "qaSeverity" => "u.qa_severity",
            "recordSig" => "u.record_sig, u.subrecord_sig",
            "sourceText" => "u.source_text",
            "targetText" => "u.target_text",
            _ => "u.unit_id"
        };
        string dir = string.Equals(filter.SortDirection, "DESC", StringComparison.OrdinalIgnoreCase) ? "DESC" : "ASC";

        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = $"SELECT {UnitSelectColumns} {fromClause} {whereClause} ORDER BY {orderCol} {dir}, u.unit_id ASC LIMIT $lim OFFSET $off;";
        foreach (SqliteParameter param in parameters)
            cmd.Parameters.Add(new SqliteParameter(param.ParameterName, param.Value));
        cmd.Parameters.AddWithValue("$lim", Math.Clamp(filter.Limit, 1, 500));
        cmd.Parameters.AddWithValue("$off", Math.Max(0, filter.Offset));
        return ReadUnitList(cmd);
    }

    private List<TranslationUnitRowDto> LoadUnitsByIds(long branchId, IReadOnlyList<long> unitIds)
    {
        if (unitIds.Count == 0)
            return [];

        string holders = string.Join(",", unitIds.Select((_, idx) => $"$id{idx}"));
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT {UnitSelectColumns}
            FROM translation_units u
            JOIN source_containers c ON c.container_id = u.container_id
            WHERE u.branch_id = $bid AND u.unit_id IN ({holders})
            ORDER BY u.unit_id ASC;
            """;
        cmd.Parameters.AddWithValue("$bid", branchId);
        for (int i = 0; i < unitIds.Count; i++)
            cmd.Parameters.AddWithValue($"$id{i}", unitIds[i]);
        return ReadUnitList(cmd);
    }

    private Dictionary<string, int> LoadFacetCounts(long branchId, string columnName)
    {
        Dictionary<string, int> counts = new(StringComparer.Ordinal);
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = $"SELECT {columnName}, COUNT(*) FROM translation_units WHERE branch_id = $bid GROUP BY {columnName};";
        cmd.Parameters.AddWithValue("$bid", branchId);
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
            counts[r.GetString(0)] = r.GetInt32(1);
        return counts;
    }

    private int ExecuteScalarInt(string sql, List<SqliteParameter> parameters)
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (SqliteParameter param in parameters)
            cmd.Parameters.Add(new SqliteParameter(param.ParameterName, param.Value));
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    private List<TranslationUnitRowDto> ReadUnitList(SqliteCommand cmd)
    {
        List<TranslationUnitRowDto> list = [];
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(MapUnitRow(r));
        return list;
    }

    private TranslationUnitRowDto LoadSingleUnit(long branchId, long unitId)
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = $"""
            SELECT {UnitSelectColumns}
            FROM translation_units u
            JOIN source_containers c ON c.container_id = u.container_id
            WHERE u.branch_id = $bid AND u.unit_id = $uid;
            """;
        cmd.Parameters.AddWithValue("$bid", branchId);
        cmd.Parameters.AddWithValue("$uid", unitId);
        using SqliteDataReader r = cmd.ExecuteReader();
        if (!r.Read())
            throw new KeyNotFoundException($"Unit {unitId} not found in branch {branchId}.");
        return MapUnitRow(r);
    }

    private static TranslationUnitRowDto MapUnitRow(SqliteDataReader r) => new(
        r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetInt32(6),
        ParseTableKind(r.GetString(7)), ParsePexTier(r.GetString(8)), r.GetString(9), r.GetString(10),
        ParseHitlState(r.GetString(11)), ParseDiffStatus(r.GetString(12)), r.IsDBNull(13) ? null : r.GetString(13),
        Enum.Parse<QaSeverity>(r.GetString(14), true), r.GetString(15),
        r.IsDBNull(16) ? null : r.GetString(16), r.IsDBNull(17) ? null : r.GetString(17),
        r.IsDBNull(18) ? null : r.GetString(18), r.IsDBNull(19) ? null : r.GetInt32(19),
        r.GetString(20), r.GetString(21), r.GetString(22),
        r.FieldCount > 23 && !r.IsDBNull(23) ? r.GetString(23) : string.Empty,
        r.FieldCount > 24 && !r.IsDBNull(24) && r.GetInt32(24) == 1,
        r.FieldCount > 25 && !r.IsDBNull(25) ? r.GetString(25) : string.Empty,
        r.FieldCount > 26 && !r.IsDBNull(26) ? r.GetString(26) : null);

    private SpeakerProfileDto? LoadSpeakerProfile(long branchId, string? speakerFormKey)
    {
        if (string.IsNullOrEmpty(speakerFormKey)) return null;
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT edid, display_name, metadata_json FROM context_entities WHERE branch_id = $bid AND form_key = $fk AND entity_kind = 'NPC' LIMIT 1;";
        cmd.Parameters.AddWithValue("$bid", branchId);
        cmd.Parameters.AddWithValue("$fk", speakerFormKey);
        using SqliteDataReader r = cmd.ExecuteReader();
        if (!r.Read()) return null;
        string gender = r.GetString(2).Contains("FEMALE", StringComparison.OrdinalIgnoreCase) ? "FEMALE" : "MALE";
        return new SpeakerProfileDto(speakerFormKey, r.GetString(0), r.GetString(1), gender, "NordRace", "Default");
    }

    private QuestSummaryDto? LoadQuestSummary(long branchId, string? questFormKey)
    {
        if (string.IsNullOrEmpty(questFormKey)) return null;
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT edid, display_name FROM context_entities WHERE branch_id = $bid AND form_key = $fk AND entity_kind = 'QUST' LIMIT 1;";
        cmd.Parameters.AddWithValue("$bid", branchId);
        cmd.Parameters.AddWithValue("$fk", questFormKey);
        using SqliteDataReader r = cmd.ExecuteReader();
        return r.Read() ? new QuestSummaryDto(questFormKey, r.GetString(0), r.GetString(1)) : null;
    }

    private string? LoadTopicTitle(long branchId, string? dialFormKey)
    {
        if (string.IsNullOrEmpty(dialFormKey)) return null;
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT display_name FROM context_entities WHERE branch_id = $bid AND form_key = $fk AND entity_kind = 'DIAL' LIMIT 1;";
        cmd.Parameters.AddWithValue("$bid", branchId);
        cmd.Parameters.AddWithValue("$fk", dialFormKey);
        return cmd.ExecuteScalar() as string;
    }

    private List<DialogueLinePreview> LoadDialogueThread(long branchId, string? dialFormKey, long currentUnitId)
    {
        if (string.IsNullOrEmpty(dialFormKey)) return [];
        List<DialogueLinePreview> lines = [];
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = """
            SELECT u.unit_id, COALESCE(e.display_name, u.speaker_form_key, 'Speaker'), u.source_text, u.target_text
            FROM translation_units u
            LEFT JOIN context_entities e ON e.branch_id = u.branch_id AND e.form_key = u.speaker_form_key AND e.entity_kind = 'NPC'
            WHERE u.branch_id = $bid AND u.dial_form_key = $dial AND u.record_sig = 'INFO'
            ORDER BY u.unit_id ASC LIMIT 12;
            """;
        cmd.Parameters.AddWithValue("$bid", branchId);
        cmd.Parameters.AddWithValue("$dial", dialFormKey);
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
            lines.Add(new DialogueLinePreview(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt64(0) == currentUnitId));
        return lines;
    }

    private List<GlossaryTermDto> LoadMatchingGlossaryTerms(string sourceText) =>
        LoadAllGlossaryTerms().Where(t => sourceText.Contains(t.SourceTerm, StringComparison.OrdinalIgnoreCase)).ToList();

    private List<AiCandidateDto> LoadCandidatesForUnit(long unitId)
    {
        List<AiCandidateDto> list = [];
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = """
            SELECT candidate_id, unit_id, job_id, provider_kind, model_id, candidate_text, rationale_note, qa_passed, qa_issues_json, status, created_at_utc
            FROM ai_candidates WHERE unit_id = $uid ORDER BY candidate_id DESC LIMIT 10;
            """;
        cmd.Parameters.AddWithValue("$uid", unitId);
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new AiCandidateDto(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetString(4),
                r.GetString(5), r.GetString(6), r.GetInt32(7) == 1, r.GetString(8), r.GetString(9), r.GetString(10)));
        }
        return list;
    }

    private List<RevisionEntryDto> LoadRevisionsForUnit(long unitId)
    {
        List<RevisionEntryDto> list = [];
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = """
            SELECT rev_id, unit_id, actor_kind, actor_label, prev_state, new_state, prev_target_text, new_target_text, reason, created_at_utc
            FROM revision_log WHERE unit_id = $uid ORDER BY rev_id DESC LIMIT 20;
            """;
        cmd.Parameters.AddWithValue("$uid", unitId);
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new RevisionEntryDto(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetString(4),
                r.GetString(5), r.GetString(6), r.GetString(7), r.GetString(8), r.GetString(9)));
        }
        return list;
    }

    /// <summary>Returns the count of units currently queued for an external MCP agent in the given branch.</summary>
    public int GetQueuedMcpCount(string? branchSlug = null)
    {
        long branchId = ResolveBranchId(branchSlug);
        return ExecuteScalarInt(
            "SELECT COUNT(*) FROM translation_units WHERE branch_id = $bid AND queued_for_mcp = 1;",
            [new SqliteParameter("$bid", branchId)]);
    }

    /// <summary>Returns the latest <c>ai_candidates</c> summary for external MCP change detection.</summary>
    public (long MaxCandidateId, int TotalCount, string LatestJobId) GetCandidateWatermark()
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = """
            SELECT
                COALESCE(MAX(candidate_id), 0),
                COUNT(*),
                COALESCE((SELECT job_id FROM ai_candidates ORDER BY candidate_id DESC LIMIT 1), '')
            FROM ai_candidates;
            """;
        using SqliteDataReader r = cmd.ExecuteReader();
        return r.Read() ? (r.GetInt64(0), r.GetInt32(1), r.GetString(2)) : (0L, 0, string.Empty);
    }

    /// <summary>Returns the highest <c>candidate_id</c> currently stored in <c>ai_candidates</c> (for external MCP refresh detection).</summary>
    public long GetMaxCandidateId()
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        cmd.CommandText = "SELECT COALESCE(MAX(candidate_id), 0) FROM ai_candidates;";
        return Convert.ToInt64(cmd.ExecuteScalar() ?? 0L);
    }

    /// <summary>
    /// Resolves a branch slug to its primary key, defaulting to the primary branch when omitted.
    /// </summary>
    public string ResolveBranchSlug(string? branchSlug)
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        if (string.IsNullOrWhiteSpace(branchSlug))
        {
            cmd.CommandText = "SELECT branch_slug FROM project_branches ORDER BY is_primary DESC, branch_id ASC LIMIT 1;";
            object? primary = cmd.ExecuteScalar();
            return primary is null ? throw new KeyNotFoundException("No branches found in project.") : Convert.ToString(primary)!;
        }

        cmd.CommandText = "SELECT branch_slug FROM project_branches WHERE branch_slug = $slug;";
        cmd.Parameters.AddWithValue("$slug", branchSlug.Trim());
        object? val = cmd.ExecuteScalar();
        return val is null ? throw new KeyNotFoundException($"Branch not found: {branchSlug}") : Convert.ToString(val)!;
    }

    private long ResolveBranchId(string? branchSlug)
    {
        using SqliteCommand cmd = _conn.CreateCommand();
        if (string.IsNullOrWhiteSpace(branchSlug))
        {
            cmd.CommandText = "SELECT branch_id FROM project_branches ORDER BY is_primary DESC, branch_id ASC LIMIT 1;";
            object? primary = cmd.ExecuteScalar();
            return primary is null ? throw new KeyNotFoundException("No branches found in project.") : Convert.ToInt64(primary);
        }

        cmd.CommandText = "SELECT branch_id FROM project_branches WHERE branch_slug = $slug;";
        cmd.Parameters.AddWithValue("$slug", branchSlug.Trim());
        object? val = cmd.ExecuteScalar();
        return val is null ? throw new KeyNotFoundException($"Branch not found: {branchSlug}") : Convert.ToInt64(val);
    }

    #endregion
}
