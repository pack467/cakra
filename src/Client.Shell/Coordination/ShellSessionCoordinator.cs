using Client.Shell.Bridge;
using Client.Shell.Configuration;
using Client.Shell.Ipc;
using Shared;

namespace Client.Shell.Coordination;

public sealed class ShellSessionCoordinator : IDisposable
{
    public static readonly TimeSpan MinRefocusInterval = TimeSpan.FromMilliseconds(250);

    private static readonly ScreenBounds FallbackPrimaryScreen = new(0, 0, 1920, 1080, IsPrimary: true);

    private readonly Lock sync = new();
    private readonly ShellOptions options;
    private readonly IShellPipeClient pipeClient;
    private readonly IScreenProvider screenProvider;
    private readonly IShellWindowManager windowManager;
    private readonly TimeProvider timeProvider;
    private readonly Action<string>? log;
    private readonly WebMessageBridge bridge;

    private ClientSessionState currentState = ClientSessionState.Booting;
    private bool pipeConnected;
    private bool wasSessionActiveBeforeOffline;
    private bool overlayCollapsed;
    private bool allowAuthorizedExit;
    private bool hasRefocusedOnce;
    private long lastRefocusTimestamp;
    private bool started;
    private bool disposed;

    public ShellSessionCoordinator(
        ShellOptions options,
        IShellPipeClient pipeClient,
        IScreenProvider screenProvider,
        IShellWindowManager windowManager,
        ShellTheme initialTheme,
        TimeProvider timeProvider,
        Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(pipeClient);
        ArgumentNullException.ThrowIfNull(screenProvider);
        ArgumentNullException.ThrowIfNull(windowManager);
        ArgumentNullException.ThrowIfNull(initialTheme);
        ArgumentNullException.ThrowIfNull(timeProvider);

        this.options = options;
        this.pipeClient = pipeClient;
        this.screenProvider = screenProvider;
        this.windowManager = windowManager;
        this.timeProvider = timeProvider;
        this.log = log;

        bridge = new WebMessageBridge(initialTheme, options.DevMode, OnBridgePostedJson);
    }

    public ShellDisplayMode CurrentMode
    {
        get
        {
            lock (sync)
            {
                return ComputeDisplayModeLocked();
            }
        }
    }

    public WebMessageBridge Bridge => bridge;

    public void Start()
    {
        if (started)
        {
            return;
        }

        started = true;

        pipeClient.ConnectionChanged += OnPipeConnectionChanged;
        pipeClient.StateChangedReceived += OnPipeStateChanged;
        pipeClient.TimerUpdateReceived += OnPipeTimerUpdate;
        pipeClient.ShowMessageReceived += OnPipeShowMessage;

        bridge.LoginSubmitted += OnWebLoginSubmitted;
        bridge.LogoutRequested += OnWebLogoutRequested;
        bridge.CallOperatorRequested += OnWebCallOperatorRequested;
        bridge.OverlayCollapsedChanged += OnWebOverlayCollapsedChanged;

        ApplyWindowMode();
    }

    public void RefreshScreens() => ApplyWindowMode();

    public void HandleWebMessage(string? rawJson) => bridge.HandleWebMessage(rawJson);

    public bool ShouldAllowWindowClose()
    {
        lock (sync)
        {
            return allowAuthorizedExit;
        }
    }

    public void AuthorizeShutdown()
    {
        lock (sync)
        {
            allowAuthorizedExit = true;
        }
    }

    public bool HandleDevExitShortcut(bool ctrl, bool shift, bool alt, bool isKeyQ)
    {
        if (!options.DevMode || !ctrl || !shift || !alt || !isKeyQ)
        {
            return false;
        }

        lock (sync)
        {
            allowAuthorizedExit = true;
        }

        log?.Invoke("Dev exit shortcut Ctrl+Shift+Alt+Q triggered; authorizing Shell shutdown.");
        windowManager.RequestApplicationShutdown();
        return true;
    }

    public void HandleLockWindowDeactivated()
    {
        bool shouldRefocus;
        lock (sync)
        {
            if (allowAuthorizedExit || options.Windowed || ComputeDisplayModeLocked() != ShellDisplayMode.Locked)
            {
                return;
            }

            var nowTs = timeProvider.GetTimestamp();
            if (hasRefocusedOnce && timeProvider.GetElapsedTime(lastRefocusTimestamp, nowTs) < MinRefocusInterval)
            {
                return;
            }

            hasRefocusedOnce = true;
            lastRefocusTimestamp = nowTs;
            shouldRefocus = true;
        }

        if (shouldRefocus)
        {
            windowManager.RefocusLockScreen();
        }
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        if (!started)
        {
            return;
        }

        pipeClient.ConnectionChanged -= OnPipeConnectionChanged;
        pipeClient.StateChangedReceived -= OnPipeStateChanged;
        pipeClient.TimerUpdateReceived -= OnPipeTimerUpdate;
        pipeClient.ShowMessageReceived -= OnPipeShowMessage;

        bridge.LoginSubmitted -= OnWebLoginSubmitted;
        bridge.LogoutRequested -= OnWebLogoutRequested;
        bridge.CallOperatorRequested -= OnWebCallOperatorRequested;
        bridge.OverlayCollapsedChanged -= OnWebOverlayCollapsedChanged;
    }

