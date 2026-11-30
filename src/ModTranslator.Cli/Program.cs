using ModTranslator.Binary.Bethesda.Config;
using ModTranslator.Binary.Bethesda.Esp;
using ModTranslator.Binary.Bethesda.Pex;
using ModTranslator.Cli.Mcp;
using ModTranslator.Domain.Models;
using ModTranslator.Formats.Exchange;
using ModTranslator.Persistence.Sqlite;

namespace ModTranslator.Cli;

/// <summary>
/// Command-line entry point for inspecting Bethesda binaries, bootstrapping multi-branch
/// <c>.locproj</c> SQLite workspaces, serving MCP <c>stdio</c> tools, and exporting DSD/FOMOD release packages.
/// </summary>
public static class Program
{
    private static readonly HashSet<string> KnownCommands = new(StringComparer.OrdinalIgnoreCase)
    {
        "version", "--version", "inspect", "bootstrap", "export-package", "mcp-serve",
        "status", "mcp-call", "review-ops", "import", "help", "--help", "-h"
    };

    /// <summary>Returns true when the first CLI argument matches a supported headless/MCP command.</summary>
    public static bool IsCliCommand(string? arg) => !string.IsNullOrWhiteSpace(arg) && KnownCommands.Contains(arg);

    public static int Main(string[] args) => RunCli(args);

    /// <summary>Executes CLI and MCP commands (shared by both standalone ModTranslator.Cli and unified ModLocalizationWorkbench.exe).</summary>
    public static int RunCli(string[] args)
    {
        if (args.Length == 0)
            return PrintUsage();

        string cmd = args[0].ToLowerInvariant();
        try
        {
            return cmd switch
            {
                "version" or "--version" => PrintVersion(),
                "help" or "--help" or "-h" => PrintUsage(0),
                "inspect" => RunInspect(args),
                "bootstrap" => RunBootstrap(args),
                "export-package" => RunExportPackage(args),
                "mcp-serve" => RunMcpServe(args),
                "status" => CliBatchCommands.RunStatus(ParseMultiOptions(args.Skip(1).ToArray()).Map),
                "mcp-call" => CliBatchCommands.RunMcpCall(ParseMultiOptions(args.Skip(1).ToArray()).Map),
                "review-ops" => CliBatchCommands.RunReviewOps(ParseMultiOptions(args.Skip(1).ToArray()).Map),
                "import" => CliBatchCommands.RunImportContainer(ParseMultiOptions(args.Skip(1).ToArray()).Map),
                _ => PrintUnknown(args[0])
            };
        }
        catch (Exception ex)
        {
            if (cmd == "mcp-call")
            {
                string jsonErr = System.Text.Json.JsonSerializer.Serialize(new
                {
                    error = new { code = -32000, message = ex.Message, type = ex.GetType().Name }
                });
                Console.Error.WriteLine(jsonErr);
            }
            else
            {
                Console.Error.WriteLine($"Error: {ex.Message}");
            }

            return 1;
        }
    }

    private static int PrintVersion()
    {
        var asm = System.Reflection.Assembly.GetEntryAssembly() ?? typeof(Program).Assembly;
        string name = asm.GetName().Name ?? "ModLocalizationWorkbench";
        string version = asm
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
            .FirstOrDefault()?.InformationalVersion ?? "unknown";
        Console.WriteLine($"{name} {version.Split('+')[0]}");
        return 0;
    }

    private static int RunMcpServe(string[] args)
    {
        if (args.Any(a => a is "--help" or "-h"))
        {
            Console.WriteLine("Usage: ModLocalizationWorkbench mcp-serve --proj <path.locproj> [--workspace-state <path>]");
            return 0;
        }

        (Dictionary<string, string> opts, _) = ParseMultiOptions(args.Skip(1).ToArray());
        if (!opts.TryGetValue("--proj", out string? projPath) || string.IsNullOrWhiteSpace(projPath))
            throw new ArgumentException("Missing required option: --proj <path.locproj>");

        opts.TryGetValue("--workspace-state", out string? statePath);
        using LocProjStore store = new(projPath);
        LocProjMcpServer server = new(store, workspaceStatePathOverride: statePath);
        Console.Error.WriteLine($"[MCP] Serving {Path.GetFileName(projPath)} over stdio...");
        Console.Error.Flush();
        server.RunAsync().GetAwaiter().GetResult();
        return 0;
    }

