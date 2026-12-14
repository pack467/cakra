using FluentAssertions;
using Microsoft.Extensions.Time.Testing;
using Server.Api.Modules.Devices;
using Shared;

namespace Server.Api.Tests;

public sealed class RealtimePrimitivesTests
{
    [Theory]
    [InlineData(ClientSessionState.Booting, DeviceStatus.Locked)]
    [InlineData(ClientSessionState.Locked, DeviceStatus.Locked)]
    [InlineData(ClientSessionState.Authenticating, DeviceStatus.Locked)]
    [InlineData(ClientSessionState.Closing, DeviceStatus.Locked)]
    [InlineData(ClientSessionState.Active, DeviceStatus.InUse)]
    [InlineData(ClientSessionState.Paused, DeviceStatus.InUse)]
    [InlineData(ClientSessionState.Expiring, DeviceStatus.Expiring)]
    [InlineData(ClientSessionState.Maintenance, DeviceStatus.Maintenance)]
    [InlineData(ClientSessionState.Offline, DeviceStatus.Offline)]
    public void DeviceStatusMapperMapsAllClientSessionStatesCorrectly(
        ClientSessionState clientState,
        DeviceStatus expected)
    {
        DeviceStatusMapper.FromClientState(clientState).Should().Be(expected);
    }

    [Fact]
    public void ConnectionRegistryHandlesRegisterReplaceUnregisterAndAbortCleanly()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 22, 0, 0, TimeSpan.Zero));
        using var registry = new ConnectionRegistry(clock);
        var deviceId = Guid.CreateVersion7();

        var abortedConn1 = false;
        var abortedConn2 = false;

        var reg1 = registry.Register(deviceId, "conn-1", () => abortedConn1 = true);
        reg1.ReplacedPrevious.Should().BeFalse();
        reg1.CancelledDisconnectGrace.Should().BeFalse();
        registry.TryGetConnectionId(deviceId, out var activeId).Should().BeTrue();
        activeId.Should().Be("conn-1");

        // Replacing same device with new connection invokes old abort callback cleanly.
        var reg2 = registry.Register(deviceId, "conn-2", () => abortedConn2 = true);
        reg2.ReplacedPrevious.Should().BeTrue();
        abortedConn1.Should().BeTrue();
        abortedConn2.Should().BeFalse();

        // Late OnDisconnected from old conn-1 must NOT evict conn-2!
        registry.Unregister(deviceId, "conn-1").Should().BeFalse();
        registry.IsConnected(deviceId).Should().BeTrue();
        registry.TryGetConnectionId(deviceId, out activeId).Should().BeTrue();
        activeId.Should().Be("conn-2");

        // AbortAndRemove disconnects active conn-2 and removes it.
        registry.AbortAndRemove(deviceId).Should().BeTrue();
        abortedConn2.Should().BeTrue();
        registry.IsConnected(deviceId).Should().BeFalse();
    }

    [Fact]
    public async Task ConnectionRegistryGraceTimerFiresAtFifteenSecondsAndCancelsOnReconnectUsingFakeTimeProvider()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 22, 0, 0, TimeSpan.Zero));
        using var registry = new ConnectionRegistry(clock);
        var deviceA = Guid.CreateVersion7();
        var deviceB = Guid.CreateVersion7();

        var deviceAOfflineTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var deviceBOfflineFired = false;

        registry.Register(deviceA, "conn-a1", () => { });
        registry.Unregister(deviceA, "conn-a1").Should().BeTrue();
        registry.ScheduleDisconnectGrace(deviceA, TimeSpan.FromSeconds(15), () =>
        {
            deviceAOfflineTcs.TrySetResult();
            return Task.CompletedTask;
        });

        registry.Register(deviceB, "conn-b1", () => { });
        registry.Unregister(deviceB, "conn-b1").Should().BeTrue();
        registry.ScheduleDisconnectGrace(deviceB, TimeSpan.FromSeconds(15), () =>
        {
            deviceBOfflineFired = true;
            return Task.CompletedTask;
        });

        // At +14s, neither grace timer has fired.
        clock.Advance(TimeSpan.FromSeconds(14));
        deviceAOfflineTcs.Task.IsCompleted.Should().BeFalse();
        deviceBOfflineFired.Should().BeFalse();

        // Device B reconnects before 15s -> cancels its grace timer!
        var reconnect = registry.Register(deviceB, "conn-b2", () => { });
        reconnect.CancelledDisconnectGrace.Should().BeTrue();

        // Advance +1s (total 15s) -> Device A's grace callback fires; Device B's does NOT!
        clock.Advance(TimeSpan.FromSeconds(1));
        await deviceAOfflineTcs.Task.WaitAsync(TimeSpan.FromSeconds(2));

        clock.Advance(TimeSpan.FromSeconds(30));
        deviceBOfflineFired.Should().BeFalse();
    }

    [Fact]
    public void CommandExpiryPolicyExpiresMessagesAfterFiveMinutesAndKeepsLockQueuedLonger()
    {
        var issuedAt = new DateTimeOffset(2026, 12, 14, 22, 0, 0, TimeSpan.Zero);

        CommandExpiryPolicy.IsExpired("Message", issuedAt, issuedAt.AddMinutes(4) + TimeSpan.FromSeconds(59))
            .Should().BeFalse();
        CommandExpiryPolicy.IsExpired("Message", issuedAt, issuedAt.AddMinutes(5))
            .Should().BeTrue();

        CommandExpiryPolicy.IsExpired("Lock", issuedAt, issuedAt.AddHours(1))
            .Should().BeFalse();
        CommandExpiryPolicy.IsExpired("Lock", issuedAt, issuedAt.AddHours(24))
            .Should().BeTrue();
    }
}
