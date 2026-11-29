using System.IO;
using System.Text.Json;
using ModTranslator.Binary.Bethesda.Config;
using ModTranslator.Binary.Bethesda.Plugins;
using ModTranslator.Domain.Dictionaries;
using ModTranslator.Domain.Models;
using ModTranslator.Persistence.Sqlite;
using ModTranslator.Persistence.Sqlite.Dictionaries;

namespace ModTranslator.Host.Desktop.Rpc;

public sealed partial class JsonRpcDispatcher
{
    #region Dictionary Management & Cascade RPCs

    private object ListDictionariesState()
    {
        WorkspaceSessionState session = WorkspaceSessionStore.Load();
        return new
        {
            dictionariesDir = DictionaryRegistryStore.GetDictionariesDir(),
            dictionaries = _dictRegistry.ListDictionaries(),
            rigor = session.DictionaryRigor ?? DictionaryRigorConfig.Balanced
        };
    }

    private object UpdateDictionaryStack(JsonElement p)
    {
        List<ActiveDictionaryRef> stack = p.TryGetProperty("activeDictionaries", out var arr)
            ? JsonSerializer.Deserialize<List<ActiveDictionaryRef>>(arr.GetRawText(), JsonOpts) ?? []
            : [];
        DictionaryRigorConfig rigor = p.TryGetProperty("rigor", out var rEl)
            ? JsonSerializer.Deserialize<DictionaryRigorConfig>(rEl.GetRawText(), JsonOpts) ?? DictionaryRigorConfig.Balanced
            : WorkspaceSessionStore.Load().DictionaryRigor ?? DictionaryRigorConfig.Balanced;

        _dictRegistry.SaveStackAndRigor(stack, rigor);
        return ListDictionariesState();
    }

    private object HarvestBaseGameDictionary(JsonElement p)
    {
        string dataDir = GetString(p, "dataDirectory");
        if (string.IsNullOrWhiteSpace(dataDir) || !Directory.Exists(dataDir))
            throw new DirectoryNotFoundException("Select a valid Bethesda Data/ directory containing .esm/.bsa/.strings files.");

        string targetStringsDir = GetString(p, "targetStringsDirectory");
        string sourceLocale = string.IsNullOrWhiteSpace(GetString(p, "sourceLocale")) ? "en" : GetString(p, "sourceLocale");
        string targetLocale = string.IsNullOrWhiteSpace(GetString(p, "targetLocale")) ? "es" : GetString(p, "targetLocale");
        string displayName = GetString(p, "displayName");
        bool includeCc = !p.TryGetProperty("includeCreationClub", out var ccEl) || ccEl.GetBoolean();

        string dictId = $"skyrimse-{sourceLocale.ToLowerInvariant()}-{targetLocale.ToLowerInvariant()}-base";
        string outputPath = Path.Combine(DictionaryRegistryStore.GetDictionariesDir(), $"{dictId}.locdict");

        BaseGameStringsHarvester harvester = new();
        SubrecordRegistry registry = SubrecordRegistry.LoadFromFile();
        IReadOnlyList<HarvestedPluginDictionaryBatch> batches = harvester.HarvestFromDataDirectory(
            dataDir,
            sourceLocale,
            targetLocale,
            registry,
            string.IsNullOrWhiteSpace(targetStringsDir) ? null : targetStringsDir,
            includeCc);

        if (batches.Count == 0)
            throw new InvalidOperationException($"No paired {sourceLocale} ↔ {targetLocale} string tables were found in {dataDir}.");

        int totalIngested = 0;
        using (LocDictStore store = LocDictStore.OpenOrCreate(
                   outputPath,
                   dictId,
                   string.IsNullOrWhiteSpace(displayName) ? $"Skyrim SE Base ({sourceLocale.ToUpperInvariant()} → {targetLocale.ToUpperInvariant()})" : displayName,
                   registry.GameId,
                   sourceLocale,
                   targetLocale,
                   DictionaryTierKind.OfficialBase,
                   author: "Base Game Harvester",
                   description: $"Harvested {batches.Count} master/DLC plugin(s) from Data/."))
        {
            for (int i = 0; i < batches.Count; i++)
            {
                HarvestedPluginDictionaryBatch batch = batches[i];
                bool isLast = i == batches.Count - 1;
                totalIngested += store.IngestEntries(batch.PluginName, DictionarySourceKind.BaseGameBsa, batch.SourceSha256, batch.Entries, rebuildIndexes: isLast);
            }

            DictionaryMetadataDto meta = store.GetMetadata();
            _dictRegistry.InvalidateCache();
            return new { pluginsHarvested = batches.Count, entriesIngested = totalIngested, dictionary = meta, state = ListDictionariesState() };
        }
    }

