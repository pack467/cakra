using System.Text.Json;
using Client.Service.Configuration;
using Client.Service.State;
using Client.Service.Time;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Shared;

namespace Client.Service.Tests;

public sealed class StateMachineAndClockTests
{
    [Fact]
    public void SessionStateMachineCoversAllValidLifecycleTransitionsAndEmitsEvents()
    {
        var logger = new RecordingLogger<SessionStateMachine>();
        var sm = new SessionStateMachine(logger);
        var events = new List<SessionStateChangedEventArgs>();
        sm.StateChanged += (_, e) => events.Add(e);

        sm.CurrentState.Should().Be(ClientSessionState.Booting);
        sm.StateBeforeOffline.Should().BeNull();

        // Exercise enabled logger branches for illegal transition & ignored restore too.
        sm.RestoreFromOffline("boot_not_offline").Should().BeFalse();
        sm.TryTransition(ClientSessionState.Active, "boot_to_active_illegal").Should().BeFalse();
        logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning && e.Message.Contains("illegal", StringComparison.OrdinalIgnoreCase));

        // Booting -> Locked -> Authenticating -> Active -> Paused -> Active -> Expiring -> Active -> Closing -> Locked
        sm.TryTransition(ClientSessionState.Locked, "boot_done").Should().BeTrue();
        sm.TryTransition(ClientSessionState.Authenticating, "login_start").Should().BeTrue();
        sm.TryTransition(ClientSessionState.Active, "login_ok").Should().BeTrue();
        sm.TryTransition(ClientSessionState.Paused, "pause").Should().BeTrue();
        sm.TryTransition(ClientSessionState.Active, "resume").Should().BeTrue();
        sm.TryTransition(ClientSessionState.Expiring, "low_time").Should().BeTrue();
        sm.TryTransition(ClientSessionState.Active, "extended").Should().BeTrue();
        sm.TryTransition(ClientSessionState.Closing, "end_session").Should().BeTrue();
        sm.TryTransition(ClientSessionState.Locked, "locked").Should().BeTrue();

