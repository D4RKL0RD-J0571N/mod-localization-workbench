using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ModTranslator.Domain.Dictionaries;

/// <summary>One numeric magnitude captured outside Bethesda engine tags with its exact leading sign.</summary>
public sealed record CapturedNumberSlot(int Index, string Sign, string Digits, int CharIndex, int Length);

/// <summary>Indexed structural skeleton preserving signs and Bethesda engine tags literally for N4 matching.</summary>
public sealed record StructuralSkeletonResult(
    string Skeleton,
    string SkeletonHash,
    IReadOnlyList<CapturedNumberSlot> Slots,
    IReadOnlyList<string> EngineTags);

/// <summary>
/// Deterministic normalization, N4 sign/tag-preserving skeleton builder, and bounded N5 high-signal tokenizer.
/// </summary>
public static partial class StructuralNormalizer
{
    #region Patterns & Stopwords

    private static readonly Regex EngineTagRegex = BuildEngineTagRegex();
    private static readonly Regex NumberRegex = BuildNumberRegex();
    private static readonly Regex WordTokenRegex = BuildWordTokenRegex();

    private static readonly HashSet<string> IsolatedStopwords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "of", "a", "an", "to", "in", "and", "for", "with", "on", "at", "by",
        "from", "or", "as", "is", "be", "are", "was", "were", "this", "that", "it",
        "my", "your", "his", "her", "its", "our", "their", "no", "not", "all", "new",
        "old", "one", "two", "up", "out", "into", "over", "under", "you", "me", "i"
    };

    [GeneratedRegex(@"<(?:Alias|Global|Token)[^>]*>|<(?:mag|dur|bur|font[^>]*)>|\[pagebreak\]|\{\d+(?::[^}\r\n]+)?\}|%[-+#0]*\d*(?:\.\d+)?[sdfox]|\\n", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BuildEngineTagRegex();

    [GeneratedRegex(@"(?<![A-Za-z0-9_])([+-]?)(\d+(?:[.,]\d+)?)(?![A-Za-z0-9_])", RegexOptions.CultureInvariant)]
    private static partial Regex BuildNumberRegex();

    [GeneratedRegex(@"[A-Za-zÀ-ÖØ-öø-ÿ']{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex BuildWordTokenRegex();

    #endregion

    #region Text Normalization & Hashing

    /// <summary>Normalizes whitespace and case deterministically for O(1) dictionary hash lookups.</summary>
    public static string NormalizeText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        StringBuilder sb = new(text.Length);
        bool prevSpace = false;
        foreach (char ch in text.Trim())
        {
            if (ch == '\r') continue;
            if (ch is ' ' or '\t')
            {
                if (!prevSpace)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
            }
            else
            {
                sb.Append(char.ToLowerInvariant(ch));
                prevSpace = false;
            }
        }

        return sb.ToString();
    }

    /// <summary>Computes a lowercase SHA-256 hex digest over UTF-8 bytes.</summary>
    public static string ComputeSha256Hex(string input)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    #endregion

    #region N4 Sign & Tag-Preserving Skeleton

    /// <summary>
    /// Builds an indexed structural skeleton preserving <c>+</c>/<c>-</c> signs and Bethesda tags verbatim,
    /// replacing only standalone numeric magnitudes with <c>{N0}</c>, <c>{N1}</c>, etc.
    /// </summary>
    public static StructuralSkeletonResult BuildStructuralSkeleton(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return new StructuralSkeletonResult(string.Empty, string.Empty, [], []);

        List<CapturedNumberSlot> slots = [];
        List<string> tags = [];
        StringBuilder sb = new(text.Length + 16);

        int cursor = 0;
        foreach (Match tag in EngineTagRegex.Matches(text))
        {
            AppendNormalizedSegment(text[cursor..tag.Index], cursor, sb, slots);
            tags.Add(tag.Value);
            sb.Append(tag.Value);
            cursor = tag.Index + tag.Length;
        }

        if (cursor < text.Length)
            AppendNormalizedSegment(text[cursor..], cursor, sb, slots);

        string skeleton = CollapseSpacesPreservingTags(sb.ToString());
        string hash = slots.Count > 0 ? ComputeSha256Hex(skeleton) : string.Empty;
        return new StructuralSkeletonResult(skeleton, hash, slots, tags);
    }

    /// <summary>
    /// Safely re-injects numeric magnitudes from <paramref name="querySource"/> into <paramref name="dictTarget"/>
    /// ONLY when skeleton, sign parity, engine tag parity, and 1:1 positional slot alignment all match.
    /// </summary>
    public static bool TryReinjectNumbers(
        string querySource,
        string dictSource,
        string dictTarget,
        out string renderedTarget,
        out string? blockedReason)
    {
        renderedTarget = string.Empty;
        blockedReason = null;

        StructuralSkeletonResult qSkel = BuildStructuralSkeleton(querySource);
        StructuralSkeletonResult dSkel = BuildStructuralSkeleton(dictSource);
        if (qSkel.Slots.Count == 0 || qSkel.Skeleton != dSkel.Skeleton)
        {
            blockedReason = "N4_SKELETON_MISMATCH";
            return false;
        }

        StructuralSkeletonResult tSkel = BuildStructuralSkeleton(dictTarget);
        if (!HaveMatchingEngineTags(qSkel.EngineTags, tSkel.EngineTags))
        {
            blockedReason = "N4_TAG_PARITY_MISMATCH";
            return false;
        }

        if (tSkel.Slots.Count != dSkel.Slots.Count)
        {
            blockedReason = "N4_SLOT_COUNT_MISMATCH";
            return false;
        }

        for (int i = 0; i < dSkel.Slots.Count; i++)
        {
            if (!string.Equals(tSkel.Slots[i].Digits, dSkel.Slots[i].Digits, StringComparison.Ordinal) ||
                !string.Equals(tSkel.Slots[i].Sign, dSkel.Slots[i].Sign, StringComparison.Ordinal))
            {
                blockedReason = "N4_REORDERED_OR_SIGN_DRIFT";
                return false;
            }
        }

        renderedTarget = ReplaceTargetSlotsInPlace(dictTarget, tSkel.Slots, qSkel.Slots);
        return true;
    }

    private static void AppendNormalizedSegment(
        string segment,
        int baseOffset,
        StringBuilder sb,
        List<CapturedNumberSlot> slots)
    {
        int pos = 0;
        foreach (Match num in NumberRegex.Matches(segment))
        {
            sb.Append(segment[pos..num.Index].ToLowerInvariant());
            string sign = num.Groups[1].Value;
            string digits = num.Groups[2].Value;
            int idx = slots.Count;
            slots.Add(new CapturedNumberSlot(idx, sign, digits, baseOffset + num.Index, num.Length));
            sb.Append(sign).Append("{N").Append(idx).Append('}');
            pos = num.Index + num.Length;
        }

        if (pos < segment.Length)
            sb.Append(segment[pos..].ToLowerInvariant());
    }

    private static string ReplaceTargetSlotsInPlace(
        string target,
        IReadOnlyList<CapturedNumberSlot> targetSlots,
        IReadOnlyList<CapturedNumberSlot> querySlots)
    {
        StringBuilder sb = new(target.Length + 8);
        int cursor = 0;
        for (int i = 0; i < targetSlots.Count; i++)
        {
            CapturedNumberSlot dst = targetSlots[i];
            CapturedNumberSlot src = querySlots[i];
            sb.Append(target, cursor, dst.CharIndex - cursor);
            sb.Append(src.Sign).Append(src.Digits);
            cursor = dst.CharIndex + dst.Length;
        }

        sb.Append(target, cursor, target.Length - cursor);
        return sb.ToString();
    }

    private static bool HaveMatchingEngineTags(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        if (a.Count != b.Count)
            return false;

        Dictionary<string, int> counts = new(StringComparer.OrdinalIgnoreCase);
        foreach (string t in a) counts[t] = counts.GetValueOrDefault(t) + 1;
        foreach (string t in b)
        {
            if (!counts.TryGetValue(t, out int remaining) || remaining <= 0)
                return false;
            counts[t] = remaining - 1;
        }

        return true;
    }

    private static string CollapseSpacesPreservingTags(string input)
    {
        StringBuilder sb = new(input.Length);
        bool prevSpace = false;
        foreach (char ch in input.Trim())
        {
            if (ch == '\r') continue;
            if (ch is ' ' or '\t')
            {
                if (!prevSpace) { sb.Append(' '); prevSpace = true; }
            }
            else
            {
                sb.Append(ch);
                prevSpace = false;
            }
        }

        return sb.ToString();
    }

    #endregion

    #region Bounded N5 & Trigram Eligibility Guardrails

    /// <summary>
    /// Returns <c>true</c> only for short entries (&lt;= 256 chars, excluding <c>BOOK:DESC</c>/<c>BOOK:CNAM</c>)
    /// eligible for <c>dict_entries_trigram_fts</c>.
    /// </summary>
    public static bool ShouldIndexForTrigram(string recordSig, string subrecordSig, string sourceText)
    {
        if (string.IsNullOrWhiteSpace(sourceText) || sourceText.Length > 256)
            return false;

        return !(string.Equals(recordSig, "BOOK", StringComparison.OrdinalIgnoreCase) &&
                 (string.Equals(subrecordSig, "DESC", StringComparison.OrdinalIgnoreCase) ||
                  string.Equals(subrecordSig, "CNAM", StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// Returns <c>true</c> only for short, high-signal terminological entries eligible for <c>dict_term_stats</c> (N5):
    /// <c>ITEMS</c>, <c>NAMES_ACTORS</c>, <c>PLACES</c>, <c>MAGIC_PERKS</c>, and short <c>UI_SCRIPTS</c> (&lt;= 6 words).
    /// Excludes prose (<c>DIALOGUE_QUESTS</c>, <c>BOOK:DESC</c>) and engine-tagged markup.
    /// </summary>
    public static bool ShouldIndexForTermStats(
        SemanticDomain domain,
        string recordSig,
        string subrecordSig,
        string sourceText,
        out IReadOnlyList<string> wordTokens)
    {
        wordTokens = [];
        if (domain is SemanticDomain.DialogueQuests or SemanticDomain.General)
            return false;

        if (string.Equals(recordSig, "BOOK", StringComparison.OrdinalIgnoreCase) &&
            (string.Equals(subrecordSig, "DESC", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(subrecordSig, "CNAM", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(sourceText) || sourceText.Length > 80 || EngineTagRegex.IsMatch(sourceText))
            return false;

        List<string> tokens = TokenizeWords(sourceText);
        if (tokens.Count is 0 or > 6)
            return false;

        wordTokens = tokens;
        return true;
    }

    /// <summary>Extracts lowercase word tokens for N5 longest-match scanning.</summary>
    public static List<string> TokenizeWords(string text)
    {
        List<string> tokens = [];
        foreach (Match m in WordTokenRegex.Matches(text))
            tokens.Add(m.Value.ToLowerInvariant());
        return tokens;
    }

    /// <summary>Returns <c>true</c> when a 1-gram token is an isolated common English stopword.</summary>
    public static bool IsIsolatedStopword(string token) => IsolatedStopwords.Contains(token);

    #endregion
}
