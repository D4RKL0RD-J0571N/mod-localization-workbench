using System.IO;
using System.Text.Json;

namespace ModTranslator.Host.Desktop;

/// <summary>
/// Metadata describing an external community UI locale file loaded from disk.
/// </summary>
public sealed record ExternalLocaleInfo(
    string Code,
    string Name,
    string NativeName,
    string Author,
    int KeyCount,
    string FilePath);

/// <summary>
/// Discovers, loads, imports, and exports external UI translation bundles (<c>locales/*.json</c>)
/// so community translators can localize the workbench without recompiling.
/// </summary>
public static class AppLocaleRegistry
{
    #region Directory Discovery & Listing

    /// <summary>
    /// Returns the user-writable <c>locales</c> directory (portable-aware).
    /// </summary>
    public static string GetUserLocalesDir() =>
        AppPaths.IsPortable
            ? Path.Combine(AppContext.BaseDirectory, "locales")
            : Path.Combine(AppPaths.DataRoot, "locales");

    /// <summary>
    /// Scans bundled and user <c>locales/*.json</c> folders for valid community UI locale files.
    /// </summary>
    public static IReadOnlyList<ExternalLocaleInfo> ListExternalLocales()
    {
        Dictionary<string, ExternalLocaleInfo> found = new(StringComparer.OrdinalIgnoreCase);
        foreach (string dir in GetSearchDirectories())
        {
            if (!Directory.Exists(dir))
                continue;
            foreach (string file in Directory.EnumerateFiles(dir, "*.json"))
            {
                if (file.EndsWith(".template.json", StringComparison.OrdinalIgnoreCase))
                    continue;
                ExternalLocaleInfo? info = TryReadMeta(file);
                if (info is not null)
                    found[info.Code] = info;
            }
        }

        return found.Values.OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Loads the translation dictionary for an external locale code.
    /// </summary>
    public static (ExternalLocaleInfo Meta, Dictionary<string, string> Strings)? LoadExternalLocale(string code)
    {
        ExternalLocaleInfo? target = ListExternalLocales()
            .FirstOrDefault(l => string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase));
        if (target is null || !File.Exists(target.FilePath))
            return null;

        Dictionary<string, string> strings = ParseStringsMap(target.FilePath);
        return (target, strings);
    }

    /// <summary>
    /// Writes a clean starter translation template into the user <c>locales</c> folder.
    /// </summary>
    public static string ExportTemplate(Dictionary<string, string> baseStrings)
    {
        string dir = GetUserLocalesDir();
        Directory.CreateDirectory(dir);
        string outPath = Path.Combine(dir, "en.template.json");

        var payload = new
        {
            _meta = new
            {
                code = "xx",
                name = "Your Language (English Name)",
                nativeName = "Native Name",
                author = "Community Translator",
                instructions = "Copy this file to <code>.json (e.g. fr.json, de.json, pt-BR.json, ja.json), set _meta fields, translate values under 'strings', and keep {placeholders} intact."
            },
            strings = baseStrings
        };

        File.WriteAllText(outPath, JsonSerializer.Serialize(payload, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        }));
        return outPath;
    }

    /// <summary>
    /// Validates and installs a community locale JSON file into the user <c>locales</c> folder.
    /// </summary>
    public static ExternalLocaleInfo InstallLocaleFile(string sourcePath)
    {
        ExternalLocaleInfo meta = TryReadMeta(sourcePath)
            ?? throw new InvalidDataException("Invalid locale JSON. Expected { \"_meta\": { \"code\": \"...\", \"name\": \"...\" }, \"strings\": { ... } }.");

        string dir = GetUserLocalesDir();
        Directory.CreateDirectory(dir);
        string safeFile = $"{SanitizeCode(meta.Code)}.json";
        string destPath = Path.Combine(dir, safeFile);
        File.Copy(sourcePath, destPath, overwrite: true);
        return meta with { FilePath = destPath };
    }

    #endregion

    #region Private Parsers

    private static IEnumerable<string> GetSearchDirectories()
    {
        yield return Path.Combine(AppContext.BaseDirectory, "locales");
        string userDir = GetUserLocalesDir();
        if (!string.Equals(userDir, Path.Combine(AppContext.BaseDirectory, "locales"), StringComparison.OrdinalIgnoreCase))
            yield return userDir;
    }

    private static ExternalLocaleInfo? TryReadMeta(string filePath)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(filePath));
            JsonElement root = doc.RootElement;
            if (!root.TryGetProperty("strings", out JsonElement strEl) || strEl.ValueKind != JsonValueKind.Object)
                return null;

            string fallbackCode = Path.GetFileNameWithoutExtension(filePath);
            string code = fallbackCode, name = fallbackCode, nativeName = fallbackCode, author = string.Empty;
            if (root.TryGetProperty("_meta", out JsonElement meta) && meta.ValueKind == JsonValueKind.Object)
            {
                code = ReadStr(meta, "code", fallbackCode);
                name = ReadStr(meta, "name", code);
                nativeName = ReadStr(meta, "nativeName", name);
                author = ReadStr(meta, "author", string.Empty);
            }

            int count = strEl.EnumerateObject().Count(p => p.Value.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(p.Value.GetString()));
            return new ExternalLocaleInfo(code, name, nativeName, author, count, Path.GetFullPath(filePath));
        }
        catch
        {
            return null;
        }
    }

    private static Dictionary<string, string> ParseStringsMap(string filePath)
    {
        Dictionary<string, string> map = new(StringComparer.Ordinal);
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(filePath));
        if (!doc.RootElement.TryGetProperty("strings", out JsonElement strEl) || strEl.ValueKind != JsonValueKind.Object)
            return map;

        foreach (JsonProperty prop in strEl.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.String)
                map[prop.Name] = prop.Value.GetString() ?? string.Empty;
        }
        return map;
    }

    private static string ReadStr(JsonElement el, string prop, string fallback) =>
        el.TryGetProperty(prop, out JsonElement val) && val.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(val.GetString())
            ? val.GetString()!.Trim()
            : fallback;

    private static string SanitizeCode(string code) =>
        new string(code.Trim().Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());

    #endregion
}
