using Client.Shell.Bridge;
using Client.Shell.Configuration;
using Client.Shell.Coordination;
using Client.Shell.Ipc;
using FluentAssertions;
using Microsoft.Extensions.Time.Testing;
using Shared;

namespace Client.Shell.Tests;

public sealed class WindowCoordinatorTests
{
    [Theory]
    [InlineData(ClientSessionState.Booting, true, ShellDisplayMode.Locked)]
    [InlineData(ClientSessionState.Locked, true, ShellDisplayMode.Locked)]
    [InlineData(ClientSessionState.Authenticating, true, ShellDisplayMode.Locked)]
    [InlineData(ClientSessionState.Active, true, ShellDisplayMode.ActiveOverlay)]
    [InlineData(ClientSessionState.Paused, true, ShellDisplayMode.ActiveOverlay)]
    [InlineData(ClientSessionState.Expiring, true, ShellDisplayMode.ActiveOverlay)]
    [InlineData(ClientSessionState.Closing, true, ShellDisplayMode.Locked)]
    [InlineData(ClientSessionState.Maintenance, true, ShellDisplayMode.Locked)]
    [InlineData(ClientSessionState.Offline, true, ShellDisplayMode.Locked)]
    [InlineData(ClientSessionState.Active, false, ShellDisplayMode.Locked)]
    public void CoordinatorMapsEverySessionStateAndPipeDisconnectFailClosed(
        ClientSessionState state,
        bool pipeConnected,
        ShellDisplayMode expectedMode)
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 17, 30, 0, TimeSpan.Zero));
        var screens = new FakeScreenProvider([new ScreenBounds(0, 0, 1920, 1080, IsPrimary: true)]);
        var windows = new RecordingWindowManager();
        var pipe = new FakePipeClient();
        var options = new ShellOptions();

        var coordinator = new ShellSessionCoordinator(options, pipe, screens, windows, ShellTheme.Default, clock);
        coordinator.Start();

        pipe.SimulateConnectionChanged(pipeConnected);
        pipe.SimulateStateChanged(new PipeStateChangedPayload(state, null, "test"));

        coordinator.CurrentMode.Should().Be(expectedMode);
    }

    [Fact]
    public void CoordinatorKeepsOverlayDuringOfflineGraceAndLocksWhenPipeDropsOrGraceExpires()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 17, 30, 0, TimeSpan.Zero));
        var screens = new FakeScreenProvider([new ScreenBounds(0, 0, 1920, 1080, IsPrimary: true)]);
        var windows = new RecordingWindowManager();
        var pipe = new FakePipeClient();

        var coordinator = new ShellSessionCoordinator(new ShellOptions(), pipe, screens, windows, ShellTheme.Default, clock);
        coordinator.Start();

        pipe.SimulateConnectionChanged(true);
        pipe.SimulateStateChanged(new PipeStateChangedPayload(ClientSessionState.Active, ClientSessionState.Authenticating, "unlock"));
        coordinator.CurrentMode.Should().Be(ShellDisplayMode.ActiveOverlay);

        // Server disconnected while service stays alive (GraceThenLock): Active -> Offline keeps overlay!
        pipe.SimulateStateChanged(new PipeStateChangedPayload(ClientSessionState.Offline, ClientSessionState.Active, "server_disconnected"));
        coordinator.CurrentMode.Should().Be(ShellDisplayMode.ActiveOverlay);

        // Grace expired -> service sends Closing -> Locked -> Shell immediately switches to Locked!
        pipe.SimulateStateChanged(new PipeStateChangedPayload(ClientSessionState.Closing, ClientSessionState.Offline, "grace_expired"));
        coordinator.CurrentMode.Should().Be(ShellDisplayMode.Locked);

        // Active again, then Named Pipe itself disconnects -> fail-closed immediately to Locked!
        pipe.SimulateStateChanged(new PipeStateChangedPayload(ClientSessionState.Active, ClientSessionState.Authenticating, "unlock"));
        coordinator.CurrentMode.Should().Be(ShellDisplayMode.ActiveOverlay);

        pipe.SimulateConnectionChanged(false);
        coordinator.CurrentMode.Should().Be(ShellDisplayMode.Locked);
    }

    [Fact]
    public void CoordinatorAppliesMultiMonitorCurtainsAndRefreshesOnDisplayChange()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 17, 30, 0, TimeSpan.Zero));
        var primary = new ScreenBounds(0, 0, 1920, 1080, IsPrimary: true);
        var sec1 = new ScreenBounds(1920, 0, 1920, 1080, IsPrimary: false);
        var sec2 = new ScreenBounds(-1280, 0, 1280, 1024, IsPrimary: false);

        var screens = new FakeScreenProvider([primary]);
        var windows = new RecordingWindowManager();
        var pipe = new FakePipeClient();

        var coordinator = new ShellSessionCoordinator(new ShellOptions(), pipe, screens, windows, ShellTheme.Default, clock);
        coordinator.Start();

        // Single monitor: 0 secondary curtains.
        windows.LastPrimaryBounds.Should().Be(primary);
        windows.LastSecondaryBounds.Should().BeEmpty();

        // Plug in 2 extra monitors -> RefreshScreens creates 2 curtain bounds.
        screens.Screens = [primary, sec1, sec2];
        coordinator.RefreshScreens();
        windows.LastSecondaryBounds.Should().Equal(sec1, sec2);

        // Transition to Active -> Overlay shown (hides lock + curtains).
        pipe.SimulateConnectionChanged(true);
        pipe.SimulateStateChanged(new PipeStateChangedPayload(ClientSessionState.Active, ClientSessionState.Locked, "unlock"));
        windows.OverlayShownCount.Should().Be(1);
    }

    [Fact]
    public void CoordinatorBlocksAltF4EnforcesDevModeEscapeAndThrottlesFocusRecapture()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 17, 30, 0, TimeSpan.Zero));
        var screens = new FakeScreenProvider([new ScreenBounds(0, 0, 1920, 1080, IsPrimary: true)]);

        // Production mode (DevMode=false): Alt+F4 blocked, Ctrl+Shift+Alt+Q REJECTED!
        var prodWindows = new RecordingWindowManager();
        var prodCoordinator = new ShellSessionCoordinator(
            new ShellOptions { DevMode = false, Windowed = false },
            new FakePipeClient(),
            screens,
            prodWindows,
            ShellTheme.Default,
            clock);
        prodCoordinator.Start();

        prodCoordinator.ShouldAllowWindowClose().Should().BeFalse();
        prodCoordinator.HandleDevExitShortcut(ctrl: true, shift: true, alt: true, isKeyQ: true).Should().BeFalse();
        prodCoordinator.ShouldAllowWindowClose().Should().BeFalse();
        prodWindows.ShutdownRequestedCount.Should().Be(0);

        // Focus recapture throttled to avoid CPU spin (250ms minimum interval).
        prodCoordinator.HandleLockWindowDeactivated();
        prodCoordinator.HandleLockWindowDeactivated();
        prodWindows.RefocusCount.Should().Be(1);

        clock.Advance(TimeSpan.FromMilliseconds(300));
        prodCoordinator.HandleLockWindowDeactivated();
        prodWindows.RefocusCount.Should().Be(2);

        // Dev mode (DevMode=true): Ctrl+Shift+Alt+Q allowed and authorizes clean exit!
        var devWindows = new RecordingWindowManager();
        var devCoordinator = new ShellSessionCoordinator(
            new ShellOptions { DevMode = true, Windowed = false },
            new FakePipeClient(),
            screens,
            devWindows,
            ShellTheme.Default,
            clock);
        devCoordinator.Start();

        devCoordinator.ShouldAllowWindowClose().Should().BeFalse();
        devCoordinator.HandleDevExitShortcut(ctrl: true, shift: true, alt: false, isKeyQ: true).Should().BeFalse();
        devCoordinator.HandleDevExitShortcut(ctrl: true, shift: true, alt: true, isKeyQ: true).Should().BeTrue();
        devCoordinator.ShouldAllowWindowClose().Should().BeTrue();
        devWindows.ShutdownRequestedCount.Should().Be(1);
    }

    [Fact]
    public async Task CoordinatorRoutesWebActionsToPipeAndExpandsCollapsedOverlayOnWarning()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 17, 30, 0, TimeSpan.Zero));
        var screens = new FakeScreenProvider([new ScreenBounds(0, 0, 1920, 1080, IsPrimary: true)]);
        var windows = new RecordingWindowManager();
        var pipe = new FakePipeClient();

        var coordinator = new ShellSessionCoordinator(new ShellOptions { DevMode = true }, pipe, screens, windows, ShellTheme.Default, clock);
        coordinator.Start();

        pipe.SimulateConnectionChanged(true);
        pipe.SimulateStateChanged(new PipeStateChangedPayload(ClientSessionState.Active, ClientSessionState.Locked, "unlock"));

        // Collapse overlay from web UI.
        coordinator.HandleWebMessage("""{"type":"SetOverlayCollapsed","payload":{"collapsed":true}}""");
        windows.IsOverlayCollapsed.Should().BeTrue();

        // 10-minute warning (600s) arrives -> auto-expands overlay so customer cannot miss it!
        pipe.SimulateTimerUpdate(new PipeTimerUpdatePayload(600, 5000, "Rina"));
        windows.IsOverlayCollapsed.Should().BeFalse();

        // Operator message forwards to WebView2 bridge.
        pipe.SimulateShowMessage(new PipeShowMessagePayload("PC akan dicek teknisi", null));
        windows.PostedWebMessages.Should().Contain(m => m.Contains("\"OperatorMessage\"", StringComparison.Ordinal) && m.Contains("PC akan dicek teknisi", StringComparison.Ordinal));

        // Update theme pushes updated snapshot.
        coordinator.Bridge.UpdateTheme(new ShellTheme("Warnet Baru", "/icon.png", "#16a34a"));
        windows.PostedWebMessages.Should().Contain(m => m.Contains("Warnet Baru", StringComparison.Ordinal));

        // Web actions forward over Named Pipe.
        coordinator.HandleWebMessage("""{"type":"SubmitLogin","payload":{"username":"rina","pin":"5566"}}""");
        coordinator.HandleWebMessage("""{"type":"CallOperator","payload":{"message":"Panggil kasir"}}""");
        coordinator.HandleWebMessage("""{"type":"RequestLogout","payload":{}}""");

        await Task.Delay(50);
        pipe.SentLogins.Should().ContainSingle(x => x.Username == "rina");
        pipe.SentCalls.Should().ContainSingle(x => x == "Panggil kasir");
        pipe.SentLogouts.Should().Be(1);

        // Sending login while pipe fails returns LoginFeedback error instead of leaving spinner stuck.
        pipe.FailSend = true;
        coordinator.HandleWebMessage("""{"type":"SubmitLogin","payload":{"username":"rina","pin":"5566"}}""");
        await Task.Delay(50);
        windows.PostedWebMessages.Should().Contain(m => m.Contains("service_disconnected", StringComparison.Ordinal));

        coordinator.Dispose();
    }

    private sealed class FakeScreenProvider(IReadOnlyList<ScreenBounds> initial) : IScreenProvider
    {
        public IReadOnlyList<ScreenBounds> Screens { get; set; } = initial;

        public IReadOnlyList<ScreenBounds> GetScreens() => Screens;
    }

    private sealed class RecordingWindowManager : IShellWindowManager
    {
        public ScreenBounds? LastPrimaryBounds { get; private set; }
        public IReadOnlyList<ScreenBounds> LastSecondaryBounds { get; private set; } = [];
        public int OverlayShownCount { get; private set; }
        public int RefocusCount { get; private set; }
        public int ShutdownRequestedCount { get; private set; }
        public bool IsOverlayCollapsed { get; private set; }
        public List<string> PostedWebMessages { get; } = [];

        public void ShowLockScreen(ScreenBounds primaryScreen, IReadOnlyList<ScreenBounds> secondaryScreens, bool windowed)
        {
            LastPrimaryBounds = primaryScreen;
            LastSecondaryBounds = secondaryScreens;
        }

        public void ShowOverlay(ScreenBounds primaryScreen, bool collapsed)
        {
            LastPrimaryBounds = primaryScreen;
            OverlayShownCount++;
            IsOverlayCollapsed = collapsed;
        }

        public void SetOverlayCollapsed(bool collapsed) => IsOverlayCollapsed = collapsed;

        public void RefocusLockScreen() => RefocusCount++;

        public void PostJsonToWebViews(string json) => PostedWebMessages.Add(json);

        public void RequestApplicationShutdown() => ShutdownRequestedCount++;
    }

    private sealed class FakePipeClient : IShellPipeClient
    {
        public bool IsConnected { get; private set; }
        public bool FailSend { get; set; }

        public List<(string Username, string Pin)> SentLogins { get; } = [];
        public List<string?> SentCalls { get; } = [];
        public int SentLogouts { get; private set; }

        public event Action<bool>? ConnectionChanged;
        public event Action<PipeStateChangedPayload>? StateChangedReceived;
        public event Action<PipeTimerUpdatePayload>? TimerUpdateReceived;
        public event Action<PipeShowMessagePayload>? ShowMessageReceived;

        public void SimulateConnectionChanged(bool connected)
        {
            IsConnected = connected;
            ConnectionChanged?.Invoke(connected);
        }

        public void SimulateStateChanged(PipeStateChangedPayload payload) => StateChangedReceived?.Invoke(payload);

        public void SimulateTimerUpdate(PipeTimerUpdatePayload payload) => TimerUpdateReceived?.Invoke(payload);

        public void SimulateShowMessage(PipeShowMessagePayload payload) => ShowMessageReceived?.Invoke(payload);

        public Task RunAsync(CancellationToken stoppingToken) => Task.CompletedTask;

        public Task<bool> SendLoginRequestAsync(string username, string pin, CancellationToken cancellationToken = default)
        {
            if (FailSend)
            {
                return Task.FromResult(false);
            }

            SentLogins.Add((username, pin));
            return Task.FromResult(true);
        }

        public Task<bool> SendLogoutRequestAsync(CancellationToken cancellationToken = default)
        {
            SentLogouts++;
            return Task.FromResult(true);
        }

        public Task<bool> SendCallOperatorAsync(string? message, CancellationToken cancellationToken = default)
        {
            SentCalls.Add(message);
            return Task.FromResult(true);
        }

        public void Dispose()
        {
        }
    }
}
