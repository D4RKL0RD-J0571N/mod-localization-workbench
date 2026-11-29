using System.IO;
using System.Text;
using System.Text.Json;
using ModTranslator.Domain.Operations;

namespace ModTranslator.Host.Desktop;

/// <summary>
/// Manages shareable Replacement Matrix presets stored in the external <c>rules/*.json</c> community folder.
/// </summary>
internal static class RulesPresetStore
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    /// <summary>Returns the user-writable <c>rules/</c> directory, seeding a starter preset if empty.</summary>
    public static string GetRulesDir()
    {
        string dir = AppPaths.IsPortable
            ? Path.Combine(AppContext.BaseDirectory, "rules")
            : Path.Combine(AppPaths.DataRoot, "rules");
        Directory.CreateDirectory(dir);
        EnsureStarterPreset(dir);
        return dir;
    }

    /// <summary>Lists all valid <see cref="ReplacementMatrixPreset"/> JSON files in <c>rules/</c>.</summary>
    public static IReadOnlyList<ReplacementMatrixPreset> ListPresets()
    {
        string dir = GetRulesDir();
        List<ReplacementMatrixPreset> list = [];
        foreach (string file in Directory.EnumerateFiles(dir, "*.json", SearchOption.TopDirectoryOnly).OrderBy(Path.GetFileName))
        {
            try
            {
                ReplacementMatrixPreset? parsed = JsonSerializer.Deserialize<ReplacementMatrixPreset>(File.ReadAllText(file, Encoding.UTF8), JsonOpts);
                if (parsed is not null && !string.IsNullOrWhiteSpace(parsed.PresetId))
                    list.Add(parsed);
            }
            catch
            {
                // Skip malformed preset files gracefully.
            }
        }

        return list;
    }

    /// <summary>Saves or updates a <see cref="ReplacementMatrixPreset"/> inside <c>rules/&lt;presetId&gt;.json</c>.</summary>
    public static ReplacementMatrixPreset SavePreset(ReplacementMatrixPreset preset)
    {
        string safeId = SanitizeId(string.IsNullOrWhiteSpace(preset.PresetId) ? preset.DisplayName : preset.PresetId);
        ReplacementMatrixPreset normalized = preset with { PresetId = safeId };
        string path = Path.Combine(GetRulesDir(), $"{safeId}.json");
        File.WriteAllText(path, JsonSerializer.Serialize(normalized, JsonOpts), new UTF8Encoding(false));
        return normalized;
    }

    /// <summary>Imports a community <c>.json</c> matrix preset into <c>rules/</c>.</summary>
    public static ReplacementMatrixPreset ImportPresetFile(string sourcePath)
    {
        ReplacementMatrixPreset parsed = JsonSerializer.Deserialize<ReplacementMatrixPreset>(File.ReadAllText(sourcePath, Encoding.UTF8), JsonOpts)
            ?? throw new InvalidDataException($"Invalid replacement matrix preset: {sourcePath}");
        return SavePreset(parsed);
    }

    private static void EnsureStarterPreset(string dir)
    {
        if (Directory.EnumerateFiles(dir, "*.json", SearchOption.TopDirectoryOnly).Any())
            return;

        ReplacementMatrixPreset starter = new(
            "typography-cleanup",
            "Typography & Whitespace Cleanup",
            "Normalizes double spaces, ellipsis spacing, and straight quote edge cases across translated text.",
            "Built-in",
            [
                new ReplacementMatrixRule("Collapse double spaces", true, "  +", " ", IsRegex: true, CaseSensitive: false, DomainFilter: "ALL"),
                new ReplacementMatrixRule("Normalize ellipsis", true, "\\.\\.\\.\\s+", "... ", IsRegex: true, CaseSensitive: false, DomainFilter: "ALL"),
                new ReplacementMatrixRule("Remove space before punctuation", true, " ([.,;:!?])", "$1", IsRegex: true, CaseSensitive: false, DomainFilter: "ALL")
            ]);
        File.WriteAllText(Path.Combine(dir, "typography-cleanup.json"), JsonSerializer.Serialize(starter, JsonOpts), new UTF8Encoding(false));
    }

    private static string SanitizeId(string raw)
    {
        string cleaned = new(raw.Trim().ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) || c == '-' ? c : '-').ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? $"preset-{DateTime.UtcNow:yyyyMMddHHmmss}" : cleaned.Trim('-');
    }
}
