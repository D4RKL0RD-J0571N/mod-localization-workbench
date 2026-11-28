using System.Buffers;
using System.Text;
using System.Text.RegularExpressions;
using ModTranslator.Domain.Models;

namespace ModTranslator.Domain.Qa;

/// <summary>
/// Deterministic quality-assurance linter enforcing Bethesda tag parity, byte caps,
/// codepage compatibility, PEX safety tiers, glossary DNT terms, and subtitle pacing.
/// </summary>
public sealed partial class DeterministicQaLinter
{
    #region Constants & Regex

    private const int MaxEspSubrecordBytes = 65520;
    private const int MaxPexUtf8Bytes = 36863;
    private const double MaxRecommendedCps = 22.0;

    private static readonly Encoding Windows1252;

    static DeterministicQaLinter()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Windows1252 = Encoding.GetEncoding(1252, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    }

    /// <summary>
    /// Compiled pattern matching protected Bethesda engine placeholders and formatting tokens.
    /// </summary>
    [GeneratedRegex(@"<(?:Alias|Global|Token)[^>]*>|<(?:mag|dur|bur|font[^>]*)>|\[pagebreak\]|\{\d+(?::[^}\r\n]+)?\}|%[-+#0]*\d*(?:\.\d+)?[sdfox]|\\n", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    public static partial Regex EngineTokenRegex();

    #endregion

    #region Public Linter API

    /// <summary>
    /// Evaluates all deterministic QA rules against a unit's source and target text.
    /// </summary>
    public IReadOnlyList<QaIssue> Validate(
        string recordSig,
        string subrecordSig,
        StringTableKind tableKind,
        PexSafetyTier pexTier,
        string sourceText,
        string targetText,
        int? fuzDurationMs,
        IReadOnlyList<GlossaryTermDto>? glossaryTerms = null)
    {
        List<QaIssue> issues = [];

        if (pexTier == PexSafetyTier.Tier3StructuralLocked && !string.IsNullOrEmpty(targetText) && targetText != sourceText)
        {
            issues.Add(new QaIssue("QA_PEX_TIER_GUARD", QaSeverity.Error, "Structural PEX literal is locked and cannot be modified."));
        }

        if (string.IsNullOrEmpty(targetText))
            return issues;

        CheckTagParity(sourceText, targetText, issues);
        CheckNonNullGuard(recordSig, subrecordSig, sourceText, targetText, issues);
        CheckByteLimits(tableKind, targetText, issues);
        CheckCodepageCompatibility(tableKind, targetText, issues);
        CheckGlossaryTerms(sourceText, targetText, glossaryTerms, issues);
        CheckSubtitlePacing(recordSig, subrecordSig, sourceText, targetText, fuzDurationMs, issues);

        return issues;
    }

    /// <summary>
    /// Computes the highest severity across a list of QA issues.
    /// </summary>
    public static QaSeverity GetMaxSeverity(IReadOnlyList<QaIssue> issues)
    {
        QaSeverity max = QaSeverity.Ok;
        foreach (QaIssue issue in issues)
        {
            if (issue.Severity > max)
                max = issue.Severity;
        }

        return max;
    }

    #endregion

    #region Individual Rule Helpers

    private static void CheckTagParity(string sourceText, string targetText, List<QaIssue> issues)
    {
        Dictionary<string, int> sourceCounts = CountTokens(sourceText);
        Dictionary<string, int> targetCounts = CountTokens(targetText);

        foreach ((string token, int count) in sourceCounts)
        {
            if (!targetCounts.TryGetValue(token, out int tCount) || tCount != count)
            {
                issues.Add(new QaIssue("QA_TAG_PARITY", QaSeverity.Error, $"Missing or mismatched engine tag '{token}' (expected {count}, found {tCount})."));
            }
        }

        foreach ((string token, int count) in targetCounts)
        {
            if (!sourceCounts.ContainsKey(token))
            {
                issues.Add(new QaIssue("QA_TAG_PARITY", QaSeverity.Error, $"Unexpected extra engine tag '{token}' ({count}x) in translation."));
            }
        }
    }

    private static Dictionary<string, int> CountTokens(string text)
    {
        Dictionary<string, int> counts = new(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in EngineTokenRegex().Matches(text))
        {
            counts[match.Value] = counts.GetValueOrDefault(match.Value) + 1;
        }

        return counts;
    }

    private static void CheckNonNullGuard(string recordSig, string subrecordSig, string sourceText, string targetText, List<QaIssue> issues)
    {
        if (recordSig == "INFO" && subrecordSig is "NAM1" or "RNAM" && !string.IsNullOrEmpty(sourceText) && targetText.Length == 0)
        {
            issues.Add(new QaIssue("QA_NON_NULL_GUARD", QaSeverity.Error, "INFO:NAM1/RNAM requires at least a single space when source is non-empty."));
        }
    }

    private static void CheckByteLimits(StringTableKind tableKind, string targetText, List<QaIssue> issues)
    {
        int utf8Bytes = Encoding.UTF8.GetByteCount(targetText);
        if (tableKind == StringTableKind.Pex && utf8Bytes > MaxPexUtf8Bytes)
        {
            issues.Add(new QaIssue("QA_BYTE_CAP_PEX", QaSeverity.Error, $"UTF-8 length {utf8Bytes} exceeds PEX cap ({MaxPexUtf8Bytes} bytes)."));
        }
        else if (tableKind != StringTableKind.Pex && utf8Bytes > MaxEspSubrecordBytes)
        {
            issues.Add(new QaIssue("QA_BYTE_CAP_ESP", QaSeverity.Warn, $"Payload ({utf8Bytes} bytes) exceeds 65,520 bytes and requires XXXX framing or DSD."));
        }
    }

    private static void CheckCodepageCompatibility(StringTableKind tableKind, string targetText, List<QaIssue> issues)
    {
        if (tableKind == StringTableKind.Pex)
            return;

        try
        {
            _ = Windows1252.GetByteCount(targetText);
        }
        catch (EncoderFallbackException ex)
        {
            issues.Add(new QaIssue("QA_ENCODING_COMPAT", QaSeverity.Info, $"Character '{ex.CharUnknown}' requires UTF-8/DSD (not representable in legacy CP1252)."));
        }
    }

    private static void CheckGlossaryTerms(string sourceText, string targetText, IReadOnlyList<GlossaryTermDto>? terms, List<QaIssue> issues)
    {
        if (terms is null || terms.Count == 0)
            return;

        foreach (GlossaryTermDto term in terms)
        {
            if (term.TermKind == GlossaryTermKind.DoNotTranslate &&
                sourceText.Contains(term.SourceTerm, StringComparison.OrdinalIgnoreCase) &&
                !targetText.Contains(term.SourceTerm, StringComparison.OrdinalIgnoreCase))
            {
                issues.Add(new QaIssue("QA_GLOSSARY_DNT", QaSeverity.Warn, $"Do-Not-Translate term '{term.SourceTerm}' is missing from target."));
            }
            else if (term.TermKind == GlossaryTermKind.Forbidden &&
                     targetText.Contains(term.TargetTerm, StringComparison.OrdinalIgnoreCase))
            {
                issues.Add(new QaIssue("QA_GLOSSARY_FORBIDDEN", QaSeverity.Warn, $"Forbidden target term '{term.TargetTerm}' detected."));
            }
        }
    }

    private static void CheckSubtitlePacing(string recordSig, string subrecordSig, string sourceText, string targetText, int? fuzDurationMs, List<QaIssue> issues)
    {
        if (recordSig != "INFO" || subrecordSig != "NAM1" || targetText.Length < 24)
            return;

        double seconds = fuzDurationMs is > 0
            ? fuzDurationMs.Value / 1000.0
            : Math.Max(2.0, sourceText.Length / 15.0);

        double cps = targetText.Length / seconds;
        if (cps > MaxRecommendedCps)
        {
            string mode = fuzDurationMs is > 0 ? ".FUZ audio" : "Fuz Ro D-oh silent timer";
            issues.Add(new QaIssue("QA_SUBTITLE_PACING", QaSeverity.Warn, $"High subtitle density ({cps:F1} chars/sec against {seconds:F1}s {mode})."));
        }
    }

    /// <summary>
    /// Extracts active glossary terms matching <paramref name="batchCorpus"/> using .NET 9 <see cref="SearchValues{T}"/>.
    /// </summary>
    public static IReadOnlyList<GlossaryTermDto> SliceMatchingTerms(string batchCorpus, IReadOnlyList<GlossaryTermDto> allTerms)
    {
        if (allTerms.Count == 0 || string.IsNullOrEmpty(batchCorpus))
            return [];

        string[] needles = allTerms.Select(t => t.SourceTerm).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        SearchValues<string> matcher = SearchValues.Create(needles, StringComparison.OrdinalIgnoreCase);
        if (!batchCorpus.AsSpan().ContainsAny(matcher))
            return [];

        return allTerms.Where(t => batchCorpus.Contains(t.SourceTerm, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    #endregion
}