    private object HarvestFromCurrentLocProj(JsonElement p)
    {
        LocProjStore proj = RequireStore();
        ProjectSummaryDto summary = proj.GetProjectSummary();
        string branchSlug = GetString(p, "branchSlug");
        string dictId = string.IsNullOrWhiteSpace(GetString(p, "dictId"))
            ? $"personal-{summary.SourceLocale}-{summary.TargetLocale}".ToLowerInvariant()
            : GetString(p, "dictId");
        string displayName = string.IsNullOrWhiteSpace(GetString(p, "displayName"))
            ? $"Personal Memory ({summary.SourceLocale.ToUpperInvariant()} → {summary.TargetLocale.ToUpperInvariant()})"
            : GetString(p, "displayName");

        string outputPath = Path.Combine(DictionaryRegistryStore.GetDictionariesDir(), $"{dictId}.locdict");
        using LocDictStore dict = LocDictStore.OpenOrCreate(
            outputPath, dictId, displayName, summary.GameId, summary.SourceLocale, summary.TargetLocale, DictionaryTierKind.Personal);
        int written = dict.HarvestApprovedFromLocProj(proj, string.IsNullOrWhiteSpace(branchSlug) ? null : branchSlug);
        DictionaryMetadataDto meta = dict.GetMetadata();
        _dictRegistry.InvalidateCache();
        return new { entriesHarvested = written, dictionary = meta, state = ListDictionariesState() };
    }

    private object ApplyDictionaryCascade(JsonElement p)
    {
        LocProjStore proj = RequireStore();
        string branchSlug = GetString(p, "branchSlug");
        bool dryRun = p.TryGetProperty("dryRun", out var drEl) && drEl.GetBoolean();
        DictionaryRigorConfig rigor = p.TryGetProperty("rigor", out var rEl)
            ? JsonSerializer.Deserialize<DictionaryRigorConfig>(rEl.GetRawText(), JsonOpts) ?? DictionaryRigorConfig.Balanced
            : WorkspaceSessionStore.Load().DictionaryRigor ?? DictionaryRigorConfig.Balanced;

        StackedDictionarySnapshot snapshot = _dictRegistry.GetOrBuildSnapshot();
        StackedDictionaryMatcher matcher = new(snapshot);
        CascadeApplySummary summary = matcher.ApplyCascadeToBranch(proj, branchSlug, rigor, dryRun);
        return new { dryRun, summary, project = proj.GetProjectSummary() };
    }

    private object EvaluateUnitWithDictionaries(JsonElement p)
    {
        long unitId = p.TryGetProperty("unitId", out var idEl) ? idEl.GetInt64() : 0;
        string formKey = GetString(p, "formKey");
        string recSig = GetString(p, "recordSig");
        string subSig = GetString(p, "subrecordSig");
        string sourceText = GetString(p, "sourceText");

        StackedDictionarySnapshot snapshot = _dictRegistry.GetOrBuildSnapshot();
        if (snapshot.LoadedDictionaryCount == 0)
            return new { loadedDictionaries = 0, match = (CascadeMatchResult?)null };

        DictionaryRigorConfig rigor = WorkspaceSessionStore.Load().DictionaryRigor ?? DictionaryRigorConfig.Balanced;
        StackedDictionaryMatcher matcher = new(snapshot);
        CascadeMatchResult match = matcher.EvaluateUnit(unitId, formKey, recSig, subSig, sourceText, rigor);
        return new { loadedDictionaries = snapshot.LoadedDictionaryCount, match };
    }

