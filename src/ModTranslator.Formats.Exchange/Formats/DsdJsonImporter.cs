using System.Text;
using System.Text.Json;

namespace ModTranslator.Formats.Exchange.Formats;

/// <summary>One entry decoded from an existing Dynamic String Distributor (<c>.json</c>) file.</summary>
public sealed record DsdImportedEntry(
    string CanonicalFormKey,
    string RecordSig,
    string SubrecordSig,
    int Index,
    string StableUnitKey,
    string TranslatedText);

/// <summary>
/// Clean-room importer for Dynamic String Distributor (DSD) JSON files (<c>form_id: "0xXXXXXX|Plugin.esp"</c>),
/// enabling review, auditing, re-reading comparison, or continuation of existing community DSD packs.
/// </summary>
public static class DsdJsonImporter
{
    /// <summary>Returns <c>true</c> when a JSON file contains a DSD entry array (<c>form_id</c> + <c>type</c> + <c>string</c>).</summary>
    public static bool IsDsdJsonFile(string jsonPath)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(jsonPath, Encoding.UTF8));
            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
                return false;

            JsonElement first = doc.RootElement[0];
            return first.ValueKind == JsonValueKind.Object &&
                   first.TryGetProperty("form_id", out _) &&
                   first.TryGetProperty("type", out _) &&
                   first.TryGetProperty("string", out _);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Parses a DSD JSON file into canonical <see cref="DsdImportedEntry"/> records.</summary>
    public static IReadOnlyList<DsdImportedEntry> ReadFile(string jsonPath)
    {
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(jsonPath, Encoding.UTF8));
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"Expected a JSON array in DSD file: {jsonPath}");

        List<DsdImportedEntry> list = [];
        foreach (JsonElement item in doc.RootElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            string formIdRaw = item.TryGetProperty("form_id", out var fEl) ? fEl.GetString() ?? string.Empty : string.Empty;
            string typeRaw = item.TryGetProperty("type", out var tEl) ? tEl.GetString() ?? string.Empty : string.Empty;
            string text = item.TryGetProperty("string", out var sEl) ? sEl.GetString() ?? string.Empty : string.Empty;
            int idx = item.TryGetProperty("index", out var iEl) && iEl.ValueKind == JsonValueKind.Number ? iEl.GetInt32() : 0;

            if (!TryParseDsdFormId(formIdRaw, out string canonicalFormKey) || string.IsNullOrWhiteSpace(typeRaw))
                continue;

            string[] typeParts = typeRaw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string recSig = typeParts.Length > 0 ? typeParts[0] : typeRaw;
            string subSig = typeParts.Length > 1 ? typeParts[1] : "FULL";
            string stableKey = $"{canonicalFormKey}|{recSig}|{subSig}|{idx}";
            list.Add(new DsdImportedEntry(canonicalFormKey, recSig, subSig, idx, stableKey, text));
        }

        return list;
    }

    /// <summary>Converts DSD <c>0xXXXXXX|Plugin.esp</c> syntax back to canonical <c>Plugin.esp:XXXXXX</c>.</summary>
    public static bool TryParseDsdFormId(string dsdFormId, out string canonicalFormKey)
    {
        canonicalFormKey = string.Empty;
        int sep = dsdFormId.IndexOf('|');
        if (sep <= 0 || sep >= dsdFormId.Length - 1)
            return false;

        string hexPart = dsdFormId[..sep].Trim();
        if (hexPart.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            hexPart = hexPart[2..];

        string plugin = dsdFormId[(sep + 1)..].Trim();
        if (!uint.TryParse(hexPart, System.Globalization.NumberStyles.HexNumber, null, out uint id))
            return false;

        canonicalFormKey = $"{plugin}:{(id & 0x00FFFFFF):X6}";
        return true;
    }
}
