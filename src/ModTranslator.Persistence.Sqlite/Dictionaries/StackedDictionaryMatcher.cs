using System.Diagnostics;
using Microsoft.Data.Sqlite;
using ModTranslator.Domain.Dictionaries;
using ModTranslator.Domain.Models;

namespace ModTranslator.Persistence.Sqlite.Dictionaries;

/// <summary>
/// Read-only in-memory hash and N5 term-stat snapshot over an ordered stack of active <c>.locdict</c> databases.
/// Keeps 100k-unit cascade runs strictly sub-second with zero per-row SQLite I/O round-trips.
/// </summary>
public sealed class StackedDictionarySnapshot
{
    #region Internal Cached Records

    internal sealed record CachedEntry(
        string DictId,
        int StackRank,
        DictionaryTierKind TierKind,
        SemanticDomain Domain,
        string SourceText,
        string TargetText,
        int OccurrenceCount,
        double QualityWeight);

    internal sealed record CachedTermStat(
        string DictId,
        int StackRank,
        DictionaryTierKind TierKind,
        SemanticDomain Domain,
        int NgramLen,
        string SourceTermNorm,
        string SourceTermDisplay,
        string TargetTerm,
        int SupportCount,
        double StabilityRatio,
        double ShannonEntropy);

    #endregion

    #region In-Memory Hash Indices