    private static int RunInspect(string[] args)
    {
        if (args.Length < 2) return PrintUsage();
        string path = args[1];
        if (path.EndsWith(".pex", StringComparison.OrdinalIgnoreCase))
        {
            PexAllowlistRegistry allowlist = PexAllowlistRegistry.LoadFromFile();
            PexDocument pex = PexCallSiteAnalyzer.AnalyzeFile(path, allowlist);
            int t1 = pex.AnalyzedStrings.Count(s => s.SafetyTier == PexSafetyTier.Tier1UiSafe);
            int t2 = pex.AnalyzedStrings.Count(s => s.SafetyTier == PexSafetyTier.Tier2ReviewGated);
            int t3 = pex.AnalyzedStrings.Count(s => s.SafetyTier == PexSafetyTier.Tier3StructuralLocked);
            Console.WriteLine($"PEX {pex.FileName} | SHA256={pex.Sha256Hex[..16]} | Strings={pex.RawStringTable.Count} | T1={t1} T2={t2} T3={t3}");
            return 0;
        }

        SubrecordRegistry reg = SubrecordRegistry.LoadFromFile();
        EspExtractionBundle bundle = EspUnitExtractor.Extract(EspTlvReader.ReadFile(path), reg);
        Console.WriteLine($"ESP {bundle.Document.FileName} | SHA256={bundle.Document.Sha256Hex[..16]} | Masters={bundle.Document.Masters.Count} | Units={bundle.Units.Count} | Entities={bundle.Entities.Count}");
        return 0;
    }

    private static int RunBootstrap(string[] args)
    {
        (Dictionary<string, string> opts, List<string> branchSpecs) = ParseMultiOptions(args.Skip(1).ToArray());
        string outDb = opts["--out"];
        string projectId = opts.GetValueOrDefault("--id", "skyrimse-localization");
        string projectName = opts.GetValueOrDefault("--name", "Skyrim SE Localization Project");
        string targetLocale = opts.GetValueOrDefault("--locale", "es");

        SubrecordRegistry reg = SubrecordRegistry.LoadFromFile();
        PexAllowlistRegistry allowlist = PexAllowlistRegistry.LoadFromFile();
        if (File.Exists(outDb)) File.Delete(outDb);

        using LocProjStore store = new(outDb);
        store.EnsureProject(projectId, projectName, "skyrimse", "en", targetLocale);
        SeedDefaultSkyrimGlossary(store, projectId);

        EspExtractionBundle? legacyEsp = opts.TryGetValue("--legacy-esp", out string? legPath) && File.Exists(legPath)
            ? EspUnitExtractor.Extract(EspTlvReader.ReadFile(legPath), reg)
            : null;

        ImportAllBranches(store, reg, allowlist, projectId, branchSpecs, legacyEsp);
        Console.WriteLine($"Bootstrapped {outDb} ({branchSpecs.Count} branch(es)).");
        return 0;
    }

    private static void ImportAllBranches(
        LocProjStore store,
        SubrecordRegistry reg,
        PexAllowlistRegistry allowlist,
        string projectId,
        List<string> branchSpecs,
        EspExtractionBundle? legacyEsp)
    {
        for (int i = 0; i < branchSpecs.Count; i++)
        {
            string[] parts = branchSpecs[i].Split('|');
            if (parts.Length < 3) throw new ArgumentException($"Invalid --branch spec '{branchSpecs[i]}'. Expected slug|displayName|espPath[|pexPath].");
            long bid = store.EnsureBranch(projectId, parts[0], parts[1], parts[0], isPrimary: i == branchSpecs.Count - 1);
            ImportBranchFiles(store, reg, allowlist, bid, parts[2], parts.Length > 3 ? parts[3] : null);

            int hydrated = legacyEsp is not null ? store.HydrateFromLegacyUnits(bid, legacyEsp.Units, "legacy-esp") : 0;
            (int checkedCount, int errors, int warns) = store.RunQaAcrossBranch(parts[0]);
            Console.WriteLine($"  Branch '{parts[0]}': hydrated={hydrated} | QA checked={checkedCount} errors={errors} warns={warns}");
        }
    }

