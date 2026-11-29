using System.IO;
using System.Reflection;
using Microsoft.Web.WebView2.Core;

namespace ModTranslator.Host.Desktop;

/// <summary>
/// Serves the React UI bundle to WebView2 either from an external <c>wwwroot/</c> folder (development override)
/// or directly from embedded assembly resources when packaged as a single-file <c>ModLocalizationWorkbench.exe</c>.
/// </summary>
internal static class EmbeddedWebAssetProvider
{
    private const string VirtualOriginPrefix = "https://workbench.app/";

    private static readonly Dictionary<string, string> MimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".js"] = "application/javascript; charset=utf-8",
        [".mjs"] = "application/javascript; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".json"] = "application/json; charset=utf-8",
        [".svg"] = "image/svg+xml",
        [".png"] = "image/png",
        [".ico"] = "image/x-icon",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".woff"] = "font/woff",
        [".woff2"] = "font/woff2",
        [".ttf"] = "font/ttf",
        [".map"] = "application/json; charset=utf-8"
    };

    /// <summary>Returns true when either a disk <c>wwwroot/index.html</c> or embedded <c>wwwroot/index.html</c> resource exists.</summary>
    public static bool HasIndexHtml()
    {
        if (File.Exists(Path.Combine(AppContext.BaseDirectory, "wwwroot", "index.html")))
            return true;

        return typeof(EmbeddedWebAssetProvider).Assembly.GetManifestResourceInfo("wwwroot/index.html") is not null;
    }

    /// <summary>
    /// Configures <c>https://workbench.app/*</c> for a WebView2 instance, using folder mapping in development
    /// and zero-extraction embedded stream serving in single-file distributions.
    /// </summary>
    public static void Attach(CoreWebView2 core)
    {
        string diskRoot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        if (File.Exists(Path.Combine(diskRoot, "index.html")))
        {
            core.SetVirtualHostNameToFolderMapping("workbench.app", diskRoot, CoreWebView2HostResourceAccessKind.Allow);
            return;
        }

        core.AddWebResourceRequestedFilter($"{VirtualOriginPrefix}*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += OnWebResourceRequested;
    }

    private static void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (sender is not CoreWebView2 core)
            return;

        if (!Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out Uri? uri))
            return;

        string relative = uri.AbsolutePath.TrimStart('/');
        if (string.IsNullOrEmpty(relative))
            relative = "index.html";

        string resourceName = $"wwwroot/{relative.Replace('\\', '/')}";
        Assembly asm = typeof(EmbeddedWebAssetProvider).Assembly;
        using Stream? raw = asm.GetManifestResourceStream(resourceName)
                            ?? (relative.Contains('.') ? null : asm.GetManifestResourceStream("wwwroot/index.html"));

        if (raw is null)
        {
            e.Response = core.Environment.CreateWebResourceResponse(Stream.Null, 404, "Not Found", "Content-Type: text/plain");
            return;
        }

        MemoryStream buffer = new();
        raw.CopyTo(buffer);
        buffer.Position = 0;

        string ext = Path.GetExtension(relative);
        string mime = MimeTypes.TryGetValue(ext, out string? mapped) ? mapped : "application/octet-stream";
        e.Response = core.Environment.CreateWebResourceResponse(buffer, 200, "OK", $"Content-Type: {mime}\r\nCache-Control: no-cache");
    }
}
