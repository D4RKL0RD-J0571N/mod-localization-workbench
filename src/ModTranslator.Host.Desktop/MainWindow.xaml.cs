using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using ModTranslator.Host.Desktop.Rpc;

namespace ModTranslator.Host.Desktop;

/// <summary>
/// Matte-themed WebView2 host window dispatching JSON-RPC 2.0 calls, native file drops, and BroadcastChannel pop-out windows.
/// </summary>
public partial class MainWindow : Window
{
    private readonly JsonRpcDispatcher _dispatcher;
    private readonly List<Window> _popoutWindows = [];
    private readonly DispatcherTimer _mcpSyncTimer;
    private CoreWebView2Environment? _webViewEnv;
    private long _lastSeenCandidateId;
    private int _lastSeenCandidateTotal;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public MainWindow(string? initialLocProjPath, string? pendingPluginPath = null)
    {
        InitializeComponent();
        _dispatcher = new JsonRpcDispatcher(initialLocProjPath, EmitNotification, pendingPluginPath);
        (_lastSeenCandidateId, _lastSeenCandidateTotal, _) = _dispatcher.PeekCandidateWatermark();
        _mcpSyncTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _mcpSyncTimer.Tick += OnMcpSyncTick;

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        PreviewDragOver += OnPreviewDragOver;
        Drop += OnFilesDrop;
        Closed += OnMainWindowClosed;
    }

    private void OnMcpSyncTick(object? sender, EventArgs e)
    {
        (long maxId, int totalCount, string latestJobId) = _dispatcher.PeekCandidateWatermark();
        if (maxId > _lastSeenCandidateId)
        {
            int newCount = Math.Max(1, totalCount - _lastSeenCandidateTotal);
            _lastSeenCandidateId = maxId;
            _lastSeenCandidateTotal = totalCount;
            string payload = JsonSerializer.Serialize(new
            {
                jsonrpc = "2.0",
                method = "host.projectExternallyUpdated",
                @params = new { reason = "ai_candidates", latestJobId, newCount, maxCandidateId = maxId }
            });
            EmitNotification(payload);
        }
        else if (maxId < _lastSeenCandidateId)
        {
            _lastSeenCandidateId = maxId;
            _lastSeenCandidateTotal = totalCount;
        }
    }

    private void OnMainWindowClosed(object? sender, EventArgs e)
    {
        _mcpSyncTimer.Stop();
        foreach (Window child in _popoutWindows.ToArray())
        {
            try { child.Close(); } catch { /* ignore already-closed child windows */ }
        }

        _popoutWindows.Clear();
        _dispatcher.Dispose();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        ApplyDarkTitleBar(this);
    }

    private static void ApplyDarkTitleBar(Window window)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        int dark = 1;
        _ = DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _webViewEnv = await CoreWebView2Environment.CreateAsync(null, AppPaths.WebViewUserData);
        await WorkbenchWebView.EnsureCoreWebView2Async(_webViewEnv);

        ConfigureVirtualHost(WorkbenchWebView.CoreWebView2);
        WorkbenchWebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
        WorkbenchWebView.CoreWebView2.WebMessageReceived += OnWebMessageReceived;
        WorkbenchWebView.CoreWebView2.NewWindowRequested += OnNewWindowRequested;
        WorkbenchWebView.Source = new Uri("https://workbench.app/index.html");
        _mcpSyncTimer.Start();
    }

    internal static void ConfigureVirtualHost(CoreWebView2 core)
    {
        EmbeddedWebAssetProvider.Attach(core);
    }

    /// <summary>
    /// Opens a lightweight pop-out child window sharing the same WebView2 environment and origin so BroadcastChannel sync works
    /// without instantiating a second C# JsonRpcDispatcher (Audit #6).
    /// </summary>
    private void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        if (_webViewEnv is null || !e.Uri.StartsWith("https://workbench.app/", StringComparison.OrdinalIgnoreCase))
            return;

        e.Handled = true;
        CoreWebView2Deferral deferral = e.GetDeferral();
        _ = Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                WebView2 childWebView = new() { DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 22, 24, 29) };
                Window child = new()
                {
                    Title = "Mod Localization Workbench — Detached Panel",
                    Width = 480,
                    Height = 760,
                    MinWidth = 340,
                    MinHeight = 420,
                    Background = new SolidColorBrush(Color.FromRgb(22, 24, 29)),
                    Content = childWebView
                };
                child.SourceInitialized += (_, _) => ApplyDarkTitleBar(child);
                child.Closed += (_, _) => _popoutWindows.Remove(child);
                _popoutWindows.Add(child);
                child.Show();

                await childWebView.EnsureCoreWebView2Async(_webViewEnv);
                ConfigureVirtualHost(childWebView.CoreWebView2);
                childWebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                e.NewWindow = childWebView.CoreWebView2;
            }
            finally
            {
                deferral.Complete();
            }
        });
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