    private void OnPipeConnectionChanged(bool connected)
    {
        lock (sync)
        {
            pipeConnected = connected;
            if (!connected)
            {
                wasSessionActiveBeforeOffline = false;
                currentState = ClientSessionState.Offline;
            }
        }

        log?.Invoke($"Pipe connection state changed: connected={connected}");
        bridge.HandlePipeConnectionChanged(connected);
        ApplyWindowMode();
    }

    private void OnPipeStateChanged(PipeStateChangedPayload payload)
    {
        lock (sync)
        {
            currentState = payload.State;
            if (payload.State is ClientSessionState.Active or ClientSessionState.Paused or ClientSessionState.Expiring)
            {
                wasSessionActiveBeforeOffline = true;
            }
            else if (payload.State != ClientSessionState.Offline)
            {
                wasSessionActiveBeforeOffline = false;
                overlayCollapsed = false;
            }
        }

        log?.Invoke($"StateChanged received: {payload.State} (reason={payload.Reason}) -> DisplayMode={CurrentMode}");
        bridge.HandleStateChanged(payload);
        ApplyWindowMode();
    }

    private void OnPipeTimerUpdate(PipeTimerUpdatePayload payload)
    {
        bridge.HandleTimerUpdate(payload);
    }

    private void OnPipeShowMessage(PipeShowMessagePayload payload)
    {
        log?.Invoke($"ShowMessage received from operator: '{payload.Text}'");
        bridge.HandleOperatorMessage(payload);
    }

    private void OnBridgePostedJson(string json)
    {
        // Auto-expand collapsed overlay whenever a 10-minute or 1-minute warning alert fires.
        if (json.Contains($"\"{HostToWebMessageTypes.AlertWarning}\"", StringComparison.Ordinal))
        {
            var expand = false;
            lock (sync)
            {
                if (overlayCollapsed && ComputeDisplayModeLocked() == ShellDisplayMode.ActiveOverlay)
                {
                    overlayCollapsed = false;
                    expand = true;
                }
            }

            if (expand)
            {
                windowManager.SetOverlayCollapsed(false);
            }
        }

        windowManager.PostJsonToWebViews(json);
    }

    private void OnWebLoginSubmitted(string username, string pin)
    {
        bridge.PushLoginFeedback(loading: true, errorCode: null, message: null);
        _ = Task.Run(async () =>
        {
            var sent = await pipeClient.SendLoginRequestAsync(username, pin).ConfigureAwait(false);
            if (!sent)
            {
                bridge.PushLoginFeedback(
                    loading: false,
                    errorCode: "service_disconnected",
                    message: "Layanan klien belum tersambung.");
            }
        });
    }

    private void OnWebLogoutRequested()
    {
        _ = Task.Run(async () =>
        {
            await pipeClient.SendLogoutRequestAsync().ConfigureAwait(false);
        });
    }

    private void OnWebCallOperatorRequested(string? message)
    {
        log?.Invoke("CallOperator requested from Shell UI.");
        _ = Task.Run(async () =>
        {
            await pipeClient.SendCallOperatorAsync(message).ConfigureAwait(false);
        });
    }

    private void OnWebOverlayCollapsedChanged(bool collapsed)
    {
        lock (sync)
        {
            overlayCollapsed = collapsed;
        }

        windowManager.SetOverlayCollapsed(collapsed);
    }

    private void ApplyWindowMode()
    {
        ShellDisplayMode mode;
        bool collapsed;
        lock (sync)
        {
            mode = ComputeDisplayModeLocked();
            collapsed = overlayCollapsed;
        }

        var screens = screenProvider.GetScreens();
        var primary = screens.FirstOrDefault(s => s.IsPrimary)
            ?? (screens.Count > 0 ? screens[0] : FallbackPrimaryScreen);
        var secondaries = screens.Where(s => !ReferenceEquals(s, primary)).ToList();

        if (mode == ShellDisplayMode.ActiveOverlay)
        {
            windowManager.ShowOverlay(primary, collapsed);
        }
        else
        {
            windowManager.ShowLockScreen(primary, secondaries, options.Windowed);
        }
    }

    private ShellDisplayMode ComputeDisplayModeLocked()
    {
        if (!pipeConnected)
        {
            return ShellDisplayMode.Locked;
        }

        return currentState switch
        {
            ClientSessionState.Active => ShellDisplayMode.ActiveOverlay,
            ClientSessionState.Paused => ShellDisplayMode.ActiveOverlay,
            ClientSessionState.Expiring => ShellDisplayMode.ActiveOverlay,
            ClientSessionState.Offline when wasSessionActiveBeforeOffline => ShellDisplayMode.ActiveOverlay,
            _ => ShellDisplayMode.Locked,
        };
    }
}
