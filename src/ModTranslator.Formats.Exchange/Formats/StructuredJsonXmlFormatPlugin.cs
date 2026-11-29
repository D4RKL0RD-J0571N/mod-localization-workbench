using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using ModTranslator.Domain.Models;
using ModTranslator.Domain.Plugins;

namespace ModTranslator.Formats.Exchange.Formats;

/// <summary>
/// <see cref="IGameFormatPlugin"/> for Skyrim Description Framework JSON, MCM Helper JSON,
/// and generic configurable JSON/XML localization files with non-destructive surgical writing.
/// </summary>
public sealed class StructuredJsonXmlFormatPlugin : IGameFormatPlugin
{
    private static readonly HashSet<string> TranslatableJsonKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "displayName", "pageDisplayName", "text", "help", "description", "title", "label",
        "name", "caption", "tooltip", "header", "message", "summary", "subtitle", "valueString"
    };

    private static readonly HashSet<string> TechnicalJsonKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "id", "modName", "minMcmVersion", "type", "action", "scriptName", "functionName",
        "propertyName", "form", "formId", "form_id", "path", "icon", "image", "source",
        "key", "setting", "groupControl", "groupCondition"
    };

    public string PluginId => "structured-json-xml";
    public IReadOnlyList<string> SupportedGameIds { get; } = ["skyrimse", "skyrimle", "fallout4", "starfield", "generic"];
    public IReadOnlyList<string> SupportedExtensions { get; } = [".json", ".xml"];
    public bool SupportsSurgicalWrite => true;

    public bool CanHandle(string filePath, ReadOnlySpan<byte> headerBytes) =>
        filePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
        filePath.EndsWith(".xml", StringComparison.OrdinalIgnoreCase);

    public Task<FormatExtractionResult> ExtractAsync(
        string filePath,
        FormatReadOptions options,
        IProgress<IngestionProgress>? progress = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        string fileName = Path.GetFileName(filePath);
        List<ExtractedTranslationUnit> units = [];
        ContainerKind kind;

        if (filePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            JsonNode? root = JsonNode.Parse(File.ReadAllText(filePath, Encoding.UTF8));
            bool isMcm = root is JsonObject obj && (obj.ContainsKey("minMcmVersion") || obj.ContainsKey("pages") || obj.ContainsKey("content"));
            kind = isMcm ? ContainerKind.McmJson : ContainerKind.GenericJson;
            string recSig = isMcm ? "MCM_" : "JSON";
            if (root is not null)
                ExtractJsonNode(root, "$", fileName, recSig, isMcm, units);
        }
        else
        {
            kind = ContainerKind.GenericXml;
            XDocument doc = XDocument.Load(filePath, LoadOptions.PreserveWhitespace);
            ExtractGenericXml(doc, fileName, units);
        }

        progress?.Report(new IngestionProgress("extract", units.Count, units.Count, $"Extracted {units.Count} structured strings"));
        return Task.FromResult(new FormatExtractionResult(fileName, kind, units, [], [], []));
    }

    public Task<FormatWriteResult> WritePatchedCopyAsync(
        string originalFilePath,
        string outputFilePath,
        IReadOnlyDictionary<string, string> translationsByStableKey,
        FormatWriteOptions options,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        string fileName = Path.GetFileName(originalFilePath);
        string? outDir = Path.GetDirectoryName(Path.GetFullPath(outputFilePath));
        if (!string.IsNullOrEmpty(outDir))
            Directory.CreateDirectory(outDir);

        int written = 0;
        if (originalFilePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            JsonNode? root = JsonNode.Parse(File.ReadAllText(originalFilePath, Encoding.UTF8));
            if (root is not null)
            {
                PatchJsonNode(root, "$", fileName, translationsByStableKey, ref written);
                File.WriteAllText(outputFilePath, root.ToJsonString(new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                }), new UTF8Encoding(false));
            }
        }
        else
        {
            XDocument doc = XDocument.Load(originalFilePath, LoadOptions.PreserveWhitespace);
            PatchGenericXml(doc, fileName, translationsByStableKey, ref written);
            doc.Save(outputFilePath, SaveOptions.DisableFormatting);
        }

        return Task.FromResult(new FormatWriteResult(outputFilePath, written, Math.Max(0, translationsByStableKey.Count - written)));
    }

    #region JSON Traversal & Patching

    private static void ExtractJsonNode(
        JsonNode node,
        string path,
        string fileName,
        string recSig,
        bool strictKeyWhitelist,
        List<ExtractedTranslationUnit> units)
    {
        if (node is JsonObject obj)
        {
            foreach (KeyValuePair<string, JsonNode?> kv in obj)
            {
                if (kv.Value is null || TechnicalJsonKeys.Contains(kv.Key))
                    continue;

                string childPath = $"{path}.{kv.Key}";
                if (kv.Value is JsonValue jv && jv.TryGetValue(out string? strVal))
                {
                    if (!IsEligibleJsonString(kv.Key, strVal, strictKeyWhitelist))
                        continue;

                    AddUnit(units, $"JSON|{fileName}|{childPath}", $"JSON:{fileName}", recSig, childPath, kv.Key.ToUpperInvariant(), units.Count, strVal);
                }
                else
                {
                    ExtractJsonNode(kv.Value, childPath, fileName, recSig, strictKeyWhitelist, units);
                }
            }
        }
        else if (node is JsonArray arr)
        {
            for (int i = 0; i < arr.Count; i++)
            {
                JsonNode? item = arr[i];
                if (item is null) continue;
                string childPath = $"{path}[{i}]";
                if (item is JsonValue jv && jv.TryGetValue(out string? strVal))
                {
                    if (!strictKeyWhitelist && IsLikelyHumanProse(strVal))
                        AddUnit(units, $"JSON|{fileName}|{childPath}", $"JSON:{fileName}", recSig, childPath, "ITEM", units.Count, strVal);
                }
                else
                {
                    ExtractJsonNode(item, childPath, fileName, recSig, strictKeyWhitelist, units);
                }
            }
        }
    }

    private static void PatchJsonNode(
        JsonNode node,
        string path,
        string fileName,
        IReadOnlyDictionary<string, string> translations,
        ref int written)
    {
        if (node is JsonObject obj)
        {
            foreach (string key in obj.Select(kv => kv.Key).ToList())
            {
                JsonNode? val = obj[key];
                if (val is null) continue;
                string childPath = $"{path}.{key}";
                string stableKey = $"JSON|{fileName}|{childPath}";
                if (val is JsonValue && translations.TryGetValue(stableKey, out string? translated) && !string.IsNullOrWhiteSpace(translated))
                {
                    obj[key] = JsonValue.Create(translated);
                    written++;
                }
                else if (val is JsonObject or JsonArray)
                {
                    PatchJsonNode(val, childPath, fileName, translations, ref written);
                }
            }
        }
        else if (node is JsonArray arr)
        {
            for (int i = 0; i < arr.Count; i++)
            {
                JsonNode? item = arr[i];
                if (item is null) continue;
                string childPath = $"{path}[{i}]";
                string stableKey = $"JSON|{fileName}|{childPath}";
                if (item is JsonValue && translations.TryGetValue(stableKey, out string? translated) && !string.IsNullOrWhiteSpace(translated))
                {
                    arr[i] = JsonValue.Create(translated);
                    written++;
                }
                else if (item is JsonObject or JsonArray)
                {
                    PatchJsonNode(item, childPath, fileName, translations, ref written);
                }
            }
        }
    }

    private static bool IsEligibleJsonString(string key, string value, bool strictKeyWhitelist)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (TranslatableJsonKeys.Contains(key)) return true;
        if (strictKeyWhitelist) return false;
        return IsLikelyHumanProse(value);
    }

    private static bool IsLikelyHumanProse(string value) =>
        value.Length >= 2 &&
        value.Any(char.IsLetter) &&
        !value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
        !value.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
        !value.EndsWith(".esp", StringComparison.OrdinalIgnoreCase) &&
        !value.EndsWith(".esm", StringComparison.OrdinalIgnoreCase) &&
        !value.EndsWith(".dds", StringComparison.OrdinalIgnoreCase);

    #endregion

    #region Generic XML Traversal & Patching

    private static void ExtractGenericXml(XDocument doc, string fileName, List<ExtractedTranslationUnit> units)
    {
        int idx = 0;
        foreach (XElement el in doc.Descendants().Where(e => !e.HasElements && !string.IsNullOrWhiteSpace(e.Value)))
        {
            string val = el.Value.Trim();
            if (!IsLikelyHumanProse(val)) continue;
            string keyAttr = el.Attribute("id")?.Value ?? el.Attribute("key")?.Value ?? el.Attribute("name")?.Value ?? idx.ToString();
            string stableKey = $"XML|{fileName}|{el.Name.LocalName}[{idx}]|{keyAttr}";
            AddUnit(units, stableKey, $"XML:{fileName}", "XML_", $"{el.Name.LocalName}:{keyAttr}", "TEXT", idx, val);
            idx++;
        }
    }

    private static void PatchGenericXml(XDocument doc, string fileName, IReadOnlyDictionary<string, string> translations, ref int written)
    {
        int idx = 0;
        foreach (XElement el in doc.Descendants().Where(e => !e.HasElements && !string.IsNullOrWhiteSpace(e.Value)))
        {
            string val = el.Value.Trim();
            if (!IsLikelyHumanProse(val)) continue;
            string keyAttr = el.Attribute("id")?.Value ?? el.Attribute("key")?.Value ?? el.Attribute("name")?.Value ?? idx.ToString();
            string stableKey = $"XML|{fileName}|{el.Name.LocalName}[{idx}]|{keyAttr}";
            if (translations.TryGetValue(stableKey, out string? translated) && !string.IsNullOrWhiteSpace(translated))
            {
                el.Value = translated;
                written++;
            }

            idx++;
        }
    }

    private static void AddUnit(
        List<ExtractedTranslationUnit> units,
        string stableKey,
        string formKey,
        string recSig,
        string edid,
        string subSig,
        int index,
        string sourceText)
    {
        string sha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sourceText)));
        units.Add(new ExtractedTranslationUnit(
            stableKey, formKey, recSig, edid, subSig, index,
            StringTableKind.KeyValue, null, null, PexSafetyTier.Na,
            sourceText, sha, null, null, null, null));
    }

    #endregion
}
