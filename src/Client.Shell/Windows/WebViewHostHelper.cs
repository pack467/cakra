using System.IO;
using Client.Shell.Configuration;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Client.Shell.Windows;

internal static class WebViewHostHelper
{
    public const string VirtualHostName = "shell.cakra.local";

    public static async Task InitializeAsync(
        WebView2 webView,
        ShellOptions options,
        string routePath,
        Action<string> onWebMessage,
        Action<string>? log)
    {
        ArgumentNullException.ThrowIfNull(webView);
        ArgumentNullException.ThrowIfNull(options);

        Directory.CreateDirectory(options.UserDataDirectory);
        var env = await CoreWebView2Environment
            .CreateAsync(browserExecutableFolder: null, userDataFolder: options.UserDataDirectory)
            .ConfigureAwait(true);

        await webView.EnsureCoreWebView2Async(env).ConfigureAwait(true);

        var core = webView.CoreWebView2;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = options.DevMode;
        core.Settings.AreDevToolsEnabled = options.DevMode;
        core.Settings.IsZoomControlEnabled = false;

        core.WebMessageReceived += (_, e) => onWebMessage(e.WebMessageAsJson);

        if (!string.IsNullOrWhiteSpace(options.DevWebServerUrl))
        {
            var baseUri = new Uri(options.DevWebServerUrl.TrimEnd('/') + "/");
            var target = new Uri(baseUri, routePath.TrimStart('/'));
            log?.Invoke($"WebView2 navigating to dev server URL {target}");
            core.Navigate(target.ToString());
            return;
        }

        var wwwrootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        var indexHtmlPath = Path.Combine(wwwrootPath, "index.html");

        if (File.Exists(indexHtmlPath))
        {
            core.SetVirtualHostNameToFolderMapping(
                VirtualHostName,
                wwwrootPath,
                CoreWebView2HostResourceAccessKind.Allow);

            var encodedRoute = Uri.EscapeDataString(routePath);
            var targetUrl = $"https://{VirtualHostName}/index.html?shellRoute={encodedRoute}";
            log?.Invoke($"WebView2 mapped local offline bundle '{wwwrootPath}' -> {targetUrl}");
            core.Navigate(targetUrl);
        }
        else
        {
            log?.Invoke($"Local wwwroot/index.html not found at '{wwwrootPath}'; rendering embedded offline fallback for '{routePath}'.");
            core.NavigateToString(BuildFallbackHtml(routePath, options.DevMode));
        }
    }

    private static string BuildFallbackHtml(string routePath, bool devMode)
    {
        var devNote = devMode ? "<p style='color:#facc15'>DEV MODE — Ctrl+Shift+Alt+Q untuk keluar</p>" : string.Empty;
        return $$"""
            <!DOCTYPE html>
            <html lang="id">
            <head><meta charset="utf-8" /><title>Cakra Shell</title></head>
            <body style="margin:0;background:#0f172a;color:#f8fafc;font-family:Segoe UI,sans-serif;display:flex;align-items:center;justify-content:center;height:100vh;">
              <div style="text-align:center;max-width:460px;padding:24px;">
                <h1 style="margin:0 0 8px;">Cakra Net</h1>
                <p style="color:#94a3b8;margin:0 0 12px;">Bundel web lokal ({{routePath}}) belum dibangun. Jalankan <code>npm run build</code> di <code>src/Web</code> lalu build ulang <code>Client.Shell</code>.</p>
                {{devNote}}
              </div>
              <script>
                if (window.chrome && window.chrome.webview) {
                  window.chrome.webview.postMessage({ type: 'WebReady', payload: {} });
                }
              </script>
            </body>
            </html>
            """;
    }
}
