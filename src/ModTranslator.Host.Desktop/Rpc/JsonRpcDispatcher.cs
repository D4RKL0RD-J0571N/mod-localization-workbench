using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;
using ModTranslator.AiGateway;
using ModTranslator.Binary.Bethesda.Config;
using ModTranslator.Domain.Models;
using ModTranslator.Formats.Exchange;
using ModTranslator.Persistence.Sqlite;

namespace ModTranslator.Host.Desktop.Rpc;

/// <summary>
/// Typed JSON-RPC 2.0 router bridging the React frontend with the in-process .NET 9 SQLite,
/// Bethesda binary, DSD/FOMOD export, and dynamic AI/MCP Gateway services.
/// </summary>
public sealed partial class JsonRpcDispatcher : IDisposable
{
    #region Fields & Serialization

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private readonly Action<string> _emitNotification;
    private readonly AiBatchCoordinator _aiCoordinator = new();
    private readonly AiConnectionDetector _aiDetector = new();
    private readonly McpStdioClientProvider _mcpClient = new();
    private readonly DictionaryRegistryStore _dictRegistry = new();
    private string? _pendingPluginPath;
    private LocProjStore? _store;

    public JsonRpcDispatcher(string? initialLocProjPath, Action<string> emitNotification, string? pendingPluginPath = null)
    {
        _emitNotification = emitNotification;
        _pendingPluginPath = pendingPluginPath;
        if (!string.IsNullOrEmpty(initialLocProjPath) && File.Exists(initialLocProjPath))
        {
            _store = new LocProjStore(initialLocProjPath);
            RecordCurrentStoreInRecents();
        }
    }

    public void Dispose() => _store?.Dispose();

    /// <summary>Returns the latest <c>ai_candidates</c> watermark if a project is open, or empty.</summary>
    internal (long MaxCandidateId, int TotalCount, string LatestJobId) PeekCandidateWatermark()
    {
        try { return _store?.GetCandidateWatermark() ?? (0L, 0, string.Empty); }
        catch { return (0L, 0, string.Empty); }
    }

    #endregion

    #region Dispatch Entry

    /// <summary>
    /// Parses a JSON-RPC 2.0 request envelope and returns a serialized JSON-RPC 2.0 response.
    /// </summary>
    public async Task<string> DispatchAsync(string rawRequestJson)
    {
        string id = "0";
        try
        {
            using JsonDocument doc = JsonDocument.Parse(rawRequestJson);
            JsonElement root = doc.RootElement;
            id = root.TryGetProperty("id", out JsonElement idEl) ? idEl.ToString() : "0";
            string method = root.GetProperty("method").GetString() ?? string.Empty;
            JsonElement paramEl = root.TryGetProperty("params", out JsonElement p) ? p : default;

            object? result = await RouteMethodAsync(method, paramEl);
            return JsonSerializer.Serialize(new { jsonrpc = "2.0", id, result }, JsonOpts);
        }
        catch (Exception ex)
        {
            return JsonSerializer.Serialize(new { jsonrpc = "2.0", id, error = new { code = -32000, message = ex.Message } }, JsonOpts);
        }
    }

