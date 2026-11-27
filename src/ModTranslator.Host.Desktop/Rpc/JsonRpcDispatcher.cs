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
    private LocProjStore? _store;

    public JsonRpcDispatcher(string? initialLocProjPath, Action<string> emitNotification)
    {
        _emitNotification = emitNotification;
        if (!string.IsNullOrEmpty(initialLocProjPath) && File.Exists(initialLocProjPath))
            _store = new LocProjStore(initialLocProjPath);
    }

    public void Dispose() => _store?.Dispose();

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
        "project.pickAndOpen" => PickAndOpenProject(),
        "project.createAndOpen" => CreateAndOpenProject(p),
        "project.createBranch" => CreateBranch(p),
        "project.pickAndImportContainer" => PickAndImportContainer(p),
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
        "data.findReplace" => ExecuteFindReplace(p),
        "data.batchClean" => ExecuteBatchClean(p),
        "data.bulkTransition" => ExecuteBulkTransition(p),
        "qa.runBranchCheck" => RunQa(p),
        "ai.detectConnections" => await DetectAiConnectionsAsync(),
        "ai.testConnection" => await TestAiConnectionAsync(p),
        "ai.probeMcpTools" => await ProbeMcpToolsAsync(p),
        "ai.getMcpServerSnippet" => BuildMcpServerSnippet(),
        "ai.preflightEstimate" => PreflightAi(p),
        "ai.startBatch" => await StartAiBatchAsync(p),
        "ai.resolveCandidate" => ResolveAiCandidate(p),
        "assets.list" => RequireStore().LoadAssetTasks(GetString(p, "branchSlug")),
        "assets.update" => UpdateAssetTask(p),
        "export.buildPackage" => BuildExportPackage(p),
        _ => throw new InvalidOperationException($"Unknown JSON-RPC method: {method}")
    };

    #endregion

    #region Core Unit, QA, Asset, & Export Handlers

    private object GetInitialState()
    {
        if (_store is null)
            return new { hasProject = false };

        ProjectSummaryDto summary = _store.GetProjectSummary();
        return new
        {
            hasProject = true,
            databasePath = _store.DatabasePath,
            project = summary,
            glossary = _store.LoadAllGlossaryTerms()
        };
    }

    private object SaveEdit(JsonElement p) => RequireStore().SaveHumanEdit(
        GetString(p, "branchSlug"),
        p.GetProperty("unitId").GetInt64(),
        GetString(p, "targetText"),
        GetString(p, "reviewerComment"),
        p.TryGetProperty("approve", out JsonElement ap) && ap.GetBoolean());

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
        string rawOut = GetString(p, "outputDir");
        string outputDir = Path.IsPathRooted(rawOut)
            ? rawOut
            : Path.Combine(Path.GetDirectoryName(store.DatabasePath)!, string.IsNullOrWhiteSpace(rawOut) ? "release-build" : rawOut);

        HashSet<HitlState> exportStates = [HitlState.HumanEdited, HitlState.Approved, HitlState.Locked];
        IReadOnlyList<TranslationUnitRowDto> units = store.LoadExportUnits(branchSlug, exportStates);
        if (GetString(p, "profile") == "TMX")
        {
            string tmxPath = Path.Combine(outputDir, $"{branchSlug}.tmx");
            InterchangeCodecs.ExportTmx(tmxPath, project.SourceLocale, project.TargetLocale, units);
            return new { outputPath = tmxPath, exportedCount = units.Count };
        }

        BranchSummaryDto? branch = project.Branches.FirstOrDefault(b => b.BranchSlug == branchSlug);
        string pluginName = Path.GetFileName(branch?.Containers.FirstOrDefault(c =>
            c.EndsWith(".esp", StringComparison.OrdinalIgnoreCase) ||
            c.EndsWith(".esm", StringComparison.OrdinalIgnoreCase) ||
            c.EndsWith(".esl", StringComparison.OrdinalIgnoreCase)) ?? "Plugin.esp");

        PexAllowlistRegistry allowlist = PexAllowlistRegistry.LoadFromFile();
        return ReleasePackageExporter.BuildDsdFomodPackage(
            outputDir, project.Name, "Translator", "1.0.0", "https://example.invalid",
            $"Zero-ESP-overwrite DSD package for {project.Name}.", pluginName,
            [new BranchBuildInput(branchSlug, $"01_{branchSlug}", branch?.DisplayName ?? branchSlug, "DSD Release", true, pluginName, project.TargetLocale, units)],
            allowlist);
    }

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
