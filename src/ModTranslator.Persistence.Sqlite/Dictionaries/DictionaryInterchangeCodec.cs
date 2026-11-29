using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using ModTranslator.Domain.Dictionaries;

namespace ModTranslator.Persistence.Sqlite.Dictionaries;

/// <summary>
/// Lossless community interchange codecs converting <c>.locdict</c> stores to and from
/// JSON (<c>.locdict.json</c>), UTF-8 BOM TSV (<c>.tsv</c>), and W3C TMX 1.4b (<c>.tmx</c>).
/// </summary>
public static class DictionaryInterchangeCodec
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    #region JSON (.locdict.json)

    /// <summary>Exports an entire <see cref="LocDictStore"/> to a portable JSON document.</summary>
    public static int ExportToJson(LocDictStore store, string outputPath)
    {
        DictionaryMetadataDto meta = store.GetMetadata();
        IReadOnlyList<PortableDictionaryEntry> entries = store.ExportAllEntries();
        PortableDictionaryDocument doc = new(
            meta.DictId,
            meta.DisplayName,
            meta.GameId,
            meta.SourceLocale,
            meta.TargetLocale,
            meta.TierKind.ToString().ToUpperInvariant(),
            meta.Version,
            meta.Author,
            meta.Description,
            entries);

        EnsureParentDir(outputPath);
        File.WriteAllText(outputPath, JsonSerializer.Serialize(doc, JsonOpts), new UTF8Encoding(false));
        return entries.Count;
    }

    /// <summary>Imports a <c>.locdict.json</c> file into a <see cref="LocDictStore"/>.</summary>
    public static int ImportFromJson(LocDictStore store, string jsonPath)
    {
        PortableDictionaryDocument doc = JsonSerializer.Deserialize<PortableDictionaryDocument>(
            File.ReadAllText(jsonPath), JsonOpts) ?? throw new InvalidDataException($"Invalid dictionary JSON: {jsonPath}");

        List<DictionaryEntryInput> entries = doc.Entries
            .Select(e => new DictionaryEntryInput(
                e.FormKey, e.RecordSig, e.SubrecordSig,
                SemanticDomainMapper.ParseDbValue(e.SemanticDomain),
                e.SourceText, e.TargetText, e.QualityWeight))
            .ToList();

        return store.IngestEntries(Path.GetFileName(jsonPath), DictionarySourceKind.JsonImport, string.Empty, entries, rebuildIndexes: true);
    }

    #endregion

    #region TSV (UTF-8 BOM)

    /// <summary>Exports all dictionary entries as an Excel-safe UTF-8 BOM tab-delimited table.</summary>
    public static int ExportToTsv(LocDictStore store, string outputPath)
    {
        IReadOnlyList<PortableDictionaryEntry> entries = store.ExportAllEntries();
        StringBuilder sb = new();
        sb.AppendLine("FormKey\tRecordSig\tSubrecordSig\tSemanticDomain\tSourceText\tTargetText\tQualityWeight");
        foreach (PortableDictionaryEntry e in entries)
        {
            sb.Append(EscapeTsv(e.FormKey)).Append('\t')
              .Append(EscapeTsv(e.RecordSig)).Append('\t')
              .Append(EscapeTsv(e.SubrecordSig)).Append('\t')
              .Append(EscapeTsv(e.SemanticDomain)).Append('\t')
              .Append(EscapeTsv(e.SourceText)).Append('\t')
              .Append(EscapeTsv(e.TargetText)).Append('\t')
              .AppendLine(e.QualityWeight.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
        }

        EnsureParentDir(outputPath);
        File.WriteAllText(outputPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return entries.Count;
    }

    /// <summary>Imports dictionary entries from a UTF-8 tab-delimited TSV file.</summary>
    public static int ImportFromTsv(LocDictStore store, string tsvPath)
    {
        string[] lines = File.ReadAllLines(tsvPath, Encoding.UTF8);
        List<DictionaryEntryInput> entries = [];
        for (int i = 1; i < lines.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i])) continue;
            string[] cols = lines[i].Split('\t');
            if (cols.Length < 6) continue;

            double weight = cols.Length >= 7 && double.TryParse(cols[6], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double w)
                ? w
                : 1.0;

            entries.Add(new DictionaryEntryInput(
                UnescapeTsv(cols[0]),
                UnescapeTsv(cols[1]),
                UnescapeTsv(cols[2]),
                SemanticDomainMapper.ParseDbValue(UnescapeTsv(cols[3])),
                UnescapeTsv(cols[4]),
                UnescapeTsv(cols[5]),
                weight));
        }

        return store.IngestEntries(Path.GetFileName(tsvPath), DictionarySourceKind.TsvImport, string.Empty, entries, rebuildIndexes: true);
    }

    #endregion

    #region W3C TMX 1.4b

    /// <summary>Exports all dictionary entries as a standards-compliant W3C TMX 1.4b XML file.</summary>
    public static int ExportToTmx(LocDictStore store, string outputPath)
    {
        DictionaryMetadataDto meta = store.GetMetadata();
        IReadOnlyList<PortableDictionaryEntry> entries = store.ExportAllEntries();
        XNamespace xmlNs = XNamespace.Xml;

        XElement body = new("body");
        foreach (PortableDictionaryEntry e in entries)
        {
            body.Add(new XElement("tu",
                new XElement("prop", new XAttribute("type", "x-formkey"), e.FormKey),
                new XElement("prop", new XAttribute("type", "x-record"), $"{e.RecordSig}:{e.SubrecordSig}"),
                new XElement("prop", new XAttribute("type", "x-domain"), e.SemanticDomain),
                new XElement("tuv", new XAttribute(xmlNs + "lang", meta.SourceLocale), new XElement("seg", e.SourceText)),
                new XElement("tuv", new XAttribute(xmlNs + "lang", meta.TargetLocale), new XElement("seg", e.TargetText))));
        }

        XDocument doc = new(
            new XDeclaration("1.0", "utf-8", null),
            new XElement("tmx",
                new XAttribute("version", "1.4"),
                new XElement("header",
                    new XAttribute("creationtool", "ModLocalizationWorkbench"),
                    new XAttribute("creationtoolversion", "2.0"),
                    new XAttribute("datatype", "PlainText"),
                    new XAttribute("segtype", "sentence"),
                    new XAttribute("srclang", meta.SourceLocale)),
                body));

        EnsureParentDir(outputPath);
        doc.Save(outputPath);
        return entries.Count;
    }

    /// <summary>Imports dictionary entries from a W3C TMX 1.4b file.</summary>
    public static int ImportFromTmx(LocDictStore store, string tmxPath)
    {
        XDocument doc = XDocument.Load(tmxPath);
        XNamespace xmlNs = XNamespace.Xml;
        DictionaryMetadataDto meta = store.GetMetadata();
        List<DictionaryEntryInput> entries = [];

        foreach (XElement tu in doc.Descendants("tu"))
        {
            string formKey = tu.Elements("prop").FirstOrDefault(p => (string?)p.Attribute("type") == "x-formkey")?.Value ?? string.Empty;
            string recPair = tu.Elements("prop").FirstOrDefault(p => (string?)p.Attribute("type") == "x-record")?.Value ?? string.Empty;
            string domRaw = tu.Elements("prop").FirstOrDefault(p => (string?)p.Attribute("type") == "x-domain")?.Value ?? "GENERAL";

            string[] recParts = recPair.Split(':', 2);
            string recSig = recParts.Length > 0 ? recParts[0] : string.Empty;
            string subSig = recParts.Length > 1 ? recParts[1] : string.Empty;

            List<XElement> tuvs = tu.Elements("tuv").ToList();
            if (tuvs.Count < 2) continue;

            XElement? srcTuv = tuvs.FirstOrDefault(t => string.Equals((string?)t.Attribute(xmlNs + "lang"), meta.SourceLocale, StringComparison.OrdinalIgnoreCase)) ?? tuvs[0];
            XElement? dstTuv = tuvs.FirstOrDefault(t => !ReferenceEquals(t, srcTuv));
            string src = srcTuv?.Element("seg")?.Value ?? string.Empty;
            string dst = dstTuv?.Element("seg")?.Value ?? string.Empty;
            if (string.IsNullOrWhiteSpace(src) || string.IsNullOrWhiteSpace(dst)) continue;

            entries.Add(new DictionaryEntryInput(formKey, recSig, subSig, SemanticDomainMapper.ParseDbValue(domRaw), src, dst, 0.95));
        }

        return store.IngestEntries(Path.GetFileName(tmxPath), DictionarySourceKind.TmxImport, string.Empty, entries, rebuildIndexes: true);
    }

    #endregion

    #region Private Helpers

    private static string EscapeTsv(string s) =>
        (s ?? string.Empty).Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\r", "").Replace("\n", "\\n");

    private static string UnescapeTsv(string s) =>
        (s ?? string.Empty).Replace("\\n", "\n").Replace("\\t", "\t").Replace("\\\\", "\\");

    private static void EnsureParentDir(string path)
    {
        string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
    }

    #endregion
}
