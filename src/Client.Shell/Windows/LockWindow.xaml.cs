using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using Client.Shell.Configuration;
using Client.Shell.Coordination;

namespace Client.Shell.Windows;

internal sealed partial class LockWindow : Window
{
    private readonly ShellOptions options;
    private readonly ShellSessionCoordinator coordinator;
    private readonly Action<string>? log;
    private bool webViewReady;
    private string? pendingJson;

    public LockWindow(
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
        Deactivated += OnDeactivated;
        PreviewKeyDown += OnPreviewKeyDown;
    }

    public void ApplyBounds(ScreenBounds bounds, bool windowed)
    {
        if (windowed)
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            ShowInTaskbar = true;
            Topmost = false;
            Width = Math.Min(1100, bounds.Width - 80);
            Height = Math.Min(720, bounds.Height - 80);
            Left = bounds.Left + ((bounds.Width - Width) / 2);
            Top = bounds.Top + ((bounds.Height - Height) / 2);
        }
        else
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Left = bounds.Left;
            Top = bounds.Top;
            Width = bounds.Width;
            Height = bounds.Height;
        }
    }

    public void PostJson(string json)
    {
        if (!webViewReady || LockWebView.CoreWebView2 is null)
        {
            pendingJson = json;
            return;
        }

        LockWebView.CoreWebView2.PostWebMessageAsJson(json);
    }

    public void Refocus()
    {
        if (!IsVisible)
        {
            return;
        }

        Topmost = true;
        Activate();
    }

    private async void OnLoadedAsync(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoadedAsync;
        try
        {
            await WebViewHostHelper
                .InitializeAsync(LockWebView, options, "/client/lock", coordinator.HandleWebMessage, log)
                .ConfigureAwait(true);
            webViewReady = true;

            if (pendingJson is not null)
            {
                LockWebView.CoreWebView2.PostWebMessageAsJson(pendingJson);
                pendingJson = null;
            }
        }
        catch (Exception ex)
        {
            log?.Invoke($"Failed initializing LockWindow WebView2: {ex.Message}");
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!coordinator.ShouldAllowWindowClose())
        {
            e.Cancel = true;
        }
    }

    private void OnDeactivated(object? sender, EventArgs e) =>
        coordinator.HandleLockWindowDeactivated();

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;

        if (key == Key.F4 && modifiers.HasFlag(ModifierKeys.Alt) && !coordinator.ShouldAllowWindowClose())
        {
            e.Handled = true;
            return;
        }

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
