using System.Text.Json;
using System.Text.Json.Serialization;
using ModTranslator.Domain.Models;

namespace ModTranslator.Formats.Exchange;

/// <summary>
/// Serializes approved plugin translation units into Dynamic String Distributor (DSD) JSON format.
/// </summary>
public static class DsdJsonExporter
{
    private sealed record DsdEntry(
        [property: JsonPropertyName("form_id")] string FormId,
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("index"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Index,
        [property: JsonPropertyName("original")] string Original,
        [property: JsonPropertyName("string")] string String);

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    #region Export API

    /// <summary>
    /// Writes a DSD JSON file under <c>SKSE/Plugins/DynamicStringDistributor/&lt;PluginName&gt;/</c>.
    /// </summary>
    public static int ExportPluginUnits(
        string pluginFileName,
        string targetLocale,
        IEnumerable<TranslationUnitRowDto> units,
        string outputRootDir)
    {
        List<DsdEntry> entries = [];
        foreach (TranslationUnitRowDto u in units)
        {
            if (ShouldSkipUnit(u) || !FormKey.TryParse(u.FormKey, out FormKey fk))
                continue;

            int? index = u.RecordSig is "INFO" or "MESG" or "QUST" ? u.SubrecordIndex : null;
            entries.Add(new DsdEntry(
                fk.ToDsdFormId(),
                $"{u.RecordSig} {u.SubrecordSig}",
                index,
                u.SourceText,
                u.TargetText));
        }

        string slug = Path.GetFileNameWithoutExtension(pluginFileName);
        string dir = Path.Combine(outputRootDir, "SKSE", "Plugins", "DynamicStringDistributor", pluginFileName);
        Directory.CreateDirectory(dir);
        string outPath = Path.Combine(dir, $"{slug}_{targetLocale}.json");
        File.WriteAllText(outPath, JsonSerializer.Serialize(entries, JsonOpts), new System.Text.UTF8Encoding(false));
        return entries.Count;
    }

    private static bool ShouldSkipUnit(TranslationUnitRowDto unit) =>
        unit.StringTableKind is StringTableKind.Pex or StringTableKind.Vmad or StringTableKind.KeyValue ||
        unit.RecordSig == "TES4" ||
        string.IsNullOrWhiteSpace(unit.TargetText) ||
        unit.TargetText == unit.SourceText;

    #endregion
}
