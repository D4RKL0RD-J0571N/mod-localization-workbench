using System.Security.Cryptography;
using System.Text.Json;
using ModTranslator.Binary.Bethesda.Config;
using ModTranslator.Binary.Bethesda.Esp;
using ModTranslator.Binary.Bethesda.Pex;
using ModTranslator.Cli.Mcp;
using ModTranslator.Domain.Models;
using ModTranslator.Formats.Exchange;
using ModTranslator.Persistence.Sqlite;

namespace ModTranslator.Cli;

/// <summary>
/// Non-interactive CLI subcommands for project status inspection, direct MCP tool calls,
/// and human-authorized batch review, propagation, and QA execution.
/// </summary>
public static class CliBatchCommands
{
    #region Status & Direct MCP Invocation

    /// <summary>
    /// Prints branch progress, facet counts, and asset task counts as JSON.
    /// </summary>
    public static int RunStatus(Dictionary<string, string> opts)
    {
        if (HasHelpFlag(opts))
        {
            Console.WriteLine("Usage: ModLocalizationWorkbench status --proj <path.locproj>");
            return 0;
        }

        string projPath = RequireOption(opts, "--proj");
        using LocProjStore store = new(projPath);
        ProjectSummaryDto summary = store.GetProjectSummary();
        var branchStats = summary.Branches.Select(b =>
        {
            UnitPageResult page = store.QueryUnitsPage(new UnitQueryFilter(b.BranchSlug, 0, 1));
            var assets = store.LoadAssetTasks(b.BranchSlug);
            return new
            {
                b.BranchSlug, b.DisplayName, b.TotalUnits, b.TranslatedUnits, b.ApprovedUnits,
                page.StateCounts, page.QaCounts,
                assetTasks = assets.Count,
                assetsApproved = assets.Count(a => a.QaStatus is "TEXT_APPROVED" or "RENDERED" or "QA_PASSED")
            };
        }).ToList();

        Console.WriteLine(JsonSerializer.Serialize(new { summary.ProjectId, summary.Name, branches = branchStats }, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }

    /// <summary>
    /// Invokes a built-in <see cref="LocProjMcpServer"/> tool once (or lists tool schemas via <c>--list-tools</c>) and prints JSON.
    /// </summary>
    public static int RunMcpCall(Dictionary<string, string> opts)
    {
        if (HasHelpFlag(opts))
        {
            Console.WriteLine("Usage: ModLocalizationWorkbench mcp-call [--list-tools] | [--proj <path.locproj> --tool <name> (--args <json> | --args-file <path.json>)]");
            return 0;
        }

        if (opts.ContainsKey("--list-tools"))
        {
            Console.WriteLine(LocProjMcpServer.GetToolCatalogJson());
            return 0;
        }

        string projPath = RequireOption(opts, "--proj");
        string tool = RequireOption(opts, "--tool");
        opts.TryGetValue("--workspace-state", out string? statePath);
        using LocProjStore store = new(projPath);
        LocProjMcpServer server = new(store, workspaceStatePathOverride: statePath);
        string rawArgs = opts.TryGetValue("--args-file", out string? argsFile)
            ? File.ReadAllText(argsFile)
            : opts.GetValueOrDefault("--args", "{}");

        using JsonDocument doc = JsonDocument.Parse(rawArgs);
        Console.WriteLine(server.ExecuteToolDirectJson(tool, doc.RootElement));
        return 0;
    }

    private static bool HasHelpFlag(Dictionary<string, string> opts) =>
        opts.ContainsKey("--help") || opts.ContainsKey("-h");

    private static string RequireOption(Dictionary<string, string> opts, string flag)
    {
        if (!opts.TryGetValue(flag, out string? val) || string.IsNullOrWhiteSpace(val))
            throw new ArgumentException($"Missing required option: {flag}");
        return val;
    }

    #endregion

    #region Human-Authorized Batch Review & Path Resolution

    /// <summary>
    /// Executes an explicit human-authorized batch action (accept clean AI, approve, copy-source, propagate, or QA).
    /// </summary>
    public static int RunReviewOps(Dictionary<string, string> opts)
    {
        using LocProjStore store = new(opts["--proj"]);
        string branch = opts["--branch"];
        string action = opts["--action"].ToLowerInvariant();
        if (action == "run-qa")
        {
            var qa = store.RunQaAcrossBranch(branch);
            Console.WriteLine(JsonSerializer.Serialize(new { branch, qa.Checked, qa.Errors, qa.Warnings }));
            return 0;
        }

        if (action == "propagate-same-source")
        {
            bool across = opts.ContainsKey("--across-branches");
            bool approveProp = opts.ContainsKey("--approve-propagated");
            PropagateSameSourceResult prop = store.PropagateIdenticalSources(new PropagateSameSourceRequest(branch, null, across, approveProp));
            Console.WriteLine(JsonSerializer.Serialize(prop));
            return 0;
        }

        return ExecuteBulkReviewAction(store, branch, action, opts);
    }

    private static int ExecuteBulkReviewAction(LocProjStore store, string branch, string action, Dictionary<string, string> opts)
    {
        BulkTransitionAction bulkAction = action switch
        {
            "accept-clean-ai" => BulkTransitionAction.AcceptCleanAiCandidates,
            "approve-qa-clean" => BulkTransitionAction.ApproveQaClean,
            "copy-source-approve" => BulkTransitionAction.CopySourceAndApprove,
            "mark-needs-review" => BulkTransitionAction.MarkNeedsReview,
            _ => throw new ArgumentException($"Unknown --action: {action}")
        };

        UnitQueryFilter filter = BuildFilterFromOpts(branch, opts);
        bool dryRun = opts.ContainsKey("--dry-run");
        bool allowApproved = opts.ContainsKey("--allow-approved");
        DataOperationResult res = store.ExecuteBulkStateTransition(
            new BulkStateTransitionRequest(branch, BatchScopeKind.CurrentFilter, null, filter, bulkAction, dryRun, allowApproved));
        Console.WriteLine(JsonSerializer.Serialize(res));
        return 0;
    }

    private static UnitQueryFilter BuildFilterFromOpts(string branch, Dictionary<string, string> opts)
    {
        List<string>? recSigs = opts.TryGetValue("--record-sigs", out string? csv) && !string.IsNullOrWhiteSpace(csv)
            ? csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList()
            : null;
        SearchMode mode = opts.TryGetValue("--search-mode", out string? sm) && Enum.TryParse<SearchMode>(sm, true, out var parsed)
            ? parsed
            : SearchMode.Smart;
        List<HitlState>? states = opts.TryGetValue("--states", out string? stCsv) && !string.IsNullOrWhiteSpace(stCsv)
            ? stCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(s => Enum.Parse<HitlState>(s, true)).ToList()
            : null;
        List<QaSeverity>? qas = opts.TryGetValue("--qa-severities", out string? qaCsv) && !string.IsNullOrWhiteSpace(qaCsv)
            ? qaCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(s => Enum.Parse<QaSeverity>(s, true)).ToList()
            : null;
        return new UnitQueryFilter(branch, 0, 500, HitlStates: states, QaSeverities: qas, RecordSigs: recSigs, SearchQuery: opts.GetValueOrDefault("--search"), SearchMode: mode);
    }

    /// <summary>
    /// Imports or refreshes a single ESP/ESM/ESL/PEX container into an existing branch with 4-way diffing.
    /// </summary>
    public static int RunImportContainer(Dictionary<string, string> opts)
    {
        using LocProjStore store = new(opts["--proj"]);
        string branchSlug = opts["--branch"];
        string filePath = opts["--file"];
        long branchId = store.GetProjectSummary().Branches.First(b => b.BranchSlug == branchSlug).BranchId;
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        (int added, int unchanged, int modified, int removed) diff;
        if (ext == ".pex")
        {
            PexDocument pex = PexCallSiteAnalyzer.AnalyzeFile(filePath, PexAllowlistRegistry.LoadFromFile());
            diff = store.ImportContainerBundle(branchId, Path.Combine("scripts", Path.GetFileName(filePath)), ContainerKind.Pex,
                pex.RawBytes.Length, pex.Sha256Hex, null, [], PexCallSiteAnalyzer.ToTranslationUnits(pex), [], [], filePath);
        }
        else
        {
            ContainerKind kind = ext switch { ".esm" => ContainerKind.Esm, ".esl" => ContainerKind.Esl, _ => ContainerKind.Esp };
            EspExtractionBundle esp = EspUnitExtractor.Extract(EspTlvReader.ReadFile(filePath), SubrecordRegistry.LoadFromFile());
            diff = store.ImportContainerBundle(branchId, Path.GetFileName(filePath), kind, esp.Document.FileLength, esp.Document.Sha256Hex,
                esp.Document.Tes4Header.Flags, esp.Document.Masters, esp.Units, esp.Entities, esp.Edges, filePath);
        }
        Console.WriteLine(JsonSerializer.Serialize(new { branchSlug, file = Path.GetFileName(filePath), diff.added, diff.unchanged, diff.modified, diff.removed }));
        return 0;
    }

    /// <summary>
    /// Resolves a branch's <c>.pex</c> source path from explicit CLI options, stored DB path, or SHA-256 disk scan.
    /// </summary>
    public static string? ResolveBranchPexPath(LocProjStore store, string branchSlug, Dictionary<string, string> opts)
    {
        if (opts.TryGetValue($"--pex-{branchSlug}", out string? explicitPath) && File.Exists(explicitPath))
            return explicitPath;

        var pexEntry = store.GetBranchContainerPaths(branchSlug)
            .FirstOrDefault(c => string.Equals(c.ContainerKind, "PEX", StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrEmpty(pexEntry.RelativePath))
            return null;
        if (!string.IsNullOrEmpty(pexEntry.SourceFilePath) && File.Exists(pexEntry.SourceFilePath))
            return pexEntry.SourceFilePath;

        string? dbDir = Path.GetDirectoryName(store.DatabasePath);
        if (string.IsNullOrEmpty(dbDir) || !Directory.Exists(dbDir))
            return null;

        return Directory.EnumerateFiles(dbDir, Path.GetFileName(pexEntry.RelativePath), SearchOption.AllDirectories)
            .FirstOrDefault(f => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(f))) == pexEntry.Sha256Hex);
    }

    #endregion
}
