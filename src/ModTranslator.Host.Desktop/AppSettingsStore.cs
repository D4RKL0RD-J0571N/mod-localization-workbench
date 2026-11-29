using System.IO;
using System.Text.Json;

namespace ModTranslator.Host.Desktop;

/// <summary>
/// Persisted user preferences covering UI language, visual theme, colors, fonts, grid density, and first-run tips.
/// </summary>
public sealed record AppUserSettings(
    string UiLanguage = "en",
    string Theme = "dark",
    string AccentColor = "#3b82f6",
    string UiFontFamily = "system",
    string MonoFontFamily = "cascadia",
    int UiFontSizePx = 13,
    int EditorFontSizePx = 13,
    int GridRowHeightPx = 32,
    string DefaultSourceLocale = "en",
    string DefaultTargetLocale = "es",
    int DefaultPageSize = 200,
    bool DefaultAutoPropagate = false,
    bool DefaultShowQuickFilters = false,
    bool ShowTutorialOnStartup = true,
    IReadOnlyList<string>? VoiceSearchRoots = null)
{
    public static AppUserSettings Defaults => new();
}

/// <summary>
/// Reads and writes <c>settings.json</c> inside <see cref="AppPaths.DataRoot"/> (portable-aware).
/// </summary>
public static class AppSettingsStore
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    #region Public API

    /// <summary>
    /// Loads persisted settings or returns safe defaults if missing or malformed.
    /// </summary>
    public static AppUserSettings Load()
    {
        string file = GetSettingsPath();
        if (!File.Exists(file))
            return AppUserSettings.Defaults;

        try
        {
            AppUserSettings? parsed = JsonSerializer.Deserialize<AppUserSettings>(File.ReadAllText(file), JsonOpts);
            return Sanitize(parsed ?? AppUserSettings.Defaults);
        }
        catch
        {
            return AppUserSettings.Defaults;
        }
    }

    /// <summary>
    /// Validates and persists user settings to <c>settings.json</c>.
    /// </summary>
    public static AppUserSettings Save(AppUserSettings settings)
    {
        AppUserSettings clean = Sanitize(settings);
        Directory.CreateDirectory(AppPaths.DataRoot);
        File.WriteAllText(GetSettingsPath(), JsonSerializer.Serialize(clean, JsonOpts));
        return clean;
    }

    /// <summary>
    /// Resets preferences to factory defaults and persists them.
    /// </summary>
    public static AppUserSettings Reset() => Save(AppUserSettings.Defaults);

    #endregion

    #region Validation Helpers

    private static string GetSettingsPath() => Path.Combine(AppPaths.DataRoot, "settings.json");

    private static AppUserSettings Sanitize(AppUserSettings s)
    {
        string theme = s.Theme is "dark" or "paper" or "nordic" or "obsidian" or "parchment" ? s.Theme : "dark";
        string accent = IsHexColor(s.AccentColor) ? s.AccentColor : "#3b82f6";
        string uiFont = s.UiFontFamily is "system" or "inter" or "serif" or "readable" ? s.UiFontFamily : "system";
        string monoFont = s.MonoFontFamily is "cascadia" or "jetbrains" or "consolas" or "fira" ? s.MonoFontFamily : "cascadia";
        int pageSize = s.DefaultPageSize is 100 or 200 or 500 ? s.DefaultPageSize : 200;

        return s with
        {
            UiLanguage = string.IsNullOrWhiteSpace(s.UiLanguage) ? "en" : s.UiLanguage.Trim(),
            Theme = theme,
            AccentColor = accent,
            UiFontFamily = uiFont,
            MonoFontFamily = monoFont,
            UiFontSizePx = Math.Clamp(s.UiFontSizePx, 11, 16),
            EditorFontSizePx = Math.Clamp(s.EditorFontSizePx, 12, 18),
            GridRowHeightPx = Math.Clamp(s.GridRowHeightPx, 26, 42),
            DefaultSourceLocale = string.IsNullOrWhiteSpace(s.DefaultSourceLocale) ? "en" : s.DefaultSourceLocale.Trim(),
            DefaultTargetLocale = string.IsNullOrWhiteSpace(s.DefaultTargetLocale) ? "es" : s.DefaultTargetLocale.Trim(),
            DefaultPageSize = pageSize,
            VoiceSearchRoots = (s.VoiceSearchRoots ?? [])
                .Where(r => !string.IsNullOrWhiteSpace(r))
                .Select(r => r.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(16)
                .ToList()
        };
    }

    private static bool IsHexColor(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length == 7 && value[0] == '#' && value[1..].All(Uri.IsHexDigit);

    #endregion
}
