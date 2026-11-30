using System.IO;
using ModTranslator.Persistence.Sqlite;

namespace ModTranslator.Host.Desktop;

/// <summary>
/// Resolves where the desktop host stores per-user runtime data. Delegates to <see cref="AppDataPaths"/>
/// so Desktop and CLI/MCP always resolve the exact same <c>workspace.state.json</c> location.
/// </summary>
internal static class AppPaths
{
    /// <summary>True when the portable marker file ships beside the executable.</summary>
    public static bool IsPortable => AppDataPaths.IsPortable;

    /// <summary>Root folder for WebView2 profile data and other per-user state.</summary>
    public static string DataRoot => AppDataPaths.ResolveDataRoot();

    /// <summary>WebView2 user-data folder (cookies, local storage, cache).</summary>
    public static string WebViewUserData => Path.Combine(DataRoot, "WebView2");

    /// <summary>Folder scanned for the most recent <c>.locproj</c> when no project is passed on the command line (portable mode only).</summary>
    public static string PortableWorkspaceDir => Path.Combine(AppContext.BaseDirectory, "workspace");
}
