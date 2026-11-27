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
/// Bethesda binary, DSD/FOMOD export, and AI Gateway services.
/// </summary>
public sealed class JsonRpcDispatcher : IDisposable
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
        "project.propagateBranches" => PropagateBranches(p),
        "project.upsertGlossary" => UpsertGlossary(p),
        "units.queryPage" => RequireStore().QueryUnitsPage(Deserialize<UnitQueryFilter>(p)),
        "units.getContextInspector" => RequireStore().GetUnitInspector(GetString(p, "branchSlug"), p.GetProperty("unitId").GetInt64()),
        "units.saveEdit" => SaveEdit(p),
        "units.setHitlState" => SetHitlState(p),
        "qa.runBranchCheck" => RunQa(p),
        "ai.preflightEstimate" => PreflightAi(p),
        "ai.startBatch" => await StartAiBatchAsync(p),
        "ai.resolveCandidate" => ResolveAiCandidate(p),
        "assets.list" => RequireStore().LoadAssetTasks(GetString(p, "branchSlug")),
        "assets.update" => UpdateAssetTask(p),
        "export.buildPackage" => BuildExportPackage(p),
        _ => throw new InvalidOperationException($"Unknown JSON-RPC method: {method}")
    };

    #endregion

    #region Handlers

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

    private object? PickAndOpenProject()
    {
        string? selected = null;
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            OpenFileDialog dlg = new() { Filter = "Localization Project (*.locproj)|*.locproj" };
            if (dlg.ShowDialog() == true)
                selected = dlg.FileName;
        });

        if (string.IsNullOrEmpty(selected))
            return GetInitialState();

        _store?.Dispose();
        _store = new LocProjStore(selected);
        return GetInitialState();
    }

    private object PropagateBranches(JsonElement p)
    {
        LocProjStore store = RequireStore();
        long srcId = p.GetProperty("sourceBranchId").GetInt64();
        long dstId = p.GetProperty("targetBranchId").GetInt64();
        int copied = store.PropagateMatchingTranslations(srcId, dstId);
        return new { copiedCount = copied, project = store.GetProjectSummary() };
    }

    private object UpsertGlossary(JsonElement p)
    {
        LocProjStore store = RequireStore();
        ProjectSummaryDto proj = store.GetProjectSummary();
        GlossaryTermKind kind = Enum.Parse<GlossaryTermKind>(GetString(p, "termKind"), true);
        store.UpsertGlossaryTerm(proj.ProjectId, GetString(p, "sourceTerm"), GetString(p, "targetTerm"), kind, GetString(p, "genderHint"), GetString(p, "notes"));
        return store.LoadAllGlossaryTerms();
    }

    private object SaveEdit(JsonElement p)
    {
        return RequireStore().SaveHumanEdit(
            GetString(p, "branchSlug"),
            p.GetProperty("unitId").GetInt64(),
            GetString(p, "targetText"),
            GetString(p, "reviewerComment"),
            p.TryGetProperty("approve", out JsonElement ap) && ap.GetBoolean());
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

    private AiPreflightEstimate PreflightAi(JsonElement p)
    {
        AiBatchRequest req = Deserialize<AiBatchRequest>(p);
        (IReadOnlyList<TranslationUnitRowDto> eligible, int exProt, int exPex) =
            RequireStore().QueryAiEligibleUnits(req.BranchSlug, req.RecordSigs, req.MaxUnits);
        return AiBatchCoordinator.Estimate(eligible, exProt, exPex, req);
    }

    private async Task<object> StartAiBatchAsync(JsonElement p)
    {
        LocProjStore store = RequireStore();
        AiBatchRequest req = Deserialize<AiBatchRequest>(p);
        (IReadOnlyList<TranslationUnitRowDto> eligible, int exProt, int exPex) =
            store.QueryAiEligibleUnits(req.BranchSlug, req.RecordSigs, req.MaxUnits);
        AiPreflightEstimate est = AiBatchCoordinator.Estimate(eligible, exProt, exPex, req);

        string jobId = $"ai-{DateTime.UtcNow:yyyyMMddHHmmss}";
        IReadOnlyList<GlossaryTermDto> glossary = store.LoadAllGlossaryTerms();
        var results = await _aiCoordinator.RunBatchesAsync(jobId, req, eligible, glossary, prog =>
        {
            string note = JsonSerializer.Serialize(new { jsonrpc = "2.0", method = "ai.progress", @params = prog }, JsonOpts);
            _emitNotification(note);
        }, CancellationToken.None);

        ProjectSummaryDto summary = store.GetProjectSummary();
        long branchId = summary.Branches.First(b => b.BranchSlug == req.BranchSlug).BranchId;
        var mapped = results.Select(r => (r.Item.UnitId, r.Item.TranslatedText, r.Item.Notes, r.QaPassed, r.QaJson, r.InTok, r.OutTok)).ToList();
        store.InsertAiCandidatesAsGateway(jobId, branchId, req.ProviderKind.ToString().ToUpperInvariant(), req.ModelId, eligible.Count, est.EstimatedInputTokens, mapped);
        return new { jobId, candidatesStored = mapped.Count };
    }

    private object ResolveAiCandidate(JsonElement p)
    {
        LocProjStore store = RequireStore();
        long candidateId = p.GetProperty("candidateId").GetInt64();
        bool accept = p.GetProperty("accept").GetBoolean();
        if (!accept)
        {
            store.RejectAiCandidate(candidateId);
            return new { rejected = true };
        }

        bool approve = p.TryGetProperty("approveImmediately", out JsonElement ap) && ap.GetBoolean();
        return store.AcceptAiCandidate(GetString(p, "branchSlug"), candidateId, approve);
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
        string outputDir = Path.IsPathRooted(rawOut) ? rawOut : Path.Combine(Path.GetDirectoryName(store.DatabasePath)!, string.IsNullOrWhiteSpace(rawOut) ? "release-build" : rawOut);
        string profile = GetString(p, "profile");
        HashSet<HitlState> allowed = [HitlState.HumanEdited, HitlState.Approved, HitlState.Locked];
        IReadOnlyList<TranslationUnitRowDto> units = store.LoadExportUnits(branchSlug, allowed);

        if (profile == "TMX")
        {
            string tmxPath = Path.Combine(outputDir, $"{branchSlug}.tmx");
            InterchangeCodecs.ExportTmx(tmxPath, project.SourceLocale, project.TargetLocale, units);
            return new { outputPath = tmxPath, exportedCount = units.Count };
        }

        BranchSummaryDto? branch = project.Branches.FirstOrDefault(b => b.BranchSlug == branchSlug);
        string pluginFile = branch?.Containers.FirstOrDefault(c =>
            c.EndsWith(".esp", StringComparison.OrdinalIgnoreCase) ||
            c.EndsWith(".esm", StringComparison.OrdinalIgnoreCase) ||
            c.EndsWith(".esl", StringComparison.OrdinalIgnoreCase)) ?? "Plugin.esp";
        string pluginName = Path.GetFileName(pluginFile);

        PexAllowlistRegistry allowlist = PexAllowlistRegistry.LoadFromFile();
        ReleaseBuildSummary summary = ReleasePackageExporter.BuildDsdFomodPackage(
            outputDir, project.Name, "Translator", "1.0.0", "https://example.invalid",
            $"Zero-ESP-overwrite DSD package for {project.Name}.", pluginName,
            [new BranchBuildInput(branchSlug, $"01_{branchSlug}", branch?.DisplayName ?? branchSlug, "DSD Release", true, pluginName, project.TargetLocale, units)],
            allowlist);
        return summary;
    }

    private LocProjStore RequireStore() => _store ?? throw new InvalidOperationException("No .locproj project is currently open.");

    private static T Deserialize<T>(JsonElement el) =>
        JsonSerializer.Deserialize<T>(el.GetRawText(), JsonOpts) ?? throw new InvalidDataException($"Invalid parameters for {typeof(T).Name}");

    private static string GetString(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out JsonElement val) && val.ValueKind == JsonValueKind.String ? val.GetString() ?? string.Empty : string.Empty;

    #endregion
}
