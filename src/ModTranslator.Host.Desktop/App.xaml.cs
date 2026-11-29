using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using ModTranslator.Domain.Models;
using ModTranslator.Host.Desktop.Rpc;
using ModTranslator.Persistence.Sqlite;

namespace ModTranslator.Host.Desktop;

/// <summary>
/// Unified entry point supporting interactive WebView2 desktop launch, headless <c>--smoke-check</c>,
/// and embedded CLI/MCP commands (<c>version</c>, <c>inspect</c>, <c>bootstrap</c>, <c>export-package</c>, <c>mcp-serve</c>, ...).
/// </summary>
public partial class App : Application
{
    private const int AttachParentProcess = -1;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(int dwProcessId);

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Length > 0 && ModTranslator.Cli.Program.IsCliCommand(e.Args[0]))
        {
            if (!Console.IsOutputRedirected && !Console.IsInputRedirected)
                _ = AttachConsole(AttachParentProcess);

            int exitCode = ModTranslator.Cli.Program.RunCli(e.Args);
            Console.Out.Flush();
            Console.Error.Flush();
            Environment.Exit(exitCode);
            return;
        }

        if (e.Args.Contains("--smoke-check", StringComparer.OrdinalIgnoreCase))
        {
            await RunHeadlessSmokeCheckAsync(e.Args);
            return;
        }

        string? firstArg = e.Args.FirstOrDefault(a => !a.StartsWith('-'));
        bool isPluginArg = !string.IsNullOrEmpty(firstArg) && IsPluginSourceFile(firstArg) && File.Exists(firstArg);
        string? initialDb = isPluginArg ? null : (firstArg ?? DiscoverDefaultLocProj());
        string? pendingPlugin = isPluginArg ? Path.GetFullPath(firstArg!) : null;

        MainWindow window = new(initialDb, pendingPlugin);
        MainWindow = window;
        window.Show();
    }

    private static bool IsPluginSourceFile(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext is ".esp" or ".esm" or ".esl" or ".pex" or ".txt" or ".xml" or ".json";
    }

    private async Task RunHeadlessSmokeCheckAsync(string[] args)
    {
        try
        {
            if (!EmbeddedWebAssetProvider.HasIndexHtml())
                throw new FileNotFoundException("Missing built React UI bundle (neither disk wwwroot/index.html nor embedded resource found).");

            string? dbPath = args.FirstOrDefault(a => a.EndsWith(".locproj", StringComparison.OrdinalIgnoreCase) && File.Exists(a))
                             ?? DiscoverDefaultLocProj();
            if (string.IsNullOrEmpty(dbPath) || !File.Exists(dbPath))
                throw new FileNotFoundException("No .locproj database found for smoke check.");

            string activeBranchSlug;
            using (LocProjStore probe = new(dbPath))
            {
                ProjectSummaryDto summary = probe.GetProjectSummary();
                activeBranchSlug = (summary.Branches.FirstOrDefault(b => b.IsPrimary) ?? summary.Branches[0]).BranchSlug;
            }

            using JsonRpcDispatcher dispatcher = new(dbPath, _ => { });
            string summaryJson = await dispatcher.DispatchAsync("""{"jsonrpc":"2.0","id":"1","method":"app.getInitialState","params":{}}""");
            string pageReq = System.Text.Json.JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                id = "2",
                method = "units.queryPage",
                @params = new { branchSlug = activeBranchSlug, offset = 0, limit = 5 }
            });
            string pageJson = await dispatcher.DispatchAsync(pageReq);

            string? outFile = GetOptionValue(args, "--smoke-out");
            string report = $"SMOKE_CHECK_PASSED\ndb={dbPath}\nsummaryLen={summaryJson.Length}\npageLen={pageJson.Length}";
            if (!string.IsNullOrEmpty(outFile))
                await File.WriteAllTextAsync(outFile, report);

            Console.WriteLine(report);
            Shutdown(0);
        }
        catch (Exception ex)
        {
            string? outFile = GetOptionValue(args, "--smoke-out");
            if (!string.IsNullOrEmpty(outFile))
                await File.WriteAllTextAsync(outFile, $"SMOKE_CHECK_FAILED\n{ex}");
            Console.Error.WriteLine(ex);
            Shutdown(1);
        }
    }

    private static string? GetOptionValue(string[] args, string flag)
    {
        int idx = Array.FindIndex(args, a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));
        return idx >= 0 && idx + 1 < args.Length ? args[idx + 1] : null;
    }

    internal static string? DiscoverDefaultLocProj()
    {
        if (AppPaths.IsPortable)
            return FindLatestLocProj(AppPaths.PortableWorkspaceDir);

        foreach (string? root in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
        {
            if (string.IsNullOrEmpty(root)) continue;
            DirectoryInfo? dir = new(root);
            while (dir is not null)
            {
                string? latest = FindLatestLocProj(Path.Combine(dir.FullName, "workspace"));
                if (!string.IsNullOrEmpty(latest))
                    return latest;
                dir = dir.Parent;
            }
        }

        return null;
    }

    private static string? FindLatestLocProj(string workspaceDir) =>
        Directory.Exists(workspaceDir)
            ? Directory.EnumerateFiles(workspaceDir, "*.locproj").OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
            : null;
}
