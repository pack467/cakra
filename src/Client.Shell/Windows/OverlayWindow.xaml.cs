using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using Client.Shell.Configuration;
using Client.Shell.Coordination;

namespace Client.Shell.Windows;

internal sealed partial class OverlayWindow : Window
{
    private const double ExpandedWidth = 340;
    private const double ExpandedHeight = 360;
    private const double CollapsedWidth = 220;
    private const double CollapsedHeight = 64;
    private const double CornerMargin = 16;

    private readonly ShellOptions options;
    private readonly ShellSessionCoordinator coordinator;
    private readonly Action<string>? log;

    private ScreenBounds currentScreen = new(0, 0, 1920, 1080, IsPrimary: true);
    private bool webViewReady;
    private string? pendingJson;

    public OverlayWindow(
        ShellOptions options,
        ShellSessionCoordinator coordinator,
        Action<string>? log)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(coordinator);

        this.options = options;
        this.coordinator = coordinator;
        this.log = log;

        InitializeComponent();

        Loaded += OnLoadedAsync;
        Closing += OnClosing;
        PreviewKeyDown += OnPreviewKeyDown;
    }

    public void PositionInCorner(ScreenBounds primaryScreen, bool collapsed)
    {
        currentScreen = primaryScreen;
        ApplyCollapsedState(collapsed);
    }

    public void ApplyCollapsedState(bool collapsed)
    {
        Width = collapsed ? CollapsedWidth : ExpandedWidth;
        Height = collapsed ? CollapsedHeight : ExpandedHeight;
        Left = currentScreen.Left + currentScreen.Width - Width - CornerMargin;
        Top = currentScreen.Top + CornerMargin;
        Topmost = true;
    }

    public void PostJson(string json)
    {
        if (!webViewReady || OverlayWebView.CoreWebView2 is null)
        {
            pendingJson = json;
            return;
        }

        OverlayWebView.CoreWebView2.PostWebMessageAsJson(json);
    }

    private async void OnLoadedAsync(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoadedAsync;
        try
        {
            await WebViewHostHelper
                .InitializeAsync(OverlayWebView, options, "/client/overlay", coordinator.HandleWebMessage, log)
                .ConfigureAwait(true);
            webViewReady = true;

            if (pendingJson is not null)
            {
                OverlayWebView.CoreWebView2.PostWebMessageAsJson(pendingJson);
                pendingJson = null;
            }
        }
        catch (Exception ex)
        {
            log?.Invoke($"Failed initializing OverlayWindow WebView2: {ex.Message}");
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!coordinator.ShouldAllowWindowClose())
        {
            e.Cancel = true;
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;

        if (coordinator.HandleDevExitShortcut(
            ctrl: modifiers.HasFlag(ModifierKeys.Control),
            shift: modifiers.HasFlag(ModifierKeys.Shift),
            alt: modifiers.HasFlag(ModifierKeys.Alt),
            isKeyQ: key == Key.Q))
        {
            e.Handled = true;
        }
    }
}
