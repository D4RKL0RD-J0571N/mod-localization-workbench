using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ModTranslator.Binary.Bethesda.Config;
using ModTranslator.Binary.Bethesda.Esp;
using ModTranslator.Binary.Bethesda.Pex;
using ModTranslator.Binary.Bethesda.Plugins;
using ModTranslator.Domain.Dictionaries;
using ModTranslator.Domain.Models;
using ModTranslator.Domain.Operations;
using ModTranslator.Domain.Plugins;
using ModTranslator.Formats.Exchange;
using ModTranslator.Formats.Exchange.Formats;
using ModTranslator.Persistence.Sqlite;
using ModTranslator.Persistence.Sqlite.Dictionaries;

namespace ModTranslator.Host.Desktop.Rpc;

public sealed partial class JsonRpcDispatcher
{
    #region Consistency Auditor, Replacement Matrix, BSA Browser, & Rereading RPCs

    private void EmitProgress(string jobId, string phase, int current, int total, string message)
    {
        string payload = JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0",
            method = "host.progress",
            @params = new { jobId, phase, current, total, message }
        }, JsonOpts);
        _emitNotification(payload);
    }

    private object RunConsistencyAudit(JsonElement p)
    {
        LocProjStore store = RequireStore();
        string branchSlug = GetString(p, "branchSlug");
        bool includeBaseDict = !p.TryGetProperty("includeBaseDictionary", out var bEl) || bEl.GetBoolean();
        StackedDictionarySnapshot? snap = includeBaseDict ? _dictRegistry.GetOrBuildSnapshot() : null;
        return store.AuditBranchConsistency(branchSlug, snap is { LoadedDictionaryCount: > 0 } ? snap : null);
    }

    private object UnifyConsistencyConflict(JsonElement p)
    {
        LocProjStore store = RequireStore();
        string branchSlug = GetString(p, "branchSlug");
        string chosen = GetString(p, "chosenTargetText");
        bool approve = p.TryGetProperty("approve", out var aEl) && aEl.GetBoolean();
        List<long> ids = p.TryGetProperty("unitIds", out var arr)
            ? arr.EnumerateArray().Select(e => e.GetInt64()).ToList()
            : [];

        (int updated, int skippedLocked) = store.UnifyConsistencyConflict(branchSlug, ids, chosen, approve);
        return new { updatedCount = updated, skippedLockedCount = skippedLocked, project = store.GetProjectSummary() };
    }

    private object ListMatrixPresets() => new
    {
        rulesDir = RulesPresetStore.GetRulesDir(),
        presets = RulesPresetStore.ListPresets()
    };

    private object SaveMatrixPreset(JsonElement p)
    {
        ReplacementMatrixPreset preset = Deserialize<ReplacementMatrixPreset>(p);
        ReplacementMatrixPreset saved = RulesPresetStore.SavePreset(preset);
        return new { saved, state = ListMatrixPresets() };
    }

    private object ExportMatrixPreset(JsonElement p)
    {
        ReplacementMatrixPreset preset = Deserialize<ReplacementMatrixPreset>(p);
        string presetName = string.IsNullOrWhiteSpace(preset.PresetId) ? "matrix" : preset.PresetId;
        string? outPath = RunFileDialog(true, "Replacement Matrix Preset (*.json)|*.json", $"{presetName}.json");
        if (string.IsNullOrEmpty(outPath)) return new { cancelled = true };
        File.WriteAllText(outPath, JsonSerializer.Serialize(preset, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true }), new UTF8Encoding(false));
        return new { cancelled = false, path = Path.GetFullPath(outPath) };
    }

    private object ImportMatrixPreset()
    {
        string? srcPath = RunFileDialog(false, "Replacement Matrix Preset (*.json)|*.json");
        if (string.IsNullOrEmpty(srcPath)) return new { cancelled = true };
        ReplacementMatrixPreset imported = RulesPresetStore.ImportPresetFile(srcPath);
        return new { cancelled = false, imported, state = ListMatrixPresets() };
    }

    private object ApplyReplacementMatrix(JsonElement p)
    {
        LocProjStore store = RequireStore();
        string branchSlug = GetString(p, "branchSlug");
        bool dryRun = p.TryGetProperty("dryRun", out var dEl) && dEl.GetBoolean();
        bool allowApproved = p.TryGetProperty("allowEditApproved", out var aEl) && aEl.GetBoolean();
        ReplacementMatrixPreset preset = Deserialize<ReplacementMatrixPreset>(p.GetProperty("preset"));
        List<long>? selectedIds = p.TryGetProperty("selectedIds", out var sEl) && sEl.ValueKind == JsonValueKind.Array
            ? sEl.EnumerateArray().Select(e => e.GetInt64()).ToList()
            : null;

        ReplacementMatrixResult result = store.ApplyReplacementMatrix(branchSlug, preset, dryRun, selectedIds, allowApproved);
        return new { result, project = store.GetProjectSummary() };
    }

    private object PickAndListBsaArchive()
    {
        string? path = RunFileDialog(false, "Bethesda Archive (*.bsa)|*.bsa");
        if (string.IsNullOrEmpty(path)) return new { cancelled = true };
        return ListBsaArchiveEntries(path);
    }

    private object ListBsaArchiveEntries(string bsaPath)
    {
        if (string.IsNullOrWhiteSpace(bsaPath) || !File.Exists(bsaPath))
            throw new FileNotFoundException("BSA archive not found.", bsaPath);

        BsaArchivePlugin plugin = new();
        using IArchiveSession session = plugin.OpenSession(bsaPath);
        List<object> entries = session.ListEntries()
            .OrderBy(e => e.VirtualPath, StringComparer.OrdinalIgnoreCase)
            .Select(e => new
            {
                virtualPath = e.VirtualPath,
                extension = Path.GetExtension(e.VirtualPath).ToLowerInvariant(),
                importable = e.VirtualPath.EndsWith(".pex", StringComparison.OrdinalIgnoreCase) ||
                             e.VirtualPath.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) ||
                             e.VirtualPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
                             e.VirtualPath.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ||
                             e.VirtualPath.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)
            })
            .Cast<object>()
            .ToList();

        return new { cancelled = false, archivePath = Path.GetFullPath(bsaPath), archiveName = Path.GetFileName(bsaPath), totalCount = entries.Count, entries };
    }

    private async Task<object> ImportBsaEntriesAsync(JsonElement p)
    {
        LocProjStore store = RequireStore();
        string branchSlug = GetString(p, "branchSlug");
        string bsaPath = GetString(p, "archivePath");
        List<string> paths = p.TryGetProperty("virtualPaths", out var arr)
            ? arr.EnumerateArray().Select(e => e.GetString() ?? string.Empty).Where(s => s.Length > 0).ToList()
            : [];
        if (paths.Count == 0)
            return new { importedFiles = 0, added = 0, assetsAdded = 0 };

        long branchId = store.GetProjectSummary().Branches.First(b => b.BranchSlug == branchSlug).BranchId;
        string jobId = $"bsa-{DateTime.UtcNow:HHmmss}";
        int addedUnits = 0, importedFiles = 0, assetsAdded = 0;

        BsaArchivePlugin plugin = new();
        using IArchiveSession session = plugin.OpenSession(bsaPath);
        string tempRoot = Path.Combine(Path.GetTempPath(), $"mt_bsa_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            for (int i = 0; i < paths.Count; i++)
            {
                string vp = paths[i];
                EmitProgress(jobId, "bsa-import", i + 1, paths.Count, $"Extracting {vp}");
                byte[] bytes = session.ReadEntryBytes(vp);
                string ext = Path.GetExtension(vp).ToLowerInvariant();

                if (ext == ".dds")
                {
                    string sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
                    store.UpsertAssetTask(branchId, vp, "DDS_TEXTURE", sha, string.Empty, string.Empty, "PENDING_TRANSCRIPTION", $"Extracted from {Path.GetFileName(bsaPath)}");
                    assetsAdded++;
                    importedFiles++;
                    continue;
                }

                string tempFile = Path.Combine(tempRoot, Path.GetFileName(vp));
                await File.WriteAllBytesAsync(tempFile, bytes);
                (int added, _, _, _) = await ImportExtendedOrBethesdaFileAsync(store, branchId, tempFile, vp);
                addedUnits += added;
                importedFiles++;
            }
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { /* ignore */ }
        }

        EmitProgress(jobId, "done", paths.Count, paths.Count, $"Imported {importedFiles} archive entries.");
        return new { importedFiles, added = addedUnits, assetsAdded, project = store.GetProjectSummary() };
    }

    private object LoadRereadingReferenceFile(JsonElement p)
    {
        LocProjStore store = RequireStore();
        string branchSlug = GetString(p, "branchSlug");
        string? filePath = GetString(p, "filePath");
        if (string.IsNullOrWhiteSpace(filePath))
        {
            filePath = RunFileDialog(false, "Reference Translation (*.esp;*.esm;*.esl;*.json;*.tsv;*.locproj)|*.esp;*.esm;*.esl;*.json;*.tsv;*.locproj");
            if (string.IsNullOrEmpty(filePath)) return new { cancelled = true };
        }

        Dictionary<string, string> byKey = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string> bySrc = new(StringComparer.Ordinal);
        string ext = Path.GetExtension(filePath).ToLowerInvariant();

        if (ext is ".esp" or ".esm" or ".esl")
        {
            EspExtractionBundle extBundle = EspUnitExtractor.Extract(EspTlvReader.ReadFile(filePath), SubrecordRegistry.LoadFromFile());
            foreach (ExtractedTranslationUnit u in extBundle.Units)
                if (!string.IsNullOrWhiteSpace(u.SourceText)) byKey[u.StableUnitKey] = u.SourceText;
        }
        else if (ext == ".json" && DsdJsonImporter.IsDsdJsonFile(filePath))
        {
            foreach (DsdImportedEntry entry in DsdJsonImporter.ReadFile(filePath))
                if (!string.IsNullOrWhiteSpace(entry.TranslatedText)) byKey[entry.StableUnitKey] = entry.TranslatedText;
        }
        else if (ext == ".locproj")
        {
            using LocProjStore other = new(filePath);
            string otherBranch = other.GetProjectSummary().Branches.FirstOrDefault()?.BranchSlug ?? string.Empty;
            if (!string.IsNullOrEmpty(otherBranch))
            {
                foreach (TranslationUnitRowDto r in other.QueryUnitsPage(new UnitQueryFilter(otherBranch, 0, 500_000)).Rows)
                {
                    if (string.IsNullOrWhiteSpace(r.TargetText)) continue;
                    byKey[r.StableUnitKey] = r.TargetText;
                    string norm = StructuralNormalizer.NormalizeText(r.SourceText);
                    if (!string.IsNullOrEmpty(norm)) bySrc[norm] = r.TargetText;
                }
            }
        }
        else if (ext == ".tsv")
        {
            foreach (string line in File.ReadLines(filePath, Encoding.UTF8).Skip(1))
            {
                string[] cols = line.Split('\t');
                if (cols.Length >= 3 && !string.IsNullOrWhiteSpace(cols[2]))
                {
                    byKey[cols[0]] = cols[2];
                    string norm = StructuralNormalizer.NormalizeText(cols[1]);
                    if (!string.IsNullOrEmpty(norm)) bySrc[norm] = cols[2];
                }
            }
        }

        int loadedCount = store.LoadRereadingReference(branchSlug, byKey, bySrc);
        return new { cancelled = false, fileName = Path.GetFileName(filePath), loadedCount };
    }

    private object ClearRereadingReference(JsonElement p)
    {
        RequireStore().ClearRereadingReference(GetString(p, "branchSlug"));
        return new { cleared = true };
    }

    private object AdoptRereadingText(JsonElement p)
    {
        LocProjStore store = RequireStore();
        string branchSlug = GetString(p, "branchSlug");
        long unitId = p.GetProperty("unitId").GetInt64();
        bool approve = p.TryGetProperty("approve", out var aEl) && aEl.GetBoolean();
        return store.AdoptRereadingText(branchSlug, unitId, approve);
    }

    internal static async Task<(int Added, int Unchanged, int Modified, int Removed)> ImportExtendedOrBethesdaFileAsync(
        LocProjStore store,
        long branchId,
        string filePath,
        string? customRelativePath = null)
    {
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        if (ext is ".xml" or ".json")
        {
            if (ext == ".json" && DsdJsonImporter.IsDsdJsonFile(filePath))
            {
                IReadOnlyList<DsdImportedEntry> entries = DsdJsonImporter.ReadFile(filePath);
                string branchSlug = store.GetProjectSummary().Branches.First(b => b.BranchId == branchId).BranchSlug;
                Dictionary<string, string> byKey = entries.ToDictionary(e => e.StableUnitKey, e => e.TranslatedText, StringComparer.OrdinalIgnoreCase);
                int matched = store.LoadRereadingReference(branchSlug, byKey);
                return (matched, 0, 0, 0);
            }

            byte[] head = File.ReadAllBytes(filePath).Take(1024).ToArray();
            FomodXmlFormatPlugin fomod = new();
            IGameFormatPlugin plugin = fomod.CanHandle(filePath, head) ? fomod : new StructuredJsonXmlFormatPlugin();
            FormatExtractionResult extracted = await plugin.ExtractAsync(filePath, new FormatReadOptions());
            byte[] raw = File.ReadAllBytes(filePath);
            string sha = Convert.ToHexStringLower(SHA256.HashData(raw));
            return store.ImportContainerBundle(
                branchId,
                customRelativePath ?? extracted.ContainerRelativePath,
                extracted.ContainerKind,
                raw.Length,
                sha,
                null,
                [],
                extracted.Units,
                extracted.ContextEntities,
                extracted.ContextEdges,
                filePath);
        }

        return ImportContainerFile(store, branchId, filePath);
    }

    #endregion
}
