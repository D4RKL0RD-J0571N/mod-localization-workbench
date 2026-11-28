using System.Text;

namespace ModTranslator.Domain.Operations;

/// <summary>
/// RFC 4180-compatible CSV and Excel-compatible TSV parser and formatter supporting quoted multiline cells.
/// </summary>
public static class DelimitedTableCodec
{
    #region Delimited Formatting

    /// <summary>
    /// Formats a sequence of cell strings into a single RFC 4180 delimited row.
    /// </summary>
    public static string FormatRow(IEnumerable<string?> fields, char delimiter) =>
        string.Join(delimiter, fields.Select(f => EscapeField(f ?? string.Empty, delimiter)));

    private static string EscapeField(string value, char delimiter)
    {
        bool needsQuote = value.IndexOfAny([delimiter, '"', '\r', '\n']) >= 0;
        return needsQuote ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    }

    #endregion

    #region Delimited Parsing

    /// <summary>
    /// Parses delimited rows from raw clipboard or file text, handling quoted multiline cells and escaped quotes.
    /// </summary>
    public static IReadOnlyList<string[]> ParseRows(string rawText, char? forcedDelimiter = null)
    {
        if (string.IsNullOrWhiteSpace(rawText))
            return [];

        string normalized = rawText.TrimStart('\uFEFF');
        char delimiter = forcedDelimiter ?? DetectDelimiter(normalized);
        List<string[]> rows = [];
        int cursor = 0;

        while (cursor < normalized.Length)
        {
            string[] row = ReadSingleRow(normalized, ref cursor, delimiter);
            if (row.Length > 1 || (row.Length == 1 && row[0].Length > 0))
                rows.Add(row);
        }

        return rows;
    }

    private static char DetectDelimiter(string text)
    {
        int nl = text.IndexOf('\n');
        string firstLine = nl >= 0 ? text[..nl] : text;
        return firstLine.Contains('\t') ? '\t' : ',';
    }

    private static string[] ReadSingleRow(string text, ref int cursor, char delimiter)
    {
        List<string> fields = [];
        while (cursor <= text.Length)
        {
            fields.Add(ReadSingleField(text, ref cursor, delimiter, out bool endOfRow));
            if (endOfRow || cursor >= text.Length)
                break;
        }

        return fields.ToArray();
    }

    private static string ReadSingleField(string text, ref int cursor, char delimiter, out bool endOfRow)
    {
        if (cursor < text.Length && text[cursor] == '"')
            return ReadQuotedField(text, ref cursor, delimiter, out endOfRow);

        int start = cursor;
        while (cursor < text.Length && text[cursor] != delimiter && text[cursor] != '\r' && text[cursor] != '\n')
            cursor++;

        string value = text[start..cursor];
        endOfRow = ConsumeSeparator(text, ref cursor, delimiter);
        return value;
    }

    private static string ReadQuotedField(string text, ref int cursor, char delimiter, out bool endOfRow)
    {
        cursor++; // skip opening quote
        StringBuilder sb = new();
        while (cursor < text.Length)
        {
            char ch = text[cursor++];
            if (ch != '"') { sb.Append(ch); continue; }
            if (cursor < text.Length && text[cursor] == '"') { sb.Append('"'); cursor++; continue; }
            break;
        }

        while (cursor < text.Length && text[cursor] != delimiter && text[cursor] != '\r' && text[cursor] != '\n')
            cursor++;

        endOfRow = ConsumeSeparator(text, ref cursor, delimiter);
        return sb.ToString();
    }

    private static bool ConsumeSeparator(string text, ref int cursor, char delimiter)
    {
        if (cursor >= text.Length)
            return true;

        if (text[cursor] == delimiter)
        {
            cursor++;
            return false;
        }

        if (text[cursor] == '\r')
            cursor++;
        if (cursor < text.Length && text[cursor] == '\n')
            cursor++;
        return true;
    }

    #endregion
}