    private async Task<object?> RouteMethodAsync(string method, JsonElement p) => method switch
    {
        "app.getInitialState" => GetInitialState(),
        "settings.get" => GetAppSettings(),
        "settings.save" => SaveAppSettings(p),
        "settings.reset" => ResetAppSettings(),
        "i18n.listExternalLocales" => ListExternalLocales(),
        "i18n.loadExternalLocale" => LoadExternalLocale(p),
        "i18n.exportTemplate" => ExportLocaleTemplate(p),
        "i18n.importLocaleFile" => ImportExternalLocaleFile(),
        "session.getState" => GetWorkspaceSessionState(),
        "session.saveProjectState" => SaveProjectWorkspaceSession(p),
        "session.resetProjectLayout" => ResetProjectWorkspaceLayout(p),
        "dictionary.list" => ListDictionariesState(),
        "dictionary.updateStack" => UpdateDictionaryStack(p),
        "dictionary.harvestBaseGame" => HarvestBaseGameDictionary(p),
        "dictionary.harvestFromLocProj" => HarvestFromCurrentLocProj(p),
        "dictionary.applyCascade" => ApplyDictionaryCascade(p),
        "dictionary.evaluateUnit" => EvaluateUnitWithDictionaries(p),
        "dictionary.search" => SearchDictionaryEntries(p),
        "dictionary.export" => ExportDictionaryFile(p),
        "dictionary.import" => ImportDictionaryFile(),
        "consistency.audit" => RunConsistencyAudit(p),
        "consistency.unify" => UnifyConsistencyConflict(p),
        "matrix.listPresets" => ListMatrixPresets(),
        "matrix.savePreset" => SaveMatrixPreset(p),
        "matrix.exportPreset" => ExportMatrixPreset(p),
        "matrix.importPreset" => ImportMatrixPreset(),
        "matrix.apply" => ApplyReplacementMatrix(p),
        "bsa.pickAndList" => PickAndListBsaArchive(),
        "bsa.listEntries" => ListBsaArchiveEntries(GetString(p, "archivePath")),
        "bsa.importEntries" => await ImportBsaEntriesAsync(p),
        "rereading.loadFile" => LoadRereadingReferenceFile(p),
        "rereading.clear" => ClearRereadingReference(p),
        "rereading.adopt" => AdoptRereadingText(p),
        "audio.resolveUnitVoice" => ResolveUnitVoiceAudio(p),
        "audio.pickVoiceRoot" => PickAndAddVoiceRoot(),
        "audio.loadFile" => PickAndDecodeManualVoiceFile(),
        "audio.getVoiceRoots" => GetVoiceRootsState(p),
        "project.pickAndOpen" => PickAndOpenProject(),
        "project.openPath" => OpenProjectByPath(p),
        "project.listRecent" => RecentProjectsRegistry.LoadValid(),
        "project.removeRecent" => RecentProjectsRegistry.Remove(GetString(p, "path")),
        "project.pickFile" => PickSingleFile(p),
        "project.pickSaveLocProj" => PickSaveLocProj(p),
        "project.suggestLocProjPath" => new { suggestedLocProjPath = SuggestLocProjPathForPlugin(GetString(p, "pluginPath")) },
        "project.quickStartFromPlugin" => QuickStartFromPlugin(p),
        "project.importFilesByPath" => ImportFilesByPath(p),
        "project.createAndOpen" => CreateAndOpenProject(p),
        "project.createBranch" => CreateBranch(p),
        "project.pickAndImportContainer" => await PickAndImportContainerAsync(p),
        "project.pickAndHydrateLegacy" => PickAndHydrateLegacy(p),
        "project.removeContainer" => RemoveContainer(p),
        "project.optimizeDatabase" => OptimizeDatabase(),
        "project.propagateBranches" => PropagateBranches(p),
        "glossary.list" => RequireStore().LoadAllGlossaryTerms(),
        "glossary.upsert" or "project.upsertGlossary" => UpsertGlossary(p),
        "glossary.delete" => DeleteGlossary(p),
        "glossary.importBulk" => ImportGlossaryBulk(p),
        "units.queryPage" => RequireStore().QueryUnitsPage(Deserialize<UnitQueryFilter>(p)),
        "units.getContextInspector" => RequireStore().GetUnitInspector(GetString(p, "branchSlug"), p.GetProperty("unitId").GetInt64()),
        "units.saveEdit" => SaveEdit(p),
        "units.setHitlState" => SetHitlState(p),
        "units.undo" => UndoLastOperation(p),
        "units.setMcpQueue" => SetMcpQueue(p),
        "units.clearMcpQueue" => ClearMcpQueue(p),
        "session.getLiveMcpSummary" => GetLiveMcpSummary(p),
        "ai.writeAntigravityMcpConfig" => WriteAntigravityMcpConfig(),
        "data.findReplace" => ExecuteFindReplace(p),
        "data.batchClean" => ExecuteBatchClean(p),
        "data.bulkTransition" => ExecuteBulkTransition(p),
        "spreadsheet.propagateSameSource" => ExecutePropagateSameSource(p),
        "spreadsheet.fillDown" => ExecuteFillDown(p),
        "spreadsheet.paste" => ExecuteSpreadsheetPaste(p),
        "spreadsheet.exportText" => ExportSpreadsheetText(p),
        "qa.runBranchCheck" => RunQa(p),
        "ai.detectConnections" => await DetectAiConnectionsAsync(),
        "ai.testConnection" => await TestAiConnectionAsync(p),
        "ai.probeMcpTools" => await ProbeMcpToolsAsync(p),
        "ai.getMcpServerSnippet" => BuildMcpServerSnippet(),
        "ai.preflightEstimate" => PreflightAi(p),
        "ai.startBatch" => await StartAiBatchAsync(p),
        "ai.resolveCandidate" => ResolveAiCandidate(p),
        "assets.list" => RequireStore().LoadAssetTasks(GetString(p, "branchSlug")),
        "assets.create" => CreateAssetTask(p),
        "assets.update" => UpdateAssetTask(p),
        "system.pickFolder" => PickFolder(p),
        "system.openFolder" => OpenFolderInExplorer(p),
        "export.buildPackage" => BuildExportPackage(p),
        _ => throw new InvalidOperationException($"Unknown JSON-RPC method: {method}")
    };

