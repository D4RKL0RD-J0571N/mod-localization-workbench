using System.Text.RegularExpressions;
using ModTranslator.Domain.Dictionaries;

namespace ModTranslator.Domain.Operations;

/// <summary>Single ordered search/replace rule inside an exportable Replacement Matrix (<c>rules/*.json</c>).</summary>
public sealed record ReplacementMatrixRule(
    string Name,
    bool Enabled,
    string Pattern,
    string Replacement,
    bool IsRegex = false,
    bool CaseSensitive = false,
    string DomainFilter = "ALL");

/// <summary>Shareable JSON rule preset stored in <c>rules/*.json</c> (e.g. regional dialect or typography pipelines).</summary>
public sealed record ReplacementMatrixPreset(
    string PresetId,
    string DisplayName,
    string Description,
    string Author,
    IReadOnlyList<ReplacementMatrixRule> Rules);

/// <summary>Preview diff row produced by <see cref="ReplacementMatrixEngine"/>.</summary>
public sealed record ReplacementMatrixPreviewItem(
    long UnitId,
    string FormKey,
    string Edid,
    string BeforeText,
    string AfterText,
    IReadOnlyList<string> MatchedRuleNames);

/// <summary>Execution report for dry-run or committed Replacement Matrix runs.</summary>
public sealed record ReplacementMatrixResult(
    int EvaluatedUnits,
    int ModifiedCount,
    int SkippedProtectedCount,
    bool DryRun,
    IReadOnlyList<ReplacementMatrixPreviewItem> Previews);

/// <summary>Deterministic cascaded text/regex replacement engine operating over shareable <c>rules/*.json</c> presets.</summary>
public static class ReplacementMatrixEngine
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);

    /// <summary>Applies all enabled rules matching <paramref name="domain"/> sequentially and reports which rules matched.</summary>
    public static (string ResultText, List<string> MatchedRules) ApplyToText(
        string input,
        SemanticDomain domain,
        IReadOnlyList<ReplacementMatrixRule> rules)
    {
        string current = input ?? string.Empty;
        List<string> matched = [];
        if (string.IsNullOrEmpty(current) || rules.Count == 0)
            return (current, matched);

        string domainToken = SemanticDomainMapper.ToDbValue(domain);
        foreach (ReplacementMatrixRule rule in rules)
        {
            if (!rule.Enabled || string.IsNullOrEmpty(rule.Pattern))
                continue;

            if (!string.IsNullOrWhiteSpace(rule.DomainFilter) &&
                !rule.DomainFilter.Equals("ALL", StringComparison.OrdinalIgnoreCase) &&
                !rule.DomainFilter.Equals(domainToken, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string next = ApplySingleRule(current, rule);
            if (!string.Equals(next, current, StringComparison.Ordinal))
            {
                matched.Add(string.IsNullOrWhiteSpace(rule.Name) ? rule.Pattern : rule.Name);
                current = next;
            }
        }

        return (current, matched);
    }

    private static string ApplySingleRule(string input, ReplacementMatrixRule rule)
    {
        if (rule.IsRegex)
        {
            RegexOptions opts = RegexOptions.CultureInvariant | (rule.CaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase);
            return Regex.Replace(input, rule.Pattern, rule.Replacement ?? string.Empty, opts, RegexTimeout);
        }

        StringComparison cmp = rule.CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        return input.Replace(rule.Pattern, rule.Replacement ?? string.Empty, cmp);
    }
}
