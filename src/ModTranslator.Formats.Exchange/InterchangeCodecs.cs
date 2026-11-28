using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using ModTranslator.Domain.Models;
using ModTranslator.Domain.Operations;

namespace ModTranslator.Formats.Exchange;

/// <summary>
/// Codecs for SkyUI <c>Interface/Translations/*_LANG.txt</c>, MCM Helper JSON, W3C <c>.TMX</c>,
/// <c>.CSV</c>, and native portable <c>.locbundle.json</c> interchange.
/// </summary>
public static class InterchangeCodecs
{
    #region SkyUI *_LANG.txt (UTF-16LE BOM)

    /// <summary>
    /// Reads a SkyUI <c>$Key\tValue</c> translation text file.
    /// </summary>
    public static Dictionary<string, string> ReadSkyUiTxt(string filePath)
    {
        Dictionary<string, string> map = new(StringComparer.Ordinal);
        foreach (string line in File.ReadLines(filePath))
        {
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#'))
                continue;

            int tab = line.IndexOf('\t');
            if (tab <= 0) continue;
            map[line[..tab].Trim()] = line[(tab + 1)..];
        }

        return map;
    }

    /// <summary>
    /// Writes a SkyUI <c>Interface/Translations/&lt;Mod&gt;_&lt;LANG&gt;.txt</c> file using UTF-16 LE with BOM.
    /// </summary>
    public static void WriteSkyUiTxt(string outputPath, IEnumerable<KeyValuePair<string, string>> entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        Encoding utf16LeBom = new UnicodeEncoding(bigEndian: false, byteOrderMark: true);
        using StreamWriter writer = new(outputPath, append: false, utf16LeBom);
        foreach ((string key, string val) in entries)
            writer.WriteLine($"{key}\t{val.Replace("\r\n", "\\n").Replace("\n", "\\n")}");
    }

    #endregion

    #region W3C TMX 1.4b & CSV & .locbundle.json

    /// <summary>
    /// Exports approved units as a standard W3C <c>.tmx</c> translation memory exchange file.
    /// </summary>
    public static void ExportTmx(string outputPath, string sourceLocale, string targetLocale, IEnumerable<TranslationUnitRowDto> units)
    {
        XElement body = new("body");
        foreach (TranslationUnitRowDto u in units)
        {
            if (string.IsNullOrWhiteSpace(u.TargetText)) continue;
            body.Add(new XElement("tu",
                new XAttribute("tuid", u.StableUnitKey),
                new XElement("tuv", new XAttribute(XNamespace.Xml + "lang", sourceLocale), new XElement("seg", u.SourceText)),
                new XElement("tuv", new XAttribute(XNamespace.Xml + "lang", targetLocale), new XElement("seg", u.TargetText))));
        }

        XDocument doc = new(
            new XElement("tmx",
                new XAttribute("version", "1.4"),
                new XElement("header",
                    new XAttribute("creationtool", "ModLocalizationWorkbench"),
                    new XAttribute("creationtoolversion", "1.0"),
                    new XAttribute("datatype", "plaintext"),
                    new XAttribute("segtype", "sentence"),
                    new XAttribute("adminlang", sourceLocale),
                    new XAttribute("srclang", sourceLocale)),
                body));

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        doc.Save(outputPath);
    }

    /// <summary>
    /// Exports units to our native lossless <c>.locbundle.json</c> interchange format.
    /// </summary>
    public static void ExportLocBundle(string outputPath, string projectName, string branchSlug, IEnumerable<TranslationUnitRowDto> units)
    {
        var payload = new
        {
            format = "mod-locbundle-v1",
            projectName,
            branchSlug,
            exportedAtUtc = DateTime.UtcNow.ToString("O"),
            units = units.Select(u => new
            {
                u.StableUnitKey,
                u.FormKey,
                u.RecordSig,
                u.SubrecordSig,
                u.SourceText,
                u.TargetText,
                hitlState = u.HitlState.ToString(),
                u.ReviewerComment
            })
        };

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        File.WriteAllText(outputPath, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>
    /// Exports translation units to UTF-8 (with BOM for Excel) CSV or TSV format.
    /// </summary>
    public static int ExportDelimited(string outputPath, IEnumerable<TranslationUnitRowDto> units, char delimiter)
    {
        string text = FormatDelimitedTable(units, delimiter, out int count);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        File.WriteAllText(outputPath, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return count;
    }

    /// <summary>
    /// Formats translation units into an in-memory CSV or TSV table string for clipboard or file export.
    /// </summary>
    public static string FormatDelimitedTable(IEnumerable<TranslationUnitRowDto> units, char delimiter, out int count)
    {
        StringBuilder sb = new();
        sb.AppendLine(DelimitedTableCodec.FormatRow(
            ["StableUnitKey", "FormKey", "EDID", "RecordSig", "SubrecordSig", "SourceText", "TargetText", "HitlState", "ReviewerComment"],
            delimiter));
        count = 0;
        foreach (TranslationUnitRowDto u in units)
        {
            sb.AppendLine(DelimitedTableCodec.FormatRow(
                [u.StableUnitKey, u.FormKey, u.Edid, u.RecordSig, u.SubrecordSig, u.SourceText, u.TargetText, u.HitlState.ToString(), u.ReviewerComment],
                delimiter));
            count++;
        }

        return sb.ToString();
    }

    /// <summary>
    /// Parses CSV or TSV rows using RFC 4180 multiline quoting rules.
    /// </summary>
    public static IReadOnlyList<string[]> ParseDelimitedRows(string rawText, char? forcedDelimiter = null) =>
        DelimitedTableCodec.ParseRows(rawText, forcedDelimiter);

    #endregion
}