    #endregion

    #region Core Unit, QA, Asset, & Export Handlers

    private object GetInitialState()
    {
        string? pending = _pendingPluginPath;
        _pendingPluginPath = null;
        IReadOnlyList<RecentProjectEntry> recents = RecentProjectsRegistry.LoadValid();
        AppUserSettings settings = AppSettingsStore.Load();
        IReadOnlyList<ExternalLocaleInfo> externalLocales = AppLocaleRegistry.ListExternalLocales();
        string localesDir = AppLocaleRegistry.GetUserLocalesDir();
        string dictionariesDir = DictionaryRegistryStore.GetDictionariesDir();
        WorkspaceSessionState sessionState = WorkspaceSessionStore.Load();

        if (_store is null)
            return new { hasProject = false, recentProjects = recents, pendingPluginPath = pending, suggestedLocProjPath = string.IsNullOrEmpty(pending) ? null : SuggestLocProjPathForPlugin(pending), settings, externalLocales, localesDir, dictionariesDir, workspaceSession = (ProjectWorkspaceSession?)null };

        ProjectSummaryDto summary = _store.GetProjectSummary();
        ProjectWorkspaceSession? projectSession = WorkspaceSessionStore.FindProjectSession(sessionState, summary.ProjectId, _store.DatabasePath);
        return new
        {
            hasProject = true,
            databasePath = _store.DatabasePath,
            project = summary,
            glossary = _store.LoadAllGlossaryTerms(),
            recentProjects = recents,
            pendingPluginPath = pending,
            settings,
            externalLocales,
            localesDir,
            dictionariesDir,
            workspaceSession = projectSession
        };
    }

    private object SaveEdit(JsonElement p)
    {
        LocProjStore store = RequireStore();
        string branchSlug = GetString(p, "branchSlug");
        long unitId = p.GetProperty("unitId").GetInt64();
        bool approve = p.TryGetProperty("approve", out JsonElement ap) && ap.GetBoolean();
        TranslationUnitRowDto updated = store.SaveHumanEdit(branchSlug, unitId, GetString(p, "targetText"), GetString(p, "reviewerComment"), approve);

        bool propagate = p.TryGetProperty("propagateSameSource", out JsonElement propEl) && propEl.GetBoolean();
        if (!propagate || string.IsNullOrWhiteSpace(updated.TargetText))
            return new { unit = updated, filledCount = 0 };

