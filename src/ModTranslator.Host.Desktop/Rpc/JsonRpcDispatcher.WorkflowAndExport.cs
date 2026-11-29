using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using ModTranslator.Binary.Bethesda.Config;
using ModTranslator.Binary.Bethesda.Esp;
using ModTranslator.Domain.Models;
using ModTranslator.Persistence.Sqlite;

namespace ModTranslator.Host.Desktop.Rpc;

public sealed partial class JsonRpcDispatcher
{
    #region Quick Plugin Open, Recent Projects, & File Helpers

    private object OpenProjectByPath(JsonElement p)
    {
        string path = GetString(p, "path");
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            throw new FileNotFoundException("Localization project file not found.", path);

        _store?.Dispose();
        _store = new LocProjStore(path);
        RecordCurrentStoreInRecents();
        return GetInitialState();
    }

    private object PickSingleFile(JsonElement p)
    {
        string kind = GetString(p, "kind").ToLowerInvariant();
        string filter = kind switch
        {
            "plugin" => "Bethesda Plugins (*.esp;*.esm;*.esl)|*.esp;*.esm;*.esl",
            "pex" => "Papyrus Scripts & SkyUI (*.pex;*.txt)|*.pex;*.txt",
            "legacyesp" => "Legacy Translated Plugin (*.esp;*.esm;*.esl)|*.esp;*.esm;*.esl",
            "locproj" => "Localization Project (*.locproj)|*.locproj",
            _ => "Bethesda & Localization Files (*.esp;*.esm;*.esl;*.pex;*.txt)|*.esp;*.esm;*.esl;*.pex;*.txt"
        };

        string? selected = RunFileDialog(false, filter);
        if (string.IsNullOrEmpty(selected))
            return new { cancelled = true };

        return new
        {
            cancelled = false,
            path = selected,
            fileName = Path.GetFileName(selected),
            suggestedLocProjPath = SuggestLocProjPathForPlugin(selected)
        };
    }

    private object PickSaveLocProj(JsonElement p)
    {
        string defaultName = GetString(p, "defaultFileName");
        string? selected = RunFileDialog(true, "Localization Project (*.locproj)|*.locproj", string.IsNullOrWhiteSpace(defaultName) ? "mod-translation.locproj" : defaultName);
        return string.IsNullOrEmpty(selected) ? new { cancelled = true } : new { cancelled = false, path = selected };
    }

    private object QuickStartFromPlugin(JsonElement p)
    {
        string pluginPath = GetString(p, "pluginPath");
        if (string.IsNullOrWhiteSpace(pluginPath) || !File.Exists(pluginPath))
            throw new FileNotFoundException("Selected plugin file does not exist.", pluginPath);

        string name = GetString(p, "projectName").Trim();
        if (string.IsNullOrWhiteSpace(name))
            name = Path.GetFileNameWithoutExtension(pluginPath);

