using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ModTranslator.AiGateway;
using ModTranslator.Binary.Bethesda.Config;
using ModTranslator.Binary.Bethesda.Esp;
using ModTranslator.Binary.Bethesda.Pex;
using ModTranslator.Domain.Models;
using ModTranslator.Formats.Exchange;
using ModTranslator.Persistence.Sqlite;

namespace ModTranslator.Host.Desktop.Rpc;

public sealed partial class JsonRpcDispatcher
{
    #region Project, Branch, & Container Imports

    private object PickAndOpenProject()
    {
        string? selected = RunFileDialog(false,
            "All Supported (*.locproj;*.esp;*.esm;*.esl)|*.locproj;*.esp;*.esm;*.esl|Localization Project (*.locproj)|*.locproj|Bethesda Plugins (*.esp;*.esm;*.esl)|*.esp;*.esm;*.esl");
        if (string.IsNullOrEmpty(selected))
            return new { cancelled = true };

        if (IsSupportedSourceFile(selected))
            return new { cancelled = false, pickedPluginPath = selected, suggestedLocProjPath = SuggestLocProjPathForPlugin(selected) };

        _store?.Dispose();
        _store = new LocProjStore(selected);
        RecordCurrentStoreInRecents();
        return GetInitialState();
    }

    private object CreateAndOpenProject(JsonElement p)
    {
        string name = GetString(p, "name");
        string safeName = string.IsNullOrWhiteSpace(name) ? "skyrim-localization" : name.Trim();
        string? selected = RunFileDialog(true, "Localization Project (*.locproj)|*.locproj", $"{safeName}.locproj");
        if (string.IsNullOrEmpty(selected))
            return GetInitialState();

        if (File.Exists(selected))
            File.Delete(selected);

        _store?.Dispose();
        _store = new LocProjStore(selected);
        string slug = safeName.ToLowerInvariant().Replace(' ', '-');
        string srcLang = string.IsNullOrWhiteSpace(GetString(p, "sourceLocale")) ? "en" : GetString(p, "sourceLocale");
        string dstLang = string.IsNullOrWhiteSpace(GetString(p, "targetLocale")) ? "es" : GetString(p, "targetLocale");
        _store.EnsureProject(slug, safeName, "skyrimse", srcLang, dstLang);
        _store.EnsureBranch(slug, "main", "Main", "1.0", isPrimary: true);
        RecordCurrentStoreInRecents();
        return GetInitialState();
    }

    private object CreateBranch(JsonElement p)
    {
        LocProjStore store = RequireStore();
        ProjectSummaryDto proj = store.GetProjectSummary();
        string slug = GetString(p, "branchSlug").Trim();
        string display = GetString(p, "displayName").Trim();
        string version = GetString(p, "upstreamVersion").Trim();
        if (string.IsNullOrWhiteSpace(slug))
            throw new ArgumentException("Branch slug is required.");

        store.EnsureBranch(proj.ProjectId, slug, string.IsNullOrWhiteSpace(display) ? slug : display, string.IsNullOrWhiteSpace(version) ? slug : version, isPrimary: false);
        return new { branchSlug = slug, project = store.GetProjectSummary() };
    }

    private async Task<object> PickAndImportContainerAsync(JsonElement p)
    {
        LocProjStore store = RequireStore();
        string branchSlug = GetString(p, "branchSlug");
        ProjectSummaryDto proj = store.GetProjectSummary();
        long branchId = proj.Branches.First(b => b.BranchSlug == branchSlug).BranchId;

        string? filePath = RunFileDialog(false, "Localization & Mod Files (*.esp;*.esm;*.esl;*.pex;*.txt;*.xml;*.json)|*.esp;*.esm;*.esl;*.pex;*.txt;*.xml;*.json");
        if (string.IsNullOrEmpty(filePath))
            return new { cancelled = true, project = proj };

        (int added, int unchanged, int modified, int removed) diff = await ImportExtendedOrBethesdaFileAsync(store, branchId, filePath);
        return new { cancelled = false, fileName = Path.GetFileName(filePath), diff.added, diff.unchanged, diff.modified, diff.removed, project = store.GetProjectSummary() };
    }