        PropagateSameSourceResult prop = store.PropagateIdenticalSources(
            new PropagateSameSourceRequest(branchSlug, unitId, AcrossAllBranches: false, ApprovePropagated: approve));
        return new { unit = updated, filledCount = prop.FilledCount };
    }

    private object SetHitlState(JsonElement p)
    {
        HitlState state = Enum.Parse<HitlState>(GetString(p, "hitlState"), true);
        return RequireStore().TransitionHitlState(GetString(p, "branchSlug"), p.GetProperty("unitId").GetInt64(), state);
    }

    private object RunQa(JsonElement p)
    {
        (int checkedCount, int errors, int warnings) = RequireStore().RunQaAcrossBranch(GetString(p, "branchSlug"));
        return new { checkedCount, errors, warnings };
    }

    private object UpdateAssetTask(JsonElement p)
    {
        LocProjStore store = RequireStore();
        store.UpdateAssetTask(p.GetProperty("assetTaskId").GetInt64(), GetString(p, "transcribedSourceText"),
            GetString(p, "approvedTargetText"), GetString(p, "qaStatus"), GetString(p, "notes"));
        return store.LoadAssetTasks(GetString(p, "branchSlug"));
    }

    private object BuildExportPackage(JsonElement p)
    {
        LocProjStore store = RequireStore();
        ProjectSummaryDto project = store.GetProjectSummary();
        string branchSlug = GetString(p, "branchSlug");
        string profile = GetString(p, "profile");
        string outputDir = ResolveExportOutputDir(store.DatabasePath, GetString(p, "outputDir"));
        HashSet<HitlState> exportStates = [HitlState.HumanEdited, HitlState.Approved, HitlState.Locked];

        if (profile == "PATCHED_ESP")
            return ExportPatchedEsp(store, branchSlug, outputDir, exportStates);

        if (profile is "TMX" or "CSV" or "TSV" or "LOCBUNDLE")
            return ExportSingleFormat(store, project, branchSlug, profile, outputDir, exportStates);

        PexAllowlistRegistry allowlist = PexAllowlistRegistry.LoadFromFile();
        List<BranchBuildInput> branchInputs = BuildBranchExportInputs(store, project, branchSlug, profile, exportStates);
        string? optionalFolder = Directory.Exists(Path.Combine(outputDir, "03_Posters_ES")) ? "03_Posters_ES" : null;

        ReleaseBuildSummary pkg = ReleasePackageExporter.BuildDsdFomodPackage(
            outputDir, project.Name, "Translator", "1.0.0", "https://example.invalid",
            $"Zero-ESP-overwrite DSD package for {project.Name}.",
            branchInputs.FirstOrDefault()?.PluginFileName ?? "Plugin.esp",
            branchInputs, allowlist, optionalFolder);
        return new { outputDir = Path.GetFullPath(pkg.OutputDir), exportedCount = pkg.TotalDsdEntries, pexPatchedCount = pkg.PatchedPexFiles, wroteFomod = pkg.WroteFomod };
    }

    private static string ResolveExportOutputDir(string dbPath, string rawOut) =>
        Path.IsPathRooted(rawOut)
            ? rawOut
            : Path.Combine(Path.GetDirectoryName(dbPath)!, string.IsNullOrWhiteSpace(rawOut) ? "release-build" : rawOut);

