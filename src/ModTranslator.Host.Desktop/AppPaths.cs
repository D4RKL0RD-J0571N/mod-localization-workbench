using System.IO;

namespace ModTranslator.Host.Desktop;

/// <summary>
/// Resolves where the desktop host stores per-user runtime data. When a <c>portable.txt</c> marker sits
/// next to the executable, everything stays inside the application folder so it can be moved or run
/// from removable media without touching the user profile.
/// </summary>
internal static class AppPaths
{
    private const string PortableMarkerFileName = "portable.txt";

    /// <summary>True when the portable marker file ships beside the executable.</summary>
    public static bool IsPortable => File.Exists(Path.Combine(AppContext.BaseDirectory, PortableMarkerFileName));

    /// <summary>Root folder for WebView2 profile data and other per-user state.</summary>
    public static string DataRoot => IsPortable
        ? Path.Combine(AppContext.BaseDirectory, "data")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ModLocalizationWorkbench");

    /// <summary>WebView2 user-data folder (cookies, local storage, cache).</summary>
    public static string WebViewUserData => Path.Combine(DataRoot, "WebView2");

    /// <summary>Folder scanned for the most recent <c>.locproj</c> when no project is passed on the command line (portable mode only).</summary>
    public static string PortableWorkspaceDir => Path.Combine(AppContext.BaseDirectory, "workspace");
}