    internal Dictionary<string, List<CachedEntry>> ByIdentity { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal Dictionary<(SemanticDomain Domain, string SourceHash), List<CachedEntry>> ByDomainHash { get; } = new();
    internal Dictionary<string, List<CachedEntry>> ByGlobalHash { get; } = new(StringComparer.Ordinal);
    internal Dictionary<(SemanticDomain Domain, string StructuralHash), List<CachedEntry>> ByDomainStructural { get; } = new();
    internal Dictionary<string, List<CachedEntry>> ByGlobalStructural { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, List<CachedTermStat>> TermStatsByPhrase { get; } = new(StringComparer.Ordinal);

    public int LoadedDictionaryCount { get; private set; }
    public int LoadedEntryCount { get; private set; }
    public int LoadedTermStatCount { get; private set; }

    /// <summary>Materializes all enabled <c>.locdict</c> files in priority order into RAM once per batch/session.</summary>
    public static StackedDictionarySnapshot Build(IReadOnlyList<ActiveDictionaryRef> activeDicts)
    {
        StackedDictionarySnapshot snap = new();
        List<ActiveDictionaryRef> ordered = activeDicts
            .Where(d => d.Enabled && !string.IsNullOrWhiteSpace(d.FilePath) && File.Exists(d.FilePath))
            .OrderBy(d => d.Priority)
            .ToList();

        for (int rank = 0; rank < ordered.Count; rank++)
        {
            ActiveDictionaryRef item = ordered[rank];
            using LocDictStore store = LocDictStore.OpenReadOnly(item.FilePath);
            DictionaryMetadataDto meta = store.GetMetadata();
            snap.LoadEntriesFromStore(store, meta.DictId, rank, meta.TierKind);
            snap.LoadTermStatsFromStore(store, meta.DictId, rank, meta.TierKind);
            snap.LoadedDictionaryCount++;
        }

        return snap;
    }

    private void LoadEntriesFromStore(LocDictStore store, string dictId, int rank, DictionaryTierKind tier)
    {
        using SqliteCommand cmd = store.Connection.CreateCommand();
        cmd.CommandText = """
            SELECT form_key, record_sig, subrecord_sig, semantic_domain, source_text, source_norm_hash, structural_hash, target_text, occurrence_count, quality_weight
            FROM dict_entries;
            """;
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
        {
            string formKey = r.GetString(0);
            string recSig = r.GetString(1);
            string subSig = r.GetString(2);
            SemanticDomain domain = SemanticDomainMapper.ParseDbValue(r.GetString(3));
            string srcText = r.GetString(4);
            string srcHash = r.GetString(5);
            string structHash = r.GetString(6);
            string dstText = r.GetString(7);
            int occ = r.GetInt32(8);
            double qw = r.GetDouble(9);

            CachedEntry entry = new(dictId, rank, tier, domain, srcText, dstText, occ, qw);
            LoadedEntryCount++;

            if (!string.IsNullOrEmpty(formKey))
            {
                string idKey = BuildIdentityKey(formKey, recSig, subSig, srcHash);
                AddToMap(ByIdentity, idKey, entry);
            }

            AddToMap(ByDomainHash, (domain, srcHash), entry);
            AddToMap(ByGlobalHash, srcHash, entry);

            if (!string.IsNullOrEmpty(structHash))
            {
                AddToMap(ByDomainStructural, (domain, structHash), entry);
                AddToMap(ByGlobalStructural, structHash, entry);
            }
        }
    }

    private void LoadTermStatsFromStore(LocDictStore store, string dictId, int rank, DictionaryTierKind tier)
    {
        using SqliteCommand cmd = store.Connection.CreateCommand();
        cmd.CommandText = """
            SELECT semantic_domain, ngram_len, source_term_norm, source_term_display, target_term, support_count, stability_ratio, shannon_entropy
            FROM dict_term_stats;
            """;
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
        {
            CachedTermStat stat = new(
                dictId,
                rank,
                tier,
                SemanticDomainMapper.ParseDbValue(r.GetString(0)),
                r.GetInt32(1),
                r.GetString(2),
                r.GetString(3),
                r.GetString(4),
                r.GetInt32(5),
                r.GetDouble(6),
                r.GetDouble(7));

            AddToMap(TermStatsByPhrase, stat.SourceTermNorm, stat);
            LoadedTermStatCount++;
        }
    }

    internal static string BuildIdentityKey(string formKey, string recSig, string subSig, string srcHash) =>
        $"{formKey}|{recSig}|{subSig}|{srcHash}";

    private static void AddToMap<TKey, TVal>(Dictionary<TKey, List<TVal>> map, TKey key, TVal val) where TKey : notnull
    {
        if (!map.TryGetValue(key, out List<TVal>? list))
        {
            list = [];
            map[key] = list;
        }

        list.Add(val);
    }

    #endregion
}

/// <summary>
/// Deterministic N1–N5 stacked dictionary cascade evaluator with calibrated confidence/entropy scoring,
/// strict N4 numeric/tag guardrails, N5 non-overwrite grammatical guard, and N5→N6 LLM term extraction.
/// </summary>
public sealed class StackedDictionaryMatcher
{
    private readonly StackedDictionarySnapshot _snapshot;

    public StackedDictionaryMatcher(StackedDictionarySnapshot snapshot)
    {
        _snapshot = snapshot;
    }

    #region Single-Unit Evaluation (N1–N5)

    /// <summary>Evaluates a single translation unit across N1–N5 in memory using the active rigor configuration.</summary>
    public CascadeMatchResult EvaluateUnit(
        long unitId,
        string formKey,
        string recordSig,
        string subrecordSig,
        string sourceText,
        DictionaryRigorConfig rigor)
    {
        SemanticDomain domain = SemanticDomainMapper.Classify(recordSig, subrecordSig);
        IReadOnlyList<SubSegmentTermHint> n5Hints = ExtractSubSegmentHints(sourceText, domain);
        string srcNorm = StructuralNormalizer.NormalizeText(sourceText);
        if (string.IsNullOrEmpty(srcNorm))
            return EmptyResult(unitId, domain, n5Hints);

        string srcHash = StructuralNormalizer.ComputeSha256Hex(srcNorm);

        // N1: Exact Identity (FormKey + Rec:Sub + SourceNormHash)
        if (!string.IsNullOrEmpty(formKey) &&
            _snapshot.ByIdentity.TryGetValue(StackedDictionarySnapshot.BuildIdentityKey(formKey, recordSig, subrecordSig, srcHash), out var n1List))
        {
            return ScoreDirectBucket(unitId, CascadeMatchLevel.N1ExactIdentity, domain, n1List, baseLow: 99.0, baseSpan: 1.0, rigor, n5Hints);
        }

        // N2: Exact Text + Same Semantic Domain
        if (_snapshot.ByDomainHash.TryGetValue((domain, srcHash), out var n2List))
            return ScoreDirectBucket(unitId, CascadeMatchLevel.N2ExactDomain, domain, n2List, baseLow: 92.0, baseSpan: 5.0, rigor, n5Hints);

        // N3: Exact Text Global (other domain)
        if (_snapshot.ByGlobalHash.TryGetValue(srcHash, out var n3List))
            return ScoreDirectBucket(unitId, CascadeMatchLevel.N3ExactGlobal, domain, n3List, baseLow: 82.0, baseSpan: 8.0, rigor, n5Hints);

        // N4: Structural / Parametric (sign + tag preserving, strict 1:1 positional parity)
        CascadeMatchResult? n4 = TryEvaluateN4(unitId, domain, sourceText, rigor, n5Hints);
        if (n4 is not null)
            return n4;

        // N5: Sub-segment / word-by-word hints ONLY (NEVER auto-fills target text due to grammatical agreement)
        if (n5Hints.Count > 0)
        {
            double avgConf = Math.Round(Math.Clamp(n5Hints.Average(h => h.ConfidencePct) * 0.75, 45.0, 75.0), 1);
            double avgStab = Math.Round(n5Hints.Average(h => h.StabilityRatio), 4);
            double avgEnt = Math.Round(n5Hints.Average(h => h.ShannonEntropy), 4);
            return new CascadeMatchResult(
                unitId,
                CascadeMatchLevel.N5SubSegment,
                ProposedTargetText: null,
                avgConf,
                avgStab,
                avgEnt,
                EligibleForAutoFill: false,
                BlockedReason: "N5_HINT_ONLY_GRAMMAR_GUARD",
                n5Hints[0].SourceDictId,
                domain,
                n5Hints);
        }

        return EmptyResult(unitId, domain, n5Hints);
    }

    #endregion

    #region Batch Branch Application & N6 Term Extraction

    /// <summary>
    /// Runs the N1–N5 cascade across untranslated units in a <see cref="LocProjStore"/> branch using the in-memory snapshot.
    /// Strictly respects <c>HITL_GUARD</c>: never mutates <c>HUMAN_EDITED</c>, <c>APPROVED</c>, <c>LOCKED</c>, or Tier-3 PEX rows.
    /// </summary>
    public CascadeApplySummary ApplyCascadeToBranch(
        LocProjStore locProj,
        string branchSlug,
        DictionaryRigorConfig rigor,
        bool dryRun = false)
    {
        Stopwatch sw = Stopwatch.StartNew();
        UnitPageResult page = locProj.QueryUnitsPage(new UnitQueryFilter(branchSlug, 0, 500_000));

        int evaluated = 0, autoFilled = 0, n1 = 0, n2 = 0, n3 = 0, n4 = 0, n4Degraded = 0, n5Hinted = 0, skippedProtected = 0;
        List<(long UnitId, string TargetText, string Reason)> toApply = [];

        foreach (TranslationUnitRowDto row in page.Rows)
        {
            if (row.HitlState is HitlState.HumanEdited or HitlState.Approved or HitlState.Locked ||
                row.PexSafetyTier == PexSafetyTier.Tier3StructuralLocked ||
                row.DiffStatus == UpstreamDiffStatus.Removed)
            {
                skippedProtected++;
                continue;
            }

            evaluated++;
            CascadeMatchResult res = EvaluateUnit(row.UnitId, row.FormKey, row.RecordSig, row.SubrecordSig, row.SourceText, rigor);
            if (res.SubSegmentHints.Count > 0) n5Hinted++;

            if (res.Level == CascadeMatchLevel.N4Structural && !res.EligibleForAutoFill && res.BlockedReason is not null)
                n4Degraded++;

            if (!res.EligibleForAutoFill || string.IsNullOrWhiteSpace(res.ProposedTargetText))
                continue;

            switch (res.Level)
            {
                case CascadeMatchLevel.N1ExactIdentity: n1++; break;
                case CascadeMatchLevel.N2ExactDomain: n2++; break;
                case CascadeMatchLevel.N3ExactGlobal: n3++; break;
                case CascadeMatchLevel.N4Structural: n4++; break;
            }

            toApply.Add((row.UnitId, res.ProposedTargetText, $"{res.Level} ({res.ConfidencePct:F1}%, {res.SourceDictId})"));
        }

        if (!dryRun && toApply.Count > 0)
            autoFilled = locProj.ApplyDictionarySuggestionsBatch(toApply);
        else
            autoFilled = toApply.Count;

        sw.Stop();
        return new CascadeApplySummary(evaluated, autoFilled, n1, n2, n3, n4, n4Degraded, n5Hinted, skippedProtected, sw.ElapsedMilliseconds);
    }

    /// <summary>
    /// Extracts high-confidence canonical terminology across an AI/MCP batch for N6 prompt injection.
    /// </summary>
    public IReadOnlyList<SubSegmentTermHint> ExtractCanonicalTermsForBatch(
        IEnumerable<(string RecordSig, string SubrecordSig, string SourceText)> units,
        int maxTerms = 40)
    {
        Dictionary<string, SubSegmentTermHint> bestBySource = new(StringComparer.OrdinalIgnoreCase);

        foreach ((string recSig, string subSig, string sourceText) in units)
        {
            SemanticDomain domain = SemanticDomainMapper.Classify(recSig, subSig);
            foreach (SubSegmentTermHint hint in ExtractSubSegmentHints(sourceText, domain))
            {
                if (hint.StabilityRatio < 0.75 || hint.ConfidencePct < 78.0)
                    continue;

                if (!bestBySource.TryGetValue(hint.SourceTerm, out SubSegmentTermHint? existing) ||
                    hint.ConfidencePct > existing.ConfidencePct ||
                    (Math.Abs(hint.ConfidencePct - existing.ConfidencePct) < 0.01 && hint.SupportCount > existing.SupportCount))
                {
                    bestBySource[hint.SourceTerm] = hint;
                }
            }
        }

        return bestBySource.Values
            .OrderByDescending(h => h.NgramLength)
            .ThenByDescending(h => h.ConfidencePct)
            .ThenByDescending(h => h.SupportCount)
            .Take(Math.Clamp(maxTerms, 1, 100))
            .ToList();
    }

    /// <summary>Greedy longest-match (5→1 gram) N5 decomposition against pre-aggregated <c>dict_term_stats</c>.</summary>
    public IReadOnlyList<SubSegmentTermHint> ExtractSubSegmentHints(string sourceText, SemanticDomain preferredDomain)
    {
        List<string> tokens = StructuralNormalizer.TokenizeWords(sourceText);
        if (tokens.Count == 0 || _snapshot.TermStatsByPhrase.Count == 0)
            return [];

        List<SubSegmentTermHint> hints = [];
        HashSet<string> seenNorms = new(StringComparer.OrdinalIgnoreCase);
        int i = 0;
        while (i < tokens.Count)
        {
            int maxLen = Math.Min(5, tokens.Count - i);
            SubSegmentTermHint? matched = null;
            int consumed = 1;

            for (int len = maxLen; len >= 1; len--)
            {
                string phrase = string.Join(' ', tokens.GetRange(i, len));
                if (len == 1 && StructuralNormalizer.IsIsolatedStopword(phrase))
                    continue;

                if (_snapshot.TermStatsByPhrase.TryGetValue(phrase, out var stats))
                {
                    StackedDictionarySnapshot.CachedTermStat best = PickBestTermStat(stats, preferredDomain);
                    double rawScore = (best.Domain == preferredDomain ? 94.0 : 88.0) * (0.65 + 0.35 * best.StabilityRatio) - (4.0 * best.ShannonEntropy);
                    double conf = Math.Round(Math.Clamp(rawScore, 45.0, 99.0), 1);
                    matched = new SubSegmentTermHint(
                        best.SourceTermDisplay,
                        best.TargetTerm,
                        best.Domain,
                        best.NgramLen,
                        conf,
                        best.StabilityRatio,
                        best.ShannonEntropy,
                        best.SupportCount,
                        best.DictId);
                    consumed = len;
                    break;
                }
            }

            if (matched is not null && seenNorms.Add(matched.SourceTerm))
                hints.Add(matched);

            i += consumed;
        }

        return hints;
    }

    #endregion

    #region Scoring & N4 Helpers

    private CascadeMatchResult? TryEvaluateN4(
        long unitId,
        SemanticDomain domain,
        string sourceText,
        DictionaryRigorConfig rigor,
        IReadOnlyList<SubSegmentTermHint> n5Hints)
    {
        StructuralSkeletonResult skel = StructuralNormalizer.BuildStructuralSkeleton(sourceText);
        if (skel.Slots.Count == 0 || string.IsNullOrEmpty(skel.SkeletonHash))
            return null;

        List<StackedDictionarySnapshot.CachedEntry>? bucket = null;
        double domainBonus = 0.0;
        if (_snapshot.ByDomainStructural.TryGetValue((domain, skel.SkeletonHash), out var domBucket))
        {
            bucket = domBucket;
            domainBonus = 2.0;
        }
        else if (_snapshot.ByGlobalStructural.TryGetValue(skel.SkeletonHash, out var globBucket))
        {
            bucket = globBucket;
        }

        if (bucket is null || bucket.Count == 0)
            return null;

        (StackedDictionarySnapshot.CachedEntry winner, double stability, double entropy) = SelectConsensusWinner(bucket);
        bool reinjected = StructuralNormalizer.TryReinjectNumbers(sourceText, winner.SourceText, winner.TargetText, out string rendered, out string? blocked);
        double rawConf = (76.0 + domainBonus + (10.0 * stability)) * (0.65 + 0.35 * stability) - (4.0 * entropy) + TierBonus(winner.TierKind);
        double conf = Math.Round(Math.Clamp(rawConf, 50.0, 88.0), 1);

        if (!reinjected)
        {
            return new CascadeMatchResult(
                unitId,
                CascadeMatchLevel.N4Structural,
                ProposedTargetText: winner.TargetText,
                Math.Min(conf, 72.0),
                stability,
                entropy,
                EligibleForAutoFill: false,
                BlockedReason: blocked ?? "N4_GUARD_BLOCKED",
                winner.DictId,
                domain,
                n5Hints);
        }

        bool canAuto = rigor.AllowN4AutoFill && conf >= rigor.MinAutoFillConfidence;
        return new CascadeMatchResult(
            unitId,
            CascadeMatchLevel.N4Structural,
            rendered,
            conf,
            stability,
            entropy,
            canAuto,
            canAuto ? null : "BELOW_RIGOR_THRESHOLD",
            winner.DictId,
            domain,
            n5Hints);
    }

    private static CascadeMatchResult ScoreDirectBucket(
        long unitId,
        CascadeMatchLevel level,
        SemanticDomain domain,
        List<StackedDictionarySnapshot.CachedEntry> bucket,
        double baseLow,
        double baseSpan,
        DictionaryRigorConfig rigor,
        IReadOnlyList<SubSegmentTermHint> n5Hints)
    {
        (StackedDictionarySnapshot.CachedEntry winner, double stability, double entropy) = SelectConsensusWinner(bucket);
        double score = level == CascadeMatchLevel.N1ExactIdentity
            ? Math.Clamp(99.0 + (stability >= 0.99 ? 1.0 : 0.0) - (2.0 * entropy), 95.0, 100.0)
            : Math.Clamp((baseLow + baseSpan * stability) * (0.65 + 0.35 * stability) - (4.0 * entropy) + TierBonus(winner.TierKind), 0.0, 98.5);

        double conf = Math.Round(score, 1);
        bool canAuto = conf >= rigor.MinAutoFillConfidence;
        return new CascadeMatchResult(
            unitId,
            level,
            winner.TargetText,
            conf,
            stability,
            entropy,
            canAuto,
            canAuto ? null : "BELOW_RIGOR_THRESHOLD",
            winner.DictId,
            domain,
            n5Hints);
    }

    private static (StackedDictionarySnapshot.CachedEntry Winner, double Stability, double Entropy) SelectConsensusWinner(
        List<StackedDictionarySnapshot.CachedEntry> bucket)
    {
        Dictionary<string, int> countsByTarget = new(StringComparer.Ordinal);
        int total = 0;
        foreach (var e in bucket)
        {
            int w = Math.Max(1, e.OccurrenceCount);
            countsByTarget[e.TargetText] = countsByTarget.GetValueOrDefault(e.TargetText) + w;
            total += w;
        }

        double entropy = 0.0;
        foreach (int c in countsByTarget.Values)
        {
            double p = (double)c / total;
            if (p > 0) entropy -= p * Math.Log2(p);
        }

        StackedDictionarySnapshot.CachedEntry winner = bucket
            .OrderBy(e => e.StackRank)
            .ThenByDescending(e => countsByTarget[e.TargetText])
            .ThenByDescending(e => e.QualityWeight)
            .First();

        double stability = Math.Round((double)countsByTarget[winner.TargetText] / total, 4);
        return (winner, stability, Math.Round(entropy, 4));
    }

    private static StackedDictionarySnapshot.CachedTermStat PickBestTermStat(
        List<StackedDictionarySnapshot.CachedTermStat> stats,
        SemanticDomain preferredDomain) =>
        stats
            .OrderByDescending(s => s.Domain == preferredDomain)
            .ThenBy(s => s.StackRank)
            .ThenByDescending(s => s.StabilityRatio)
            .ThenByDescending(s => s.SupportCount)
            .First();

    private static double TierBonus(DictionaryTierKind tier) => tier switch
    {
        DictionaryTierKind.Personal => 1.5,
        DictionaryTierKind.Community => 0.75,
        DictionaryTierKind.OfficialBase => 0.5,
        _ => 0.0
    };

    private static CascadeMatchResult EmptyResult(long unitId, SemanticDomain domain, IReadOnlyList<SubSegmentTermHint> hints) =>
        new(unitId, CascadeMatchLevel.None, null, 0.0, 0.0, 0.0, false, null, null, domain, hints);

    #endregion
}
