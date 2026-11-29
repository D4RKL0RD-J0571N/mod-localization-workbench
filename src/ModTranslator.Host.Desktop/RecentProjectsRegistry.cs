using System.IO;
using System.Text.Json;

namespace ModTranslator.Host.Desktop;

/// <summary>
/// Persists a lightweight list of recently opened <c>.locproj</c> workspaces inside <see cref="AppPaths.DataRoot"/>.
/// </summary>
public sealed record RecentProjectEntry(
    string Path,
    string Name,
    string SourceLocale,
    string TargetLocale,
    string LastOpenedUtc);

/// <summary>
/// Manages reading, updating, and pruning recent workspace entries (automatically portable when <c>portable.txt</c> exists).
/// </summary>
public static class RecentProjectsRegistry
{
    private const int MaxEntries = 10;
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    #region Public API

    /// <summary>
    /// Returns all existing recent <c>.locproj</c> entries ordered from newest to oldest.
    /// </summary>
    public static IReadOnlyList<RecentProjectEntry> LoadValid()
    {
        string file = GetRegistryPath();
        if (!File.Exists(file))
            return [];

        try
        {
            List<RecentProjectEntry>? parsed = JsonSerializer.Deserialize<List<RecentProjectEntry>>(File.ReadAllText(file), JsonOpts);
            if (parsed is null)
                return [];

            return parsed
                .Where(e => !string.IsNullOrWhiteSpace(e.Path) && File.Exists(e.Path))
                .Take(MaxEntries)
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    /// <summary>
    /// Adds or moves a workspace entry to the top of the recent list.
    /// </summary>
    public static void Record(string dbPath, string name, string sourceLocale, string targetLocale)
    {
        string full = Path.GetFullPath(dbPath);
        List<RecentProjectEntry> next = LoadValid()
            .Where(e => !string.Equals(e.Path, full, StringComparison.OrdinalIgnoreCase))
            .ToList();

        next.Insert(0, new RecentProjectEntry(full, name, sourceLocale, targetLocale, DateTime.UtcNow.ToString("O")));
        SaveEntries(next.Take(MaxEntries).ToList());
    }

    /// <summary>
    /// Removes a workspace path from the recent list without deleting the file on disk.
    /// </summary>
    public static IReadOnlyList<RecentProjectEntry> Remove(string dbPath)
    {
        string full = Path.GetFullPath(dbPath);
        List<RecentProjectEntry> next = LoadValid()
            .Where(e => !string.Equals(e.Path, full, StringComparison.OrdinalIgnoreCase))
            .ToList();
        SaveEntries(next);
        return next;
    }

    #endregion

    #region Persistence Helpers

    private static string GetRegistryPath() => Path.Combine(AppPaths.DataRoot, "recent-projects.json");

    private static void SaveEntries(List<RecentProjectEntry> entries)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataRoot);
            File.WriteAllText(GetRegistryPath(), JsonSerializer.Serialize(entries, JsonOpts));
        }
        catch
        {
            // Non-fatal: failing to write recents should never block opening a workspace.
        }
    }

    #endregion
}
