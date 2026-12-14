using System.Windows;
using Client.Shell.Configuration;
using Client.Shell.Coordination;
using Microsoft.Win32;

namespace Client.Shell.Windows;

internal sealed class WpfShellWindowManager : IShellWindowManager, IDisposable
{
    private readonly Application application;
    private readonly ShellOptions options;
    private readonly Action<string>? log;
    private readonly List<CurtainWindow> curtainWindows = [];

    private ShellSessionCoordinator? coordinator;
    private LockWindow? lockWindow;
    private OverlayWindow? overlayWindow;
    private bool disposed;

    public WpfShellWindowManager(
        Application application,
        ShellOptions options,
        Action<string>? log)
    {
        ArgumentNullException.ThrowIfNull(application);
        ArgumentNullException.ThrowIfNull(options);

        this.application = application;
        this.options = options;
        this.log = log;
    }

    public void AttachCoordinator(ShellSessionCoordinator sessionCoordinator)
    {
        ArgumentNullException.ThrowIfNull(sessionCoordinator);
        coordinator = sessionCoordinator;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    public void ShowLockScreen(
        ScreenBounds primaryScreen,
        IReadOnlyList<ScreenBounds> secondaryScreens,
        bool windowed)
    {
        InvokeOnUi(() =>
        {
            EnsureWindowsCreated();
            overlayWindow!.Hide();

            lockWindow!.ApplyBounds(primaryScreen, windowed);
            if (!lockWindow.IsVisible)
            {
                lockWindow.Show();
            }

            if (!windowed)
            {
                lockWindow.Refocus();
            }

            SyncCurtainWindows(windowed ? [] : secondaryScreens);
        });
    }

    public void ShowOverlay(ScreenBounds primaryScreen, bool collapsed)
    {
        InvokeOnUi(() =>
        {
            EnsureWindowsCreated();
            lockWindow!.Hide();
            HideAllCurtains();

            overlayWindow!.PositionInCorner(primaryScreen, collapsed);
            if (!overlayWindow.IsVisible)
            {
                overlayWindow.Show();
            }
        });
    }

    public void SetOverlayCollapsed(bool collapsed)
    {
        InvokeOnUi(() =>
        {
            overlayWindow?.ApplyCollapsedState(collapsed);
        });
    }

    public void RefocusLockScreen()
    {
        InvokeOnUi(() =>
        {
            lockWindow?.Refocus();
        });
    }

    public void PostJsonToWebViews(string json)
    {
        InvokeOnUi(() =>
        {
            lockWindow?.PostJson(json);
            overlayWindow?.PostJson(json);
        });
    }

    public void RequestApplicationShutdown()
    {
        InvokeOnUi(() =>
        {
            coordinator?.AuthorizeShutdown();
            application.Shutdown();
        });
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        log?.Invoke("DisplaySettingsChanged detected; refreshing Shell multi-monitor layout.");
        coordinator?.RefreshScreens();
    }

    private void EnsureWindowsCreated()
    {
        if (coordinator is null)
        {
            throw new InvalidOperationException("Coordinator must be attached before creating windows.");
        }

        if (lockWindow is null)
        {
            lockWindow = new LockWindow(options, coordinator, log);
            application.MainWindow = lockWindow;
        }

        overlayWindow ??= new OverlayWindow(options, coordinator, log);
    }

    private void SyncCurtainWindows(IReadOnlyList<ScreenBounds> secondaryScreens)
    {
        while (curtainWindows.Count < secondaryScreens.Count)
        {
            curtainWindows.Add(new CurtainWindow(coordinator!));
        }

        for (var i = 0; i < curtainWindows.Count; i++)
        {
            if (i < secondaryScreens.Count)
            {
                curtainWindows[i].ApplyBounds(secondaryScreens[i]);
                if (!curtainWindows[i].IsVisible)
                {
                    curtainWindows[i].Show();
                }
            }
            else
            {
                curtainWindows[i].Hide();
            }
        }
    }

    private void HideAllCurtains()
    {
        foreach (var curtain in curtainWindows)
        {
            curtain.Hide();
        }
    }

    private void InvokeOnUi(Action action)
    {
        if (disposed)
        {
            return;
        }

        if (application.Dispatcher.CheckAccess())
        {
            action();
        }
        else if (!application.Dispatcher.HasShutdownStarted)
        {
            application.Dispatcher.BeginInvoke(action);
        }
    }
}
