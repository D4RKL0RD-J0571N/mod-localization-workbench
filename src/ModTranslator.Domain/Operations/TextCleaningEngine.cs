using System.Text;
using System.Text.RegularExpressions;
using ModTranslator.Domain.Models;
using ModTranslator.Domain.Qa;

namespace ModTranslator.Domain.Operations;

/// <summary>
/// Pure deterministic text cleaning and Find/Replace transformations that preserve Bethesda engine tags.
/// </summary>
public static partial class TextCleaningEngine
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);

    [GeneratedRegex(@"[ \t]{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex MultiSpaceRegex();

    #region Public Transformations

    /// <summary>
    /// Cleans or normalizes <paramref name="targetText"/> while protecting Bethesda placeholders verbatim.
    /// </summary>
    public static string ApplyClean(string sourceText, string targetText, CleanUnitsOptions opts)
    {
        if (string.IsNullOrEmpty(targetText))
            return opts.CopySourceIfEmpty ? sourceText : string.Empty;

        if (opts.ClearIdenticalToSource && string.Equals(targetText.Trim(), sourceText.Trim(), StringComparison.Ordinal))
            return string.Empty;

        string working = opts.StripControlChars ? StripInvisibleControlChars(targetText) : targetText;
        if (opts.NormalizeLineEndings)
            working = working.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

        working = ProtectTokensAndTransform(working, segment => TransformPlainSegment(segment, opts));

        if (opts.TrimWhitespace)
            working = working.Trim();

        return working;
    }

    /// <summary>
    /// Applies plain or regex replacement to <paramref name="input"/> and reports whether a change occurred.
    /// </summary>
    public static (string Output, bool Changed) ApplyFindReplace(string input, FindReplaceRequest req)
    {
        if (string.IsNullOrEmpty(req.FindPattern))
            throw new ArgumentException("Find pattern cannot be empty.");

        string output = req.UseRegex
            ? ApplyRegexReplace(input, req.FindPattern, req.ReplaceWith, req.CaseSensitive)
            : ApplyPlainReplace(input, req.FindPattern, req.ReplaceWith, req.CaseSensitive);

        return (output, !string.Equals(input, output, StringComparison.Ordinal));
    }

    #endregion

    #region Segment & Placeholder Protection Helpers

    private static string ProtectTokensAndTransform(string input, Func<string, string> transform)
    {
        MatchCollection matches = DeterministicQaLinter.EngineTokenRegex().Matches(input);
        if (matches.Count == 0)
            return transform(input);

        StringBuilder sb = new(input.Length);
        int cursor = 0;
        foreach (Match match in matches)
        {
            if (match.Index > cursor)
                sb.Append(transform(input[cursor..match.Index]));

            sb.Append(match.Value);
            cursor = match.Index + match.Length;
        }

        if (cursor < input.Length)
            sb.Append(transform(input[cursor..]));

        return sb.ToString();
    }

    private static string TransformPlainSegment(string segment, CleanUnitsOptions opts)
    {
        string result = segment;
        if (opts.NormalizeTypography)
        {
            result = result
                .Replace('\u201C', '"').Replace('\u201D', '"')
                .Replace('\u2018', '\'').Replace('\u2019', '\'')
                .Replace("\u2026", "...", StringComparison.Ordinal)
                .Replace('\u00A0', ' ');
        }

        if (opts.CollapseSpaces)
            result = MultiSpaceRegex().Replace(result, " ");

        return result;
    }

    private static string StripInvisibleControlChars(string input)
    {
        StringBuilder sb = new(input.Length);
        foreach (char ch in input)
        {
            if (ch is '\t' or '\n' or '\r' || !char.IsControl(ch))
                sb.Append(ch);
        }

        return sb.ToString();
    }

    private static string ApplyRegexReplace(string input, string pattern, string replacement, bool caseSensitive)
    {
        RegexOptions options = RegexOptions.CultureInvariant | (caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase);
        Regex regex = new(pattern, options, RegexTimeout);
        return regex.Replace(input, replacement);
    }

    private static string ApplyPlainReplace(string input, string find, string replacement, bool caseSensitive) =>
        input.Replace(find, replacement, caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    #endregion
}
