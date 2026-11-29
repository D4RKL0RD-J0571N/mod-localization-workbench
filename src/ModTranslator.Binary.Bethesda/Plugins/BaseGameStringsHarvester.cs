using System.Security.Cryptography;
using System.Text;
using ModTranslator.Binary.Bethesda.Config;
using ModTranslator.Binary.Bethesda.Esp;
using ModTranslator.Binary.Bethesda.Strings;
using ModTranslator.Domain.Dictionaries;
using ModTranslator.Domain.Models;
using ModTranslator.Domain.Plugins;

namespace ModTranslator.Binary.Bethesda.Plugins;

/// <summary>Result bundle produced by <see cref="BaseGameStringsHarvester"/> for one plugin container.</summary>
public sealed record HarvestedPluginDictionaryBatch(
    string PluginName,
    string SourceSha256,
    IReadOnlyList<DictionaryEntryInput> Entries);

/// <summary>
/// 1-click base-game, DLC, and Creation Club harvester reading localized <c>.STRINGS/.DLSTRINGS/.ILSTRINGS</c>
/// directly from loose <c>Strings/</c> folders or inside <c>.BSA</c> archives and ALWAYS resolving each record's
/// canonical master <see cref="FormKey"/> against the plugin's <c>TES4:MAST</c> table.
/// </summary>
public sealed class BaseGameStringsHarvester
{
    #region Locale Mapping & Dependencies