    private object PickAndHydrateLegacy(JsonElement p)
    {
        LocProjStore store = RequireStore();
        string branchSlug = GetString(p, "branchSlug");
        long branchId = store.GetProjectSummary().Branches.First(b => b.BranchSlug == branchSlug).BranchId;

        string? filePath = RunFileDialog(false, "Legacy Translated Plugin (*.esp;*.esm;*.esl)|*.esp;*.esm;*.esl");
        if (string.IsNullOrEmpty(filePath))
            return new { cancelled = true };

        EspExtractionBundle legacy = EspUnitExtractor.Extract(EspTlvReader.ReadFile(filePath), SubrecordRegistry.LoadFromFile());
        int hydrated = store.HydrateFromLegacyUnits(branchId, legacy.Units, Path.GetFileName(filePath));
        (int checkedCount, int errors, int warnings) = store.RunQaAcrossBranch(branchSlug);
        return new { cancelled = false, hydrated, checkedCount, errors, warnings, project = store.GetProjectSummary() };
    }

    private object PropagateBranches(JsonElement p)
    {
        LocProjStore store = RequireStore();
        int copied = store.PropagateMatchingTranslations(p.GetProperty("sourceBranchId").GetInt64(), p.GetProperty("targetBranchId").GetInt64());
        return new { copiedCount = copied, project = store.GetProjectSummary() };
    }

    private static (int Added, int Unchanged, int Modified, int Removed) ImportContainerFile(LocProjStore store, long branchId, string filePath)
    {
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        if (ext == ".pex")
        {
            PexDocument pex = PexCallSiteAnalyzer.AnalyzeFile(filePath, PexAllowlistRegistry.LoadFromFile());
            return store.ImportContainerBundle(branchId, Path.Combine("scripts", Path.GetFileName(filePath)), ContainerKind.Pex,
                pex.RawBytes.Length, pex.Sha256Hex, null, [], PexCallSiteAnalyzer.ToTranslationUnits(pex), [], [], filePath);
        }

        if (ext == ".txt")
            return ImportSkyUiTxtContainer(store, branchId, filePath);

        ContainerKind kind = ext switch { ".esm" => ContainerKind.Esm, ".esl" => ContainerKind.Esl, _ => ContainerKind.Esp };
        EspExtractionBundle esp = EspUnitExtractor.Extract(EspTlvReader.ReadFile(filePath), SubrecordRegistry.LoadFromFile());
        return store.ImportContainerBundle(branchId, Path.GetFileName(filePath), kind, esp.Document.FileLength, esp.Document.Sha256Hex,
            esp.Document.Tes4Header.Flags, esp.Document.Masters, esp.Units, esp.Entities, esp.Edges, filePath);
    }