    private object SearchDictionaryEntries(JsonElement p)
    {
        string filePath = GetString(p, "filePath");
        string query = GetString(p, "query");
        string domainRaw = GetString(p, "domain");
        int limit = p.TryGetProperty("limit", out var lEl) ? Math.Clamp(lEl.GetInt32(), 1, 200) : 50;

        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return new { entries = Array.Empty<PortableDictionaryEntry>() };

        SemanticDomain? domain = string.IsNullOrWhiteSpace(domainRaw) || domainRaw.Equals("all", StringComparison.OrdinalIgnoreCase)
            ? null
            : SemanticDomainMapper.ParseDbValue(domainRaw);

        using LocDictStore store = LocDictStore.OpenReadOnly(filePath);
        return new { entries = store.SearchEntries(query, domain, limit) };
    }

    private object ExportDictionaryFile(JsonElement p)
    {
        string sourceDictPath = GetString(p, "filePath");
        string format = (GetString(p, "format") ?? "json").ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(sourceDictPath) || !File.Exists(sourceDictPath))
            throw new FileNotFoundException("Dictionary file not found.", sourceDictPath);

        string baseName = Path.GetFileNameWithoutExtension(sourceDictPath);
        (string filter, string defaultName) = format switch
        {
            "tsv" => ("Tab-Delimited Table (*.tsv)|*.tsv", $"{baseName}.tsv"),
            "tmx" => ("W3C TMX 1.4b (*.tmx)|*.tmx", $"{baseName}.tmx"),
            _ => ("Portable Dictionary JSON (*.locdict.json)|*.locdict.json", $"{baseName}.locdict.json")
        };

        string? outPath = RunFileDialog(saveMode: true, filter, defaultName);
        if (string.IsNullOrEmpty(outPath))
            return new { cancelled = true };

        using LocDictStore store = LocDictStore.OpenReadOnly(sourceDictPath);
        int count = format switch
        {
            "tsv" => DictionaryInterchangeCodec.ExportToTsv(store, outPath),
            "tmx" => DictionaryInterchangeCodec.ExportToTmx(store, outPath),
            _ => DictionaryInterchangeCodec.ExportToJson(store, outPath)
        };

        return new { cancelled = false, path = Path.GetFullPath(outPath), exportedCount = count };
    }

    private object ImportDictionaryFile()
    {
        string? filePath = RunFileDialog(saveMode: false, "Community Dictionary (*.locdict;*.json;*.tsv;*.tmx)|*.locdict;*.json;*.tsv;*.tmx");
        if (string.IsNullOrEmpty(filePath))
            return new { cancelled = true };

        string dictDir = DictionaryRegistryStore.GetDictionariesDir();
        string ext = Path.GetExtension(filePath).ToLowerInvariant();

        if (ext == ".locdict")
        {
            string destPath = Path.Combine(dictDir, Path.GetFileName(filePath));
            if (!string.Equals(Path.GetFullPath(filePath), Path.GetFullPath(destPath), StringComparison.OrdinalIgnoreCase))
                File.Copy(filePath, destPath, overwrite: true);

            _dictRegistry.InvalidateCache();
            return new { cancelled = false, importedPath = destPath, state = ListDictionariesState() };
        }

        string stem = Path.GetFileNameWithoutExtension(filePath).Replace(".locdict", string.Empty, StringComparison.OrdinalIgnoreCase);
        string targetLocDict = Path.Combine(dictDir, $"{stem}.locdict");
        using LocDictStore store = LocDictStore.OpenOrCreate(targetLocDict, stem.ToLowerInvariant(), stem, tierKind: DictionaryTierKind.Community);
        int imported = ext switch
        {
            ".tsv" => DictionaryInterchangeCodec.ImportFromTsv(store, filePath),
            ".tmx" => DictionaryInterchangeCodec.ImportFromTmx(store, filePath),
            _ => DictionaryInterchangeCodec.ImportFromJson(store, filePath)
        };

        _dictRegistry.InvalidateCache();
        return new { cancelled = false, importedCount = imported, importedPath = targetLocDict, state = ListDictionariesState() };
    }

    #endregion
}