        sm.CurrentState.Should().Be(ClientSessionState.Locked);
        events.Should().HaveCount(9);
        events[0].PreviousState.Should().Be(ClientSessionState.Booting);
        events[0].NewState.Should().Be(ClientSessionState.Locked);
        events[0].Reason.Should().Be("boot_done");
    }

    [Fact]
    public void SessionStateMachineHandlesOfflineRestoreMaintenanceAndLockHelper()
    {
        var sm = new SessionStateMachine(NullLogger<SessionStateMachine>.Instance);

        // LockSession from Booting -> directly Locked.
        sm.LockSession("boot_lock").Should().BeTrue();
        sm.CurrentState.Should().Be(ClientSessionState.Locked);

        // LockSession when already Locked -> no-op returns true.
        sm.LockSession("already_locked").Should().BeTrue();

        // RestoreFromOffline when NOT Offline -> returns false safely.
        sm.RestoreFromOffline("not_offline").Should().BeFalse();

        // Active -> Offline -> RestoreFromOffline -> Active.
        sm.TryTransition(ClientSessionState.Authenticating, "auth").Should().BeTrue();
        sm.TryTransition(ClientSessionState.Active, "active").Should().BeTrue();
        sm.TryTransition(ClientSessionState.Offline, "net_drop").Should().BeTrue();
        sm.CurrentState.Should().Be(ClientSessionState.Offline);
        sm.StateBeforeOffline.Should().Be(ClientSessionState.Active);

        // Illegal transition out of Offline to a different state (e.g. Paused) is ignored.
        sm.TryTransition(ClientSessionState.Paused, "wrong_restore").Should().BeFalse();
        sm.CurrentState.Should().Be(ClientSessionState.Offline);

        // Legal restore to StateBeforeOffline.
        sm.RestoreFromOffline("net_back").Should().BeTrue();
        sm.CurrentState.Should().Be(ClientSessionState.Active);
        sm.StateBeforeOffline.Should().BeNull();

        // Any non-Maintenance state -> Maintenance -> Closing -> Locked.
        sm.TryTransition(ClientSessionState.Maintenance, "tech_mode").Should().BeTrue();
        sm.CurrentState.Should().Be(ClientSessionState.Maintenance);

        // Maintenance -> Maintenance is illegal (ignored).
        sm.TryTransition(ClientSessionState.Maintenance, "dup_maint").Should().BeFalse();

        // LockSession from Maintenance goes Maintenance -> Closing -> Locked.
        sm.LockSession("exit_maint").Should().BeTrue();
        sm.CurrentState.Should().Be(ClientSessionState.Locked);

        // LockSession from Closing completes Closing -> Locked.
        sm.TryTransition(ClientSessionState.Closing, "closing_only").Should().BeTrue();
        sm.LockSession("finish_closing").Should().BeTrue();
        sm.CurrentState.Should().Be(ClientSessionState.Locked);

        // Offline -> Closing clears StateBeforeOffline so reconnect does not unlock.
        sm.TryTransition(ClientSessionState.Authenticating, "a").Should().BeTrue();
        sm.TryTransition(ClientSessionState.Active, "b").Should().BeTrue();
        sm.TryTransition(ClientSessionState.Offline, "c").Should().BeTrue();
        sm.LockSession("offline_lock").Should().BeTrue();
        sm.CurrentState.Should().Be(ClientSessionState.Locked);
        sm.StateBeforeOffline.Should().BeNull();
    }

    [Theory]
    [InlineData(ClientSessionState.Booting, ClientSessionState.Active)]
    [InlineData(ClientSessionState.Booting, ClientSessionState.Authenticating)]
    [InlineData(ClientSessionState.Booting, ClientSessionState.Paused)]
    [InlineData(ClientSessionState.Locked, ClientSessionState.Active)]
    [InlineData(ClientSessionState.Locked, ClientSessionState.Paused)]
    [InlineData(ClientSessionState.Locked, ClientSessionState.Expiring)]
    [InlineData(ClientSessionState.Locked, ClientSessionState.Locked)]
    [InlineData(ClientSessionState.Authenticating, ClientSessionState.Locked)]
    [InlineData(ClientSessionState.Authenticating, ClientSessionState.Paused)]
    [InlineData(ClientSessionState.Active, ClientSessionState.Locked)]
    [InlineData(ClientSessionState.Active, ClientSessionState.Authenticating)]
    [InlineData(ClientSessionState.Paused, ClientSessionState.Expiring)]
    [InlineData(ClientSessionState.Expiring, ClientSessionState.Paused)]
    [InlineData(ClientSessionState.Closing, ClientSessionState.Closing)]
    [InlineData(ClientSessionState.Closing, ClientSessionState.Active)]
    [InlineData(ClientSessionState.Offline, ClientSessionState.Offline)]
    [InlineData(ClientSessionState.Maintenance, ClientSessionState.Active)]
    public void SessionStateMachineIgnoresIllegalTransitionsWithoutThrowing(
        ClientSessionState startState,
        ClientSessionState illegalTarget)
    {
        var sm = CreateMachineInState(startState);
        var fired = false;
        sm.StateChanged += (_, _) => fired = true;

        var result = sm.TryTransition(illegalTarget, "illegal_test");

        result.Should().BeFalse();
        sm.CurrentState.Should().Be(startState);
        fired.Should().BeFalse();
    }

    [Fact]
    public void MonotonicServerClockIgnoresWindowsWallClockTamperingAndSmoothsDrift()
    {
        var tamperClock = new WallClockTamperTimeProvider(
            initialWallUtc: new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero));
        var serverClock = new MonotonicServerClock(tamperClock);

        serverClock.IsSynchronized.Should().BeFalse();
        serverClock.ServerNowUtc.Should().BeNull();
        serverClock.ComputeRemainingSeconds(new DateTimeOffset(2026, 12, 14, 11, 0, 0, TimeSpan.Zero)).Should().BeNull();

        // Sync with 100ms RTT: server says 10:00:00.000, midpoint estimate at response receipt = 10:00:00.050.
        var reqStart = tamperClock.GetTimestamp();
        tamperClock.AdvanceMonotonic(TimeSpan.FromMilliseconds(100));
        var respRecv = tamperClock.GetTimestamp();
        var serverBaseUtc = new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);

        serverClock.Sync(serverBaseUtc, reqStart, respRecv);
        serverClock.IsSynchronized.Should().BeTrue();
        serverClock.LastRtt.Should().Be(TimeSpan.FromMilliseconds(100));
        serverClock.ServerNowUtc.Should().Be(serverBaseUtc.AddMilliseconds(50));

        var sessionEnd = serverBaseUtc.AddMinutes(30).AddMilliseconds(50);
        serverClock.ComputeRemainingSeconds(sessionEnd).Should().Be(1800);

        // Tamper Windows wall clock FORWARD +4 hours and BACKWARD -6 hours while monotonic only advances 10 seconds!
        tamperClock.TamperWallClock(TimeSpan.FromHours(4));
        tamperClock.AdvanceMonotonic(TimeSpan.FromSeconds(5));
        tamperClock.TamperWallClock(TimeSpan.FromHours(-6));
        tamperClock.AdvanceMonotonic(TimeSpan.FromSeconds(5));

        // Remaining seconds decreased by strictly 10 seconds (immune to wall-clock jumps!).
        serverClock.ComputeRemainingSeconds(sessionEnd).Should().Be(1790);
        serverClock.MonotonicUptimeMs.Should().Be(10_100);

        // Small drift (400ms) is smoothed via EWMA (alpha = 0.25 -> +100ms adjustment).
        var s2Start = tamperClock.GetTimestamp();
        var s2Recv = tamperClock.GetTimestamp();
        var currentEstimated = serverClock.ServerNowUtc!.Value;
        serverClock.Sync(currentEstimated.AddMilliseconds(400), s2Start, s2Recv);
        serverClock.ServerNowUtc!.Value.Should().BeCloseTo(currentEstimated.AddMilliseconds(100), TimeSpan.FromMilliseconds(2));

        // Large step (>= 2s, e.g. server NTP jump +10s) snaps directly.
        var s3Start = tamperClock.GetTimestamp();
        var s3Recv = tamperClock.GetTimestamp();
        var jumpTarget = serverClock.ServerNowUtc!.Value.AddSeconds(10);
        serverClock.Sync(jumpTarget, s3Start, s3Recv);
        serverClock.ServerNowUtc!.Value.Should().Be(jumpTarget);

        // Past session end clamps to 0 seconds.
        tamperClock.AdvanceMonotonic(TimeSpan.FromHours(2));
        serverClock.ComputeRemainingSeconds(sessionEnd).Should().Be(0);
    }

    [Fact]
    public void OfflinePolicyGraceThenLockLocksAtExactGraceMinutesAndCancelsOnReconnect()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 16, 0, 0, TimeSpan.Zero));
        var sm = CreateMachineInState(ClientSessionState.Active);
        using var controller = new OfflinePolicyController(
            sm,
            clock,
            OfflinePolicyMode.GraceThenLock,
            initialGraceMinutes: 10,
            NullLogger<OfflinePolicyController>.Instance);

        // Disconnect while Active -> Offline, stays unlocked for 9m59s.
        controller.OnDisconnected();
        sm.CurrentState.Should().Be(ClientSessionState.Offline);
        clock.Advance(TimeSpan.FromMinutes(9) + TimeSpan.FromSeconds(59));
        sm.CurrentState.Should().Be(ClientSessionState.Offline);

        // Reconnect before 10m -> cancels grace timer and restores Active!
        controller.OnReconnected();
        sm.CurrentState.Should().Be(ClientSessionState.Active);

        // Advancing another 10m after reconnect does NOT lock!
        clock.Advance(TimeSpan.FromMinutes(10));
        sm.CurrentState.Should().Be(ClientSessionState.Active);

        // Disconnect again and let full 10m expire -> locks immediately at 10m!
        controller.OnDisconnected();
        sm.CurrentState.Should().Be(ClientSessionState.Offline);
        clock.Advance(TimeSpan.FromMinutes(10));
        sm.CurrentState.Should().Be(ClientSessionState.Locked);

        // Reconnecting after grace-expired lock MUST stay Locked (never auto-unlock!).
        controller.OnReconnected();
        sm.CurrentState.Should().Be(ClientSessionState.Locked);
    }

    [Fact]
    public void OfflinePolicySupportsLockImmediatelyContinueAndReconcileAndPolicyUpdateJson()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 16, 0, 0, TimeSpan.Zero));
        var sm = CreateMachineInState(ClientSessionState.Active);
        using var controller = new OfflinePolicyController(
            sm,
            clock,
            OfflinePolicyMode.LockImmediately,
            initialGraceMinutes: 10,
            NullLogger<OfflinePolicyController>.Instance);

        // LockImmediately locks right away upon disconnect.
        controller.OnDisconnected();
        sm.CurrentState.Should().Be(ClientSessionState.Locked);

        // Switch via PolicyUpdate JSON to ContinueAndReconcile.
        using var policyDoc = JsonDocument.Parse("""{"offlinePolicy":"ContinueAndReconcile","offlineGraceMinutes":15}""");
        OfflinePolicyController.TryParsePolicyUpdate(policyDoc.RootElement, out var parsedMode, out var parsedMinutes)
            .Should().BeTrue();
        parsedMode.Should().Be(OfflinePolicyMode.ContinueAndReconcile);
        parsedMinutes.Should().Be(15);

        controller.ApplyPolicy(parsedMode, parsedMinutes);

        // Unlock to Active, disconnect, advance 2 hours -> still Offline (not locked), reconnect -> restores Active!
        sm.TryTransition(ClientSessionState.Authenticating, "reopen").Should().BeTrue();
        sm.TryTransition(ClientSessionState.Active, "reopen").Should().BeTrue();
        controller.OnDisconnected();
        sm.CurrentState.Should().Be(ClientSessionState.Offline);

        clock.Advance(TimeSpan.FromHours(2));
        sm.CurrentState.Should().Be(ClientSessionState.Offline);

        controller.OnReconnected();
        sm.CurrentState.Should().Be(ClientSessionState.Active);
    }

    private static SessionStateMachine CreateMachineInState(ClientSessionState state)
    {
        var sm = new SessionStateMachine(NullLogger<SessionStateMachine>.Instance);
        if (state == ClientSessionState.Booting)
        {
            return sm;
        }

        sm.TryTransition(ClientSessionState.Locked, "init");
        if (state == ClientSessionState.Locked)
        {
            return sm;
        }

        if (state == ClientSessionState.Closing)
        {
            sm.TryTransition(ClientSessionState.Closing, "init");
            return sm;
        }

        if (state == ClientSessionState.Offline)
        {
            sm.TryTransition(ClientSessionState.Offline, "init");
            return sm;
        }

        if (state == ClientSessionState.Maintenance)
        {
            sm.TryTransition(ClientSessionState.Maintenance, "init");
            return sm;
        }

        sm.TryTransition(ClientSessionState.Authenticating, "init");
        if (state == ClientSessionState.Authenticating)
        {
            return sm;
        }

        sm.TryTransition(ClientSessionState.Active, "init");
        if (state == ClientSessionState.Paused)
        {
            sm.TryTransition(ClientSessionState.Paused, "init");
        }
        else if (state == ClientSessionState.Expiring)
        {
            sm.TryTransition(ClientSessionState.Expiring, "init");
        }

        return sm;
    }

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }

    private sealed class WallClockTamperTimeProvider(DateTimeOffset initialWallUtc) : TimeProvider
    {
        private DateTimeOffset wallUtc = initialWallUtc;
        private long monotonicTicks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override DateTimeOffset GetUtcNow() => wallUtc;

        public override long GetTimestamp() => Interlocked.Read(ref monotonicTicks);

        public void TamperWallClock(TimeSpan offset) => wallUtc = wallUtc.Add(offset);

        public void AdvanceMonotonic(TimeSpan delta)
        {
            Interlocked.Add(ref monotonicTicks, delta.Ticks);
            wallUtc = wallUtc.Add(delta);
        }
    }
}