    private static (int, int, int, int) ImportSkyUiTxtContainer(LocProjStore store, long branchId, string filePath)
    {
        byte[] raw = File.ReadAllBytes(filePath);
        string sha = Convert.ToHexStringLower(SHA256.HashData(raw));
        Dictionary<string, string> entries = InterchangeCodecs.ReadSkyUiTxt(filePath);
        List<ExtractedTranslationUnit> units = entries.Select((kv, idx) => new ExtractedTranslationUnit(
            $"SKYUI|{Path.GetFileName(filePath)}|{kv.Key}", $"{idx + 1:X8}", "KYWD", kv.Key, "FULL", idx,
            StringTableKind.KeyValue, null, null, PexSafetyTier.Na, kv.Value,
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(kv.Value))), null, null, null, null)).ToList();
        return store.ImportContainerBundle(branchId, Path.GetFileName(filePath), ContainerKind.SkyUiTxt, raw.Length, sha, null, [], units, [], [], filePath);
    }

    #endregion

    #region Dynamic AI Discovery, CLI, MCP, & Batch Execution

    private Task<IReadOnlyList<DetectedAiEndpointDto>> DetectAiConnectionsAsync() =>
        _aiDetector.DetectAllAsync(_store is null ? null : Path.GetDirectoryName(_store.DatabasePath), CancellationToken.None);

    private Task<AiConnectionProbeResult> TestAiConnectionAsync(JsonElement p) =>
        _aiDetector.TestConnectionAsync(Deserialize<AiBatchRequest>(p), CancellationToken.None);

    private Task<IReadOnlyList<McpToolInfoDto>> ProbeMcpToolsAsync(JsonElement p)
    {
        string cmd = GetString(p, "mcpCommand");
        List<string> args = p.TryGetProperty("mcpArgs", out var a) && a.ValueKind == JsonValueKind.Array
            ? a.EnumerateArray().Select(x => x.GetString() ?? string.Empty).Where(s => s.Length > 0).ToList()
            : [];
        return _mcpClient.ProbeToolsAsync(cmd, args, CancellationToken.None);
    }

    private object BuildMcpServerSnippet()
    {
        string dbPath = _store?.DatabasePath ?? "<path-to-workspace.locproj>";
        string baseDir = AppContext.BaseDirectory;
        string? selfExe = Environment.ProcessPath;
        string cliExe = !string.IsNullOrWhiteSpace(selfExe) && File.Exists(selfExe) &&
                        Path.GetFileName(selfExe).StartsWith("ModLocalizationWorkbench", StringComparison.OrdinalIgnoreCase)
            ? selfExe
            : File.Exists(Path.Combine(baseDir, "ModLocalizationWorkbench.exe"))
                ? Path.Combine(baseDir, "ModLocalizationWorkbench.exe")
                : File.Exists(Path.Combine(baseDir, "ModTranslator.Cli.exe"))
                    ? Path.Combine(baseDir, "ModTranslator.Cli.exe")
                    : "ModLocalizationWorkbench.exe";

        var mcpConfig = new
        {
            mcpServers = new Dictionary<string, object>
            {
                ["mod-localization-workbench"] = new
                {
                    command = cliExe,
                    args = new[] { "mcp-serve", "--proj", dbPath }
                }
            }
        };

        return new
        {
            databasePath = dbPath,
            cliCommand = cliExe,
            configJson = JsonSerializer.Serialize(mcpConfig, new JsonSerializerOptions { WriteIndented = true })
        };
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
        var rigor = WorkspaceSessionStore.Load().DictionaryRigor ?? Domain.Dictionaries.DictionaryRigorConfig.Balanced;
        Func<IReadOnlyList<TranslationUnitRowDto>, IReadOnlyList<Domain.Dictionaries.SubSegmentTermHint>>? canonicalProvider = null;
        if (rigor.InjectN5IntoLlm)
        {
            var dictSnap = _dictRegistry.GetOrBuildSnapshot();
            if (dictSnap.LoadedDictionaryCount > 0)
            {
                var matcher = new Persistence.Sqlite.Dictionaries.StackedDictionaryMatcher(dictSnap);
                canonicalProvider = batch => matcher.ExtractCanonicalTermsForBatch(
                    batch.Select(u => (u.RecordSig, u.SubrecordSig, u.SourceText)));
            }
        }

        var results = await _aiCoordinator.RunBatchesAsync(jobId, req, eligible, store.LoadAllGlossaryTerms(), prog =>
        {
            string note = JsonSerializer.Serialize(new { jsonrpc = "2.0", method = "ai.progress", @params = prog }, JsonOpts);
            _emitNotification(note);
        }, CancellationToken.None, canonicalProvider);

        long branchId = store.GetProjectSummary().Branches.First(b => b.BranchSlug == req.BranchSlug).BranchId;
        var mapped = results.Select(r => (r.Item.UnitId, r.Item.TranslatedText, r.Item.Notes, r.QaPassed, r.QaJson, r.InTok, r.OutTok)).ToList();
        store.InsertAiCandidatesAsGateway(jobId, branchId, AiProviderMappings.ToDbProviderKind(req.ProviderKind), req.ModelId, eligible.Count, est.EstimatedInputTokens, mapped);
        return new { jobId, candidatesStored = mapped.Count };
    }

    private object ResolveAiCandidate(JsonElement p)
    {
        LocProjStore store = RequireStore();
        long candidateId = p.GetProperty("candidateId").GetInt64();
        if (!p.GetProperty("accept").GetBoolean())
        {
            store.RejectAiCandidate(candidateId);
            return new { rejected = true };
        }

        bool approve = p.TryGetProperty("approveImmediately", out JsonElement ap) && ap.GetBoolean();
        return store.AcceptAiCandidate(GetString(p, "branchSlug"), candidateId, approve);
    }

    #endregion
}
