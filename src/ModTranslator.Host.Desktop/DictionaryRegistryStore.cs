using System.IO;
using ModTranslator.Domain.Dictionaries;
using ModTranslator.Persistence.Sqlite.Dictionaries;

namespace ModTranslator.Host.Desktop;

/// <summary>Combined dictionary metadata plus active stack rank/toggle surfaced to the UI.</summary>
public sealed record RegisteredDictionaryItem(
    DictionaryMetadataDto Metadata,
    bool Enabled,
    int Priority);

/// <summary>
/// Discovers portable <c>dictionaries/*.locdict</c> files, merges user priority order from <see cref="WorkspaceSessionStore"/>,
/// and caches an in-memory <see cref="StackedDictionarySnapshot"/> for sub-second cascade and N5→N6 queries.
/// </summary>
internal sealed class DictionaryRegistryStore
{
    private readonly object _sync = new();
    private StackedDictionarySnapshot? _cachedSnapshot;
    private string _cacheFingerprint = string.Empty;

    /// <summary>Returns the user-writable <c>dictionaries/</c> folder (portable beside exe, or under AppData).</summary>
    public static string GetDictionariesDir()
    {
        string dir = AppPaths.IsPortable
            ? Path.Combine(AppContext.BaseDirectory, "dictionaries")
            : Path.Combine(AppPaths.DataRoot, "dictionaries");
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>Returns all discovered <c>.locdict</c> files merged with persisted stack order and enabled flags.</summary>
    public IReadOnlyList<RegisteredDictionaryItem> ListDictionaries()
    {
        WorkspaceSessionState session = WorkspaceSessionStore.Load();
        Dictionary<string, ActiveDictionaryRef> savedByPath = (session.ActiveDictionaries ?? [])
            .Where(d => !string.IsNullOrWhiteSpace(d.FilePath))
            .GroupBy(d => Path.GetFullPath(d.FilePath), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        HashSet<string> candidatePaths = new(StringComparer.OrdinalIgnoreCase);
        foreach (string dir in GetDiscoveryDirectories())
        {
            if (!Directory.Exists(dir)) continue;
            foreach (string file in Directory.EnumerateFiles(dir, "*.locdict", SearchOption.TopDirectoryOnly))
                candidatePaths.Add(Path.GetFullPath(file));
        }

        foreach (string savedPath in savedByPath.Keys.Where(File.Exists))
            candidatePaths.Add(savedPath);

        List<RegisteredDictionaryItem> items = [];
        int nextPriority = (savedByPath.Values.Select(v => v.Priority).DefaultIfEmpty(0).Max()) + 1;

        foreach (string path in candidatePaths.OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                using LocDictStore store = LocDictStore.OpenReadOnly(path);
                DictionaryMetadataDto meta = store.GetMetadata();
                bool hasSaved = savedByPath.TryGetValue(path, out ActiveDictionaryRef? saved);
                items.Add(new RegisteredDictionaryItem(
                    meta,
                    Enabled: hasSaved ? saved!.Enabled : true,
                    Priority: hasSaved ? saved!.Priority : nextPriority++));
            }
            catch
            {
                // Skip unreadable or non-locdict SQLite files gracefully.
            }
        }

        return items.OrderBy(i => i.Priority).ThenBy(i => i.Metadata.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Persists stack priority/enabled toggles plus rigor profile and invalidates the in-memory snapshot.</summary>
    public WorkspaceSessionState SaveStackAndRigor(
        IReadOnlyList<ActiveDictionaryRef> stack,
        DictionaryRigorConfig rigor)
    {
        WorkspaceSessionState current = WorkspaceSessionStore.Load();
        WorkspaceSessionState saved = WorkspaceSessionStore.Save(current with
        {
            ActiveDictionaries = stack,
            DictionaryRigor = rigor
        });
        InvalidateCache();
        return saved;
    }

    /// <summary>Returns an up-to-date read-only in-memory <see cref="StackedDictionarySnapshot"/> of enabled dictionaries.</summary>
    public StackedDictionarySnapshot GetOrBuildSnapshot()
    {
        IReadOnlyList<RegisteredDictionaryItem> items = ListDictionaries();
        List<ActiveDictionaryRef> enabled = items
            .Where(i => i.Enabled)
            .Select(i => new ActiveDictionaryRef(i.Metadata.DictId, i.Metadata.FilePath, true, i.Priority, i.Metadata.TierKind))
            .ToList();

        string fp = string.Join('|', enabled.Select(e =>
        {
            long ticks = File.Exists(e.FilePath) ? File.GetLastWriteTimeUtc(e.FilePath).Ticks : 0;
            return $"{e.Priority}:{e.FilePath}:{ticks}";
        }));

        lock (_sync)
        {
            if (_cachedSnapshot is not null && string.Equals(_cacheFingerprint, fp, StringComparison.Ordinal))
                return _cachedSnapshot;

            _cachedSnapshot = StackedDictionarySnapshot.Build(enabled);
            _cacheFingerprint = fp;
            return _cachedSnapshot;
        }
    }

    /// <summary>Clears the cached snapshot after harvesting, importing, or stack changes.</summary>
    public void InvalidateCache()
    {
        lock (_sync)
        {
            _cachedSnapshot = null;
            _cacheFingerprint = string.Empty;
        }
    }

    private static IEnumerable<string> GetDiscoveryDirectories()
    {
        yield return GetDictionariesDir();
        string besideExe = Path.Combine(AppContext.BaseDirectory, "dictionaries");
        if (!string.Equals(besideExe, GetDictionariesDir(), StringComparison.OrdinalIgnoreCase))
            yield return besideExe;
    }
}
