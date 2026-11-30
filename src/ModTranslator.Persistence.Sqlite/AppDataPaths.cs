namespace ModTranslator.Persistence.Sqlite;

/// <summary>
/// Shared portable-aware data directory and <c>workspace.state.json</c> path resolver used by both
/// <c>ModTranslator.Host.Desktop</c> and <c>ModTranslator.Cli</c> (<c>mcp-serve</c> / <c>mcp-call</c>).
/// </summary>
public static class AppDataPaths
{
    private const string PortableMarkerFileName = "portable.txt";

    /// <summary>True when <c>portable.txt</c> sits beside the executable.</summary>
    public static bool IsPortable => File.Exists(Path.Combine(AppContext.BaseDirectory, PortableMarkerFileName));

    /// <summary>Resolves the active data root (<c>./data</c> in portable mode, or <c>%LocalAppData%\ModLocalizationWorkbench</c>).</summary>
    public static string ResolveDataRoot()
    {
        string? envRoot = Environment.GetEnvironmentVariable("MODWORKBENCH_DATA_ROOT");
        if (!string.IsNullOrWhiteSpace(envRoot))
            return Path.GetFullPath(envRoot.Trim());

        if (IsPortable || File.Exists(Path.Combine(AppContext.BaseDirectory, "data", "workspace.state.json")))
            return Path.Combine(AppContext.BaseDirectory, "data");

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ModLocalizationWorkbench");
    }

    /// <summary>Resolves the active <c>workspace.state.json</c> path with optional CLI/env overrides.</summary>
    public static string ResolveWorkspaceStatePath(string? explicitOverride = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitOverride))
            return Path.GetFullPath(explicitOverride.Trim());

        string? envPath = Environment.GetEnvironmentVariable("MODWORKBENCH_STATE_PATH");
        if (!string.IsNullOrWhiteSpace(envPath))
            return Path.GetFullPath(envPath.Trim());

        return Path.Combine(ResolveDataRoot(), "workspace.state.json");
    }
}