    private static object ExportSingleFormat(
        LocProjStore store, ProjectSummaryDto project, string branchSlug, string profile, string outputDir, HashSet<HitlState> exportStates)
    {
        IReadOnlyList<TranslationUnitRowDto> units = store.LoadExportUnits(branchSlug, exportStates);
        string outPath = profile switch
        {
            "CSV" => Path.Combine(outputDir, $"{branchSlug}.csv"),
            "TSV" => Path.Combine(outputDir, $"{branchSlug}.tsv"),
            "LOCBUNDLE" => Path.Combine(outputDir, $"{branchSlug}.locbundle.json"),
            _ => Path.Combine(outputDir, $"{branchSlug}.tmx")
        };

        if (profile == "CSV") InterchangeCodecs.ExportDelimited(outPath, units, ',');
        else if (profile == "TSV") InterchangeCodecs.ExportDelimited(outPath, units, '\t');
        else if (profile == "LOCBUNDLE") InterchangeCodecs.ExportLocBundle(outPath, project.Name, branchSlug, units);
        else InterchangeCodecs.ExportTmx(outPath, project.SourceLocale, project.TargetLocale, units);
        return new { outputDir = Path.GetFullPath(outputDir), outputPath = Path.GetFullPath(outPath), exportedCount = units.Count };
    }

    private static List<BranchBuildInput> BuildBranchExportInputs(
        LocProjStore store, ProjectSummaryDto project, string activeBranchSlug, string profile, HashSet<HitlState> exportStates)
    {
        IEnumerable<BranchSummaryDto> branches = profile == "DSD_MULTI_BRANCH_FOMOD"
            ? project.Branches
            : project.Branches.Where(b => b.BranchSlug == activeBranchSlug);

        return branches.Select((b, idx) =>
        {
            string plugin = Path.GetFileName(b.Containers.FirstOrDefault(c =>
                c.EndsWith(".esp", StringComparison.OrdinalIgnoreCase) ||
                c.EndsWith(".esm", StringComparison.OrdinalIgnoreCase) ||
                c.EndsWith(".esl", StringComparison.OrdinalIgnoreCase)) ?? "Plugin.esp");
            string? pexPath = ResolveBranchPexPath(store, b.BranchSlug);
            return new BranchBuildInput(
                b.BranchSlug, $"{idx + 1:D2}_{b.BranchSlug}", b.DisplayName, $"DSD Release ({b.DisplayName})",
                b.IsPrimary, plugin, project.TargetLocale, store.LoadExportUnits(b.BranchSlug, exportStates), pexPath);
        }).ToList();
    }

    private static string? ResolveBranchPexPath(LocProjStore store, string branchSlug)
    {
        var pexEntry = store.GetBranchContainerPaths(branchSlug)
            .FirstOrDefault(c => string.Equals(c.ContainerKind, "PEX", StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrEmpty(pexEntry.RelativePath))
            return null;
        if (!string.IsNullOrEmpty(pexEntry.SourceFilePath) && File.Exists(pexEntry.SourceFilePath))
            return pexEntry.SourceFilePath;

        string? dbDir = Path.GetDirectoryName(store.DatabasePath);
        if (string.IsNullOrEmpty(dbDir) || !Directory.Exists(dbDir))
            return null;

        string fileName = Path.GetFileName(pexEntry.RelativePath);
        return Directory.EnumerateFiles(dbDir, fileName, SearchOption.AllDirectories)
            .FirstOrDefault(f => ComputeSha256Lower(f) == pexEntry.Sha256Hex);
    }

    private static string ComputeSha256Lower(string path) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));

    private LocProjStore RequireStore() => _store ?? throw new InvalidOperationException("No .locproj project is currently open.");

    private static string? RunFileDialog(bool saveMode, string filter, string? defaultFileName = null)
    {
        string? selected = null;
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            FileDialog dlg = saveMode
                ? new SaveFileDialog { Filter = filter, FileName = defaultFileName ?? "project.locproj" }
                : new OpenFileDialog { Filter = filter };
            if (dlg.ShowDialog() == true)
                selected = dlg.FileName;
        });
        return selected;
    }

    private static T Deserialize<T>(JsonElement el) =>
        JsonSerializer.Deserialize<T>(el.GetRawText(), JsonOpts) ?? throw new InvalidDataException($"Invalid parameters for {typeof(T).Name}");

    private static string GetString(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out JsonElement val) && val.ValueKind == JsonValueKind.String ? val.GetString() ?? string.Empty : string.Empty;

    #endregion
}
