using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;
using ModTranslator.Host.Desktop.Rpc;

namespace ModTranslator.Host.Desktop;

/// <summary>
/// Matte-themed WebView2 host window dispatching JSON-RPC 2.0 calls and native file drops to the in-process .NET 9 engine.
/// </summary>
public partial class MainWindow : Window
{
    private readonly JsonRpcDispatcher _dispatcher;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public MainWindow(string? initialLocProjPath, string? pendingPluginPath = null)
    {
        InitializeComponent();
        _dispatcher = new JsonRpcDispatcher(initialLocProjPath, EmitNotification, pendingPluginPath);
        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        PreviewDragOver += OnPreviewDragOver;
        Drop += OnFilesDrop;
        Closed += (_, _) => _dispatcher.Dispose();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        int dark = 1;
        _ = DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, AppPaths.WebViewUserData);
        await WorkbenchWebView.EnsureCoreWebView2Async(env);

        string wwwroot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        WorkbenchWebView.CoreWebView2.SetVirtualHostNameToFolderMapping("workbench.app", wwwroot, CoreWebView2HostResourceAccessKind.Allow);
        WorkbenchWebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
        WorkbenchWebView.CoreWebView2.WebMessageReceived += OnWebMessageReceived;
        WorkbenchWebView.Source = new Uri("https://workbench.app/index.html");
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string requestJson = e.WebMessageAsJson;
        _ = Task.Run(async () =>
        {
            string responseJson = await _dispatcher.DispatchAsync(requestJson);
            await Dispatcher.InvokeAsync(() => WorkbenchWebView.CoreWebView2?.PostWebMessageAsJson(responseJson));
        });
    }

    private void EmitNotification(string json)
    {
        _ = Dispatcher.InvokeAsync(() => WorkbenchWebView.CoreWebView2?.PostWebMessageAsJson(json));
    }

    private void OnPreviewDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnFilesDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
            return;

        string[]? files = e.Data.GetData(DataFormats.FileDrop) as string[];
        if (files is null || files.Length == 0)
            return;

        string payload = JsonSerializer.Serialize(new { jsonrpc = "2.0", method = "host.filesDropped", @params = new { paths = files } });
        EmitNotification(payload);
        e.Handled = true;
    }
}