        string srcLocale = NormalizeLocale(GetString(p, "sourceLocale"), "en");
        string dstLocale = NormalizeLocale(GetString(p, "targetLocale"), "es");
        string branchSlug = string.IsNullOrWhiteSpace(GetString(p, "branchSlug")) ? "main" : GetString(p, "branchSlug").Trim();
        string locProjPath = GetString(p, "locProjPath").Trim();
        if (string.IsNullOrWhiteSpace(locProjPath))
            locProjPath = SuggestLocProjPathForPlugin(pluginPath);

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(locProjPath))!);
        if (File.Exists(locProjPath))
            File.Delete(locProjPath);

        _store?.Dispose();
        _store = new LocProjStore(locProjPath);
        string projectId = SanitizeSlug(name);
        _store.EnsureProject(projectId, name, "skyrimse", srcLocale, dstLocale);
        long branchId = _store.EnsureBranch(projectId, branchSlug, branchSlug == "main" ? "Main" : branchSlug, "1.0", isPrimary: true);

        int totalAdded = ImportPrimaryAndExtras(_store, branchId, pluginPath, p);
        int hydrated = HydrateOptionalLegacy(_store, branchId, GetString(p, "legacyEspPath"));
        (int checkedCount, int errors, int warnings) = _store.RunQaAcrossBranch(branchSlug);
        RecordCurrentStoreInRecents();

        return new
        {
            state = GetInitialState(),
            added = totalAdded,
            hydrated,
            checkedCount,
            errors,
            warnings,
            databasePath = _store.DatabasePath
        };
    }

    private object ImportFilesByPath(JsonElement p)
    {
        LocProjStore store = RequireStore();
        string branchSlug = GetString(p, "branchSlug");
        ProjectSummaryDto proj = store.GetProjectSummary();
        long branchId = proj.Branches.First(b => b.BranchSlug == branchSlug).BranchId;

        List<string> paths = ReadStringArray(p, "paths");
        int added = 0, modified = 0, importedFiles = 0;
        foreach (string path in paths)
        {
            if (!File.Exists(path) || !IsSupportedSourceFile(path))
                continue;
            var diff = ImportContainerFile(store, branchId, path);
            added += diff.Added;
            modified += diff.Modified;
            importedFiles++;
        }

        if (importedFiles > 0)
            store.RunQaAcrossBranch(branchSlug);

        return new { importedFiles, added, modified, project = store.GetProjectSummary() };
    }

    #endregion

    #region System Folder Dialogs, Asset Creation, & Patched ESP Export

    private static object PickFolder(JsonElement p)
    {
        string initial = GetString(p, "initialDirectory");
        string? selected = null;
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            OpenFolderDialog dlg = new() { Title = "Select Export Output Folder" };
            if (!string.IsNullOrWhiteSpace(initial) && Directory.Exists(initial))
                dlg.InitialDirectory = initial;
            if (dlg.ShowDialog() == true)
                selected = dlg.FolderName;
        });
        return string.IsNullOrEmpty(selected) ? new { cancelled = true } : new { cancelled = false, path = selected };
    }

    private static object OpenFolderInExplorer(JsonElement p)
    {
        string raw = GetString(p, "path");
        if (string.IsNullOrWhiteSpace(raw))
            throw new ArgumentException("Folder path is required.");

        string targetDir = File.Exists(raw) ? Path.GetDirectoryName(raw)! : raw;
        if (!Directory.Exists(targetDir))
            throw new DirectoryNotFoundException($"Directory does not exist: {targetDir}");

        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Path.GetFullPath(targetDir)}\"") { UseShellExecute = true });
        return new { opened = true, path = Path.GetFullPath(targetDir) };
    }

    private object CreateAssetTask(JsonElement p)
    {
        LocProjStore store = RequireStore();
        string branchSlug = GetString(p, "branchSlug");
        long branchId = store.GetProjectSummary().Branches.First(b => b.BranchSlug == branchSlug).BranchId;
        string relPath = GetString(p, "relativeAssetPath").Trim();
        if (string.IsNullOrWhiteSpace(relPath))
            throw new ArgumentException("Relative texture path is required (e.g., textures\\mod\\poster_01.dds).");

        string srcText = GetString(p, "transcribedSourceText");
        string dstText = GetString(p, "approvedTargetText");
        string status = string.IsNullOrWhiteSpace(GetString(p, "qaStatus")) ? "PENDING_TRANSCRIPTION" : GetString(p, "qaStatus");
        string notes = GetString(p, "notes");
        store.UpsertAssetTask(branchId, relPath, "DDS_TEXTURE", string.Empty, srcText, dstText, status, notes);
        return store.LoadAssetTasks(branchSlug);
    }

    private static object ExportPatchedEsp(LocProjStore store, string branchSlug, string outputDir, HashSet<HitlState> exportStates)
    {
        var pluginEntry = store.GetBranchContainerPaths(branchSlug)
            .FirstOrDefault(c => c.ContainerKind is "ESP" or "ESM" or "ESL");
        if (string.IsNullOrEmpty(pluginEntry.SourceFilePath) || !File.Exists(pluginEntry.SourceFilePath))
            throw new FileNotFoundException("Original source plugin (.esp/.esm/.esl) was not found on disk for surgical export. Re-import the plugin or export as DSD JSON instead.");

        IReadOnlyList<TranslationUnitRowDto> units = store.LoadExportUnits(branchSlug, exportStates);
        Dictionary<string, string> translations = new(StringComparer.Ordinal);
        foreach (TranslationUnitRowDto u in units)
        {
            if (!string.IsNullOrWhiteSpace(u.TargetText) && u.TargetText != u.SourceText)
                translations[u.StableUnitKey] = u.TargetText;
        }

        string outPath = Path.Combine(outputDir, Path.GetFileName(pluginEntry.SourceFilePath));
        if (string.Equals(Path.GetFullPath(outPath), Path.GetFullPath(pluginEntry.SourceFilePath), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Refusing to overwrite the original source plugin. Choose a separate output folder.");

        EspPluginDocument doc = EspTlvReader.ReadFile(pluginEntry.SourceFilePath);
        EspSurgicalWriter.WriteFile(doc, SubrecordRegistry.LoadFromFile(), translations, outPath);
        return new { outputDir = Path.GetFullPath(outputDir), outputPath = Path.GetFullPath(outPath), exportedCount = translations.Count };
    }

    #endregion

    #region Private Helpers

    private void RecordCurrentStoreInRecents()
    {
        if (_store is null)
            return;
        try
        {
            ProjectSummaryDto proj = _store.GetProjectSummary();
            RecentProjectsRegistry.Record(_store.DatabasePath, proj.Name, proj.SourceLocale, proj.TargetLocale);
        }
        catch { /* ignore empty/uninitialized store */ }
    }

    private static int ImportPrimaryAndExtras(LocProjStore store, long branchId, string primaryPath, JsonElement p)
    {
        int totalAdded = ImportContainerFile(store, branchId, primaryPath).Added;
        foreach (string extra in ReadStringArray(p, "extraPaths"))
        {
            if (File.Exists(extra) && IsSupportedSourceFile(extra))
                totalAdded += ImportContainerFile(store, branchId, extra).Added;
        }
        return totalAdded;
    }

    private static int HydrateOptionalLegacy(LocProjStore store, long branchId, string legacyPath)
    {
        if (string.IsNullOrWhiteSpace(legacyPath) || !File.Exists(legacyPath))
            return 0;
        EspExtractionBundle legacy = EspUnitExtractor.Extract(EspTlvReader.ReadFile(legacyPath), SubrecordRegistry.LoadFromFile());
        return store.HydrateFromLegacyUnits(branchId, legacy.Units, Path.GetFileName(legacyPath));
    }

    private static string SuggestLocProjPathForPlugin(string pluginPath)
    {
        string baseName = $"{Path.GetFileNameWithoutExtension(pluginPath)}.locproj";
        string dir = AppPaths.IsPortable
            ? AppPaths.PortableWorkspaceDir
            : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(pluginPath)) ?? Environment.CurrentDirectory);
        return Path.Combine(dir, baseName);
    }

    private static bool IsSupportedSourceFile(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".esp" or ".esm" or ".esl" or ".pex" or ".txt";

    private static string NormalizeLocale(string raw, string fallback) =>
        string.IsNullOrWhiteSpace(raw) ? fallback : raw.Trim();

    private static string SanitizeSlug(string name)
    {
        string clean = new string(name.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');
        return string.IsNullOrWhiteSpace(clean) ? "localization-project" : clean;
    }

    private static List<string> ReadStringArray(JsonElement p, string prop) =>
        p.TryGetProperty(prop, out JsonElement arr) && arr.ValueKind == JsonValueKind.Array
            ? arr.EnumerateArray().Select(x => x.GetString() ?? string.Empty).Where(s => s.Length > 0).ToList()
            : [];

    #endregion
}