    private static int RunExportPackage(string[] args)
    {
        (Dictionary<string, string> opts, _) = ParseMultiOptions(args.Skip(1).ToArray());
        using LocProjStore store = new(opts["--proj"]);
        ProjectSummaryDto summary = store.GetProjectSummary();
        PexAllowlistRegistry allowlist = PexAllowlistRegistry.LoadFromFile();
        HashSet<HitlState> allowed = [HitlState.HumanEdited, HitlState.Approved, HitlState.Locked];

        List<BranchBuildInput> inputs = summary.Branches.Select((b, idx) =>
        {
            string plugin = opts.GetValueOrDefault("--plugin")
                            ?? b.Containers.FirstOrDefault(c => c.EndsWith(".esp", StringComparison.OrdinalIgnoreCase) || c.EndsWith(".esm", StringComparison.OrdinalIgnoreCase))
                            ?? "Plugin.esp";
            return new BranchBuildInput(
                b.BranchSlug, $"{idx + 1:D2}_{b.BranchSlug}", b.DisplayName, $"DSD localization for {b.DisplayName}",
                b.IsPrimary, Path.GetFileName(plugin), summary.TargetLocale,
                store.LoadExportUnits(b.BranchSlug, allowed),
                CliBatchCommands.ResolveBranchPexPath(store, b.BranchSlug, opts));
        }).ToList();

        string? optFolder = Directory.Exists(Path.Combine(opts["--out"], "03_Posters_ES")) ? "03_Posters_ES" : null;
        ReleaseBuildSummary result = ReleasePackageExporter.BuildDsdFomodPackage(
            opts["--out"],
            opts.GetValueOrDefault("--name", summary.Name),
            opts.GetValueOrDefault("--author", "Translator"),
            opts.GetValueOrDefault("--version", "1.0.0"),
            opts.GetValueOrDefault("--website", "https://example.invalid"),
            $"Zero-ESP-overwrite DSD package for {summary.Name}.",
            inputs.FirstOrDefault()?.PluginFileName ?? "Plugin.esp",
            inputs,
            allowlist,
            optFolder);

        Console.WriteLine($"Exported DSD/FOMOD package to {result.OutputDir}: dsdEntries={result.TotalDsdEntries}, pexPatched={result.PatchedPexFiles}");
        return 0;
    }

    private static void ImportBranchFiles(LocProjStore store, SubrecordRegistry reg, PexAllowlistRegistry allowlist, long branchId, string espPath, string? pexPath)
    {
        EspExtractionBundle esp = EspUnitExtractor.Extract(EspTlvReader.ReadFile(espPath), reg);
        store.ImportContainerBundle(branchId, Path.GetFileName(espPath), ContainerKind.Esp, esp.Document.FileLength, esp.Document.Sha256Hex,
            esp.Document.Tes4Header.Flags, esp.Document.Masters, esp.Units, esp.Entities, esp.Edges, espPath);

        if (!string.IsNullOrWhiteSpace(pexPath) && File.Exists(pexPath))
        {
            PexDocument pex = PexCallSiteAnalyzer.AnalyzeFile(pexPath, allowlist);
            IReadOnlyList<ExtractedTranslationUnit> pexUnits = PexCallSiteAnalyzer.ToTranslationUnits(pex);
            store.ImportContainerBundle(branchId, Path.Combine("scripts", Path.GetFileName(pexPath)), ContainerKind.Pex,
                pex.RawBytes.Length, pex.Sha256Hex, null, [], pexUnits, [], [], pexPath);
        }
    }

    private static void SeedDefaultSkyrimGlossary(LocProjStore store, string projectId)
    {
        store.UpsertGlossaryTerm(projectId, "Whiterun", "Carrera Blanca", GlossaryTermKind.Preferred, "ANY", "Canonical Skyrim Spanish");
        store.UpsertGlossaryTerm(projectId, "Dragonborn", "Sangre de Dragón", GlossaryTermKind.Preferred, "ANY", "Canonical Skyrim Spanish");
        store.UpsertGlossaryTerm(projectId, "Solitude", "Soledad", GlossaryTermKind.Preferred, "ANY", "Canonical Skyrim Spanish");
        store.UpsertGlossaryTerm(projectId, "Windhelm", "Ventalia", GlossaryTermKind.Preferred, "ANY", "Canonical Skyrim Spanish");
    }

    private static (Dictionary<string, string> Map, List<string> Branches) ParseMultiOptions(string[] args)
    {
        Dictionary<string, string> map = new(StringComparer.OrdinalIgnoreCase);
        List<string> branches = [];
        for (int i = 0; i < args.Length; i++)
        {
            string key = args[i];
            if (!key.StartsWith("--", StringComparison.Ordinal)) continue;
            bool hasVal = i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal);
            string val = hasVal ? args[++i] : "true";
            if (key.Equals("--branch", StringComparison.OrdinalIgnoreCase)) branches.Add(val);
            map[key] = val;
        }
        return (map, branches);
    }

    private static int PrintUnknown(string cmd) { Console.Error.WriteLine($"Unknown command: {cmd}"); return PrintUsage(1); }
    private static int PrintUsage(int exitCode = 1)
    {
        Console.WriteLine("Usage: ModLocalizationWorkbench <version|inspect|bootstrap|export-package|mcp-serve|status|mcp-call|review-ops|import> [options]");
        return exitCode;
    }
}