    private static readonly Dictionary<string, string> IsoToBethesdaSuffix = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = "english",
        ["es"] = "spanish",
        ["es-es"] = "spanish",
        ["es-419"] = "spanish",
        ["fr"] = "french",
        ["de"] = "german",
        ["it"] = "italian",
        ["pl"] = "polish",
        ["ru"] = "russian",
        ["ja"] = "japanese",
        ["zh"] = "chinese",
        ["zh-cn"] = "chinese",
        ["zh-tw"] = "tchinese",
        ["ko"] = "korean",
        ["pt"] = "portuguese",
        ["pt-br"] = "portuguese"
    };

    private readonly IArchivePlugin _archivePlugin;

    public BaseGameStringsHarvester(IArchivePlugin? archivePlugin = null)
    {
        _archivePlugin = archivePlugin ?? new BsaArchivePlugin();
    }

    /// <summary>Maps an ISO locale code (e.g. <c>en</c>, <c>es</c>) to Bethesda's string-table language suffix.</summary>
    public static string ToBethesdaSuffix(string localeOrSuffix) =>
        IsoToBethesdaSuffix.TryGetValue(localeOrSuffix.Trim(), out string? mapped)
            ? mapped
            : localeOrSuffix.Trim().ToLowerInvariant();

    #endregion

    #region Data Folder & Plugin Pair Harvesting

    /// <summary>
    /// Scans a Bethesda <c>Data/</c> directory (and optional second directory holding target-language strings/BSAs),
    /// harvesting aligned source/target dictionary entries with canonical master <c>FormKey</c>s.
    /// </summary>
    public IReadOnlyList<HarvestedPluginDictionaryBatch> HarvestFromDataDirectory(
        string dataDirectory,
        string sourceLocale,
        string targetLocale,
        SubrecordRegistry? registry = null,
        string? targetStringsOrDataDirectory = null,
        bool includeCreationClub = true,
        IReadOnlyList<string>? extraPluginPaths = null,
        IProgress<IngestionProgress>? progress = null)
    {
        if (!Directory.Exists(dataDirectory))
            throw new DirectoryNotFoundException($"Game Data directory not found: {dataDirectory}");

        SubrecordRegistry reg = registry ?? SubrecordRegistry.LoadFromFile();
        string srcSuffix = ToBethesdaSuffix(sourceLocale);
        string dstSuffix = ToBethesdaSuffix(targetLocale);

        List<string> plugins = DiscoverOrderedPlugins(dataDirectory, reg.BaseMasterNames, includeCreationClub, extraPluginPaths);
        List<IArchiveSession> srcArchives = OpenCandidateArchives(dataDirectory);
        List<IArchiveSession> dstArchives = !string.IsNullOrWhiteSpace(targetStringsOrDataDirectory) &&
                                            Directory.Exists(targetStringsOrDataDirectory) &&
                                            !PathsEqual(dataDirectory, targetStringsOrDataDirectory)
            ? OpenCandidateArchives(targetStringsOrDataDirectory)
            : srcArchives;

        try
        {
            List<HarvestedPluginDictionaryBatch> results = [];
            for (int i = 0; i < plugins.Count; i++)
            {
                string pluginPath = plugins[i];
                string fileName = Path.GetFileName(pluginPath);
                progress?.Report(new IngestionProgress("harvest", i + 1, plugins.Count, $"Harvesting {fileName}"));

                HarvestedPluginDictionaryBatch? batch = HarvestSingleLocalizedPlugin(
                    pluginPath,
                    dataDirectory,
                    targetStringsOrDataDirectory ?? dataDirectory,
                    srcSuffix,
                    dstSuffix,
                    srcArchives,
                    dstArchives,
                    reg);

                if (batch is not null && batch.Entries.Count > 0)
                    results.Add(batch);
            }

            return results;
        }
        finally
        {
            foreach (IArchiveSession s in srcArchives) s.Dispose();
            if (!ReferenceEquals(dstArchives, srcArchives))
            {
                foreach (IArchiveSession s in dstArchives) s.Dispose();
            }
        }
    }

    /// <summary>
    /// Harvests one localized <c>.esm/.esp/.esl</c> against explicit source and target <see cref="StringsLookupSet"/> tables.
    /// Always resolves every record's <c>FormKey</c> via <c>TES4:MAST</c> so overrides retain their true master plugin name.
    /// </summary>
    public static HarvestedPluginDictionaryBatch HarvestLocalizedPluginWithTables(
        string pluginPath,
        StringsLookupSet sourceStrings,
        StringsLookupSet targetStrings,
        SubrecordRegistry? registry = null,
        double qualityWeight = 1.0)
    {
        SubrecordRegistry reg = registry ?? SubrecordRegistry.LoadFromFile();
        EspPluginDocument doc = EspTlvReader.ReadFile(pluginPath);
        EspExtractionBundle srcBundle = EspUnitExtractor.Extract(doc, reg, sourceStrings);
        EspExtractionBundle dstBundle = EspUnitExtractor.Extract(doc, reg, targetStrings);
        IReadOnlyList<DictionaryEntryInput> entries = AlignExtractedBundles(srcBundle, dstBundle, reg, qualityWeight);
        return new HarvestedPluginDictionaryBatch(doc.FileName, ComputeFileSha256(pluginPath), entries);
    }

    /// <summary>
    /// Harvests aligned entries from two separate non-localized plugins (e.g. English <c>.esp</c> + translated <c>.esp</c>)
    /// while resolving every override record to its canonical master <c>FormKey</c> via <c>TES4:MAST</c>.
    /// </summary>
    public static HarvestedPluginDictionaryBatch HarvestPluginPair(
        string sourcePluginPath,
        string translatedPluginPath,
        SubrecordRegistry? registry = null,
        double qualityWeight = 0.92)
    {
        SubrecordRegistry reg = registry ?? SubrecordRegistry.LoadFromFile();
        EspPluginDocument srcDoc = EspTlvReader.ReadFile(sourcePluginPath);
        EspPluginDocument dstDoc = EspTlvReader.ReadFile(translatedPluginPath);
        EspExtractionBundle srcBundle = EspUnitExtractor.Extract(srcDoc, reg);
        EspExtractionBundle dstBundle = EspUnitExtractor.Extract(dstDoc, reg);
        IReadOnlyList<DictionaryEntryInput> entries = AlignExtractedBundles(srcBundle, dstBundle, reg, qualityWeight);
        return new HarvestedPluginDictionaryBatch(srcDoc.FileName, ComputeFileSha256(sourcePluginPath), entries);
    }

    #endregion

    #region Private Resolution Helpers

    private static HarvestedPluginDictionaryBatch? HarvestSingleLocalizedPlugin(
        string pluginPath,
        string srcRootDir,
        string dstRootDir,
        string srcSuffix,
        string dstSuffix,
        IReadOnlyList<IArchiveSession> srcArchives,
        IReadOnlyList<IArchiveSession> dstArchives,
        SubrecordRegistry registry)
    {
        string stem = Path.GetFileNameWithoutExtension(pluginPath);
        StringsLookupSet srcStrings = LoadStringsSet(stem, srcSuffix, srcRootDir, srcArchives, registry);
        StringsLookupSet dstStrings = LoadStringsSet(stem, dstSuffix, dstRootDir, dstArchives, registry);

        if (IsEmpty(srcStrings) || IsEmpty(dstStrings))
            return null;

        return HarvestLocalizedPluginWithTables(pluginPath, srcStrings, dstStrings, registry, qualityWeight: 1.0);
    }

    private static IReadOnlyList<DictionaryEntryInput> AlignExtractedBundles(
        EspExtractionBundle srcBundle,
        EspExtractionBundle dstBundle,
        SubrecordRegistry registry,
        double qualityWeight)
    {
        Dictionary<string, ExtractedTranslationUnit> dstByKey = dstBundle.Units
            .GroupBy(u => u.StableUnitKey, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        List<DictionaryEntryInput> entries = [];
        foreach (ExtractedTranslationUnit src in srcBundle.Units)
        {
            if (string.IsNullOrWhiteSpace(src.SourceText) || src.RecordSig == "TES4")
                continue;

            if (!dstByKey.TryGetValue(src.StableUnitKey, out ExtractedTranslationUnit? dst))
                continue;

            if (string.IsNullOrWhiteSpace(dst.SourceText))
                continue;

            SemanticDomain domain = SemanticDomainMapper.Classify(src.RecordSig, src.SubrecordSig, registry.SemanticDomainMap);
            entries.Add(new DictionaryEntryInput(
                src.FormKey,
                src.RecordSig,
                src.SubrecordSig,
                domain,
                src.SourceText,
                dst.SourceText,
                qualityWeight));
        }

        return entries;
    }

    private static StringsLookupSet LoadStringsSet(
        string pluginStem,
        string langSuffix,
        string rootDir,
        IReadOnlyList<IArchiveSession> archives,
        SubrecordRegistry registry)
    {
        return new StringsLookupSet
        {
            Strings = LoadSingleTable(pluginStem, langSuffix, "strings", lengthPrefixed: false, rootDir, archives, registry),
            DlStrings = LoadSingleTable(pluginStem, langSuffix, "dlstrings", lengthPrefixed: true, rootDir, archives, registry),
            IlStrings = LoadSingleTable(pluginStem, langSuffix, "ilstrings", lengthPrefixed: true, rootDir, archives, registry)
        };
    }

    private static Dictionary<uint, string> LoadSingleTable(
        string pluginStem,
        string langSuffix,
        string ext,
        bool lengthPrefixed,
        string rootDir,
        IReadOnlyList<IArchiveSession> archives,
        SubrecordRegistry registry)
    {
        string targetName = $"{pluginStem}_{langSuffix}.{ext}";
        byte[]? bytes = TryReadLooseStringsFile(rootDir, targetName) ?? TryReadFromArchives(archives, targetName);
        if (bytes is null || bytes.Length < 8)
            return [];

        try
        {
            return StringsTableCodec.ReadBytes(bytes, lengthPrefixed, registry.PrimaryEncoding);
        }
        catch (DecoderFallbackException)
        {
            return StringsTableCodec.ReadBytes(bytes, lengthPrefixed, registry.FallbackEncoding);
        }
    }

    private static byte[]? TryReadLooseStringsFile(string rootDir, string fileName)
    {
        string[] candidates =
        [
            Path.Combine(rootDir, "Strings", fileName),
            Path.Combine(rootDir, fileName)
        ];

        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate))
                return File.ReadAllBytes(candidate);
        }

        string stringsSub = Path.Combine(rootDir, "Strings");
        if (Directory.Exists(stringsSub))
        {
            string? match = Directory.EnumerateFiles(stringsSub, "*", SearchOption.TopDirectoryOnly)
                .FirstOrDefault(f => Path.GetFileName(f).Equals(fileName, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
                return File.ReadAllBytes(match);
        }

        return null;
    }

    private static byte[]? TryReadFromArchives(IReadOnlyList<IArchiveSession> archives, string fileName)
    {
        string virtualPath = $"strings\\{fileName}";
        foreach (IArchiveSession archive in archives)
        {
            ArchiveEntryInfo? match = archive.ListEntries()
                .FirstOrDefault(e => e.VirtualPath.Equals(virtualPath, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
                return archive.ReadEntryBytes(match.VirtualPath);
        }

        return null;
    }

    private List<IArchiveSession> OpenCandidateArchives(string dir)
    {
        List<IArchiveSession> sessions = [];
        if (!Directory.Exists(dir))
            return sessions;

        IEnumerable<string> bsaPaths = Directory.EnumerateFiles(dir, "*.bsa", SearchOption.TopDirectoryOnly)
            .OrderByDescending(p => Path.GetFileName(p).Contains("Patch", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(p => Path.GetFileName(p).Contains("Interface", StringComparison.OrdinalIgnoreCase))
            .ThenBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase);

        foreach (string bsa in bsaPaths)
        {
            try
            {
                if (_archivePlugin.CanOpen(bsa, ReadOnlySpan<byte>.Empty))
                    sessions.Add(_archivePlugin.OpenSession(bsa));
            }
            catch
            {
                // Skip unreadable or non-matching archives gracefully.
            }
        }

        return sessions;
    }

    private static List<string> DiscoverOrderedPlugins(
        string dataDir,
        IReadOnlyList<string> baseMasters,
        bool includeCreationClub,
        IReadOnlyList<string>? extraPluginPaths)
    {
        List<string> ordered = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        foreach (string master in baseMasters)
        {
            string candidate = Path.Combine(dataDir, master);
            if (File.Exists(candidate) && seen.Add(Path.GetFullPath(candidate)))
                ordered.Add(candidate);
        }

        if (includeCreationClub)
        {
            foreach (string cc in Directory.EnumerateFiles(dataDir, "cc*.es*", SearchOption.TopDirectoryOnly)
                         .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                if (seen.Add(Path.GetFullPath(cc)))
                    ordered.Add(cc);
            }
        }

        if (extraPluginPaths is not null)
        {
            foreach (string extra in extraPluginPaths)
            {
                if (File.Exists(extra) && seen.Add(Path.GetFullPath(extra)))
                    ordered.Add(extra);
            }
        }

        return ordered;
    }

    private static bool IsEmpty(StringsLookupSet set) =>
        set.Strings.Count == 0 && set.DlStrings.Count == 0 && set.IlStrings.Count == 0;

    private static bool PathsEqual(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    private static string ComputeFileSha256(string path)
    {
        using FileStream fs = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }

    #endregion
}
