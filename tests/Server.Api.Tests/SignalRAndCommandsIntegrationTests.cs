using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Server.Api.Modules.Auth;
using Server.Api.Modules.Devices;
using Server.Core.Devices;
using Server.Core.Sessions;
using Server.Data;
using Shared;
using Shared.Protocol;
using AuthLoginRequest = Server.Api.Modules.Auth.LoginRequest;
using ClientLoginRequest = Shared.Protocol.LoginRequest;
using LockCommand = Shared.Protocol.Lock;

namespace Server.Api.Tests;

public sealed class SignalRAndCommandsIntegrationTests : IAsyncLifetime
{
    private readonly string tempDir;
    private readonly string dbPath;
    private readonly string connectionString;

    public SignalRAndCommandsIntegrationTests()
    {
        tempDir = Path.Combine(Path.GetTempPath(), "cakra-signalr-tests", Guid.NewGuid().ToString("N"));
        dbPath = Path.Combine(tempDir, "billing.db");
        Directory.CreateDirectory(tempDir);
        connectionString = new SqliteConnectionStringBuilder { DataSource = dbPath }.ToString();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(tempDir))
        {
            try
            {
                Directory.Delete(tempDir, recursive: true);
            }
            catch (IOException)
            {
            }
        }

        return Task.CompletedTask;
    }

    [Fact]
    public async Task ClientHubAuthRejectsInvalidAndRevokedDevicesAndAbortsActiveConnectionOnRevoke()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 22, 0, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(clock);
        using var ownerSession = await SetupVerifiedOwnerAsync(factory, clock);
        var paired = await PairDeviceAsync(factory, ownerSession, "AA:BB:CC:DD:EE:01", "PC-01");

        // 1. Missing Authorization header -> 401.
        await using (var anonHub = BuildClientHubConnection(factory, authorizationHeader: null))
        {
            var act = () => anonHub.StartAsync();
            var ex = await act.Should().ThrowAsync<HttpRequestException>();
            ex.Which.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // 2. Wrong device secret -> 401.
        await using (var wrongHub = BuildClientHubConnection(factory, $"Device {paired.DeviceId:D}:wrong-secret"))
        {
            var act = () => wrongHub.StartAsync();
            var ex = await act.Should().ThrowAsync<HttpRequestException>();
            ex.Which.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // 3. Connect DashboardHub and valid ClientHub; revoking device immediately aborts active connection.
        var dashboardOfflineEvent = new TaskCompletionSource<DeviceStatusChangedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var dashboardHub = BuildDashboardHubConnection(factory, ownerSession.GetCookieHeader());
        dashboardHub.On<DeviceStatusChangedEvent>(nameof(IDashboardCallbacks.DeviceStatusChanged), evt =>
        {
            if (evt.DeviceId == paired.DeviceId && evt.Status == DeviceStatus.Offline)
            {
                dashboardOfflineEvent.TrySetResult(evt);
            }
        });
        await dashboardHub.StartAsync();

        var clientClosed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var clientHub = BuildClientHubConnection(factory, $"Device {paired.DeviceId:D}:{paired.DeviceSecret}");
        clientHub.Closed += _ =>
        {
            clientClosed.TrySetResult();
            return Task.CompletedTask;
        };
        await clientHub.StartAsync();
        var registry = factory.Services.GetRequiredService<ConnectionRegistry>();
        await WaitForPredicateAsync(() => registry.IsConnected(paired.DeviceId));

        // Revoke active device via dashboard endpoint.
        var revokeRes = await ownerSession.PostJsonAsync($"/api/devices/{paired.DeviceId:D}/revoke", new { });
        revokeRes.StatusCode.Should().Be(HttpStatusCode.OK);

        await clientClosed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var offlineEvt = await dashboardOfflineEvent.Task.WaitAsync(TimeSpan.FromSeconds(5));
        offlineEvt.Status.Should().Be(DeviceStatus.Offline);

        // 4. Subsequent reconnect attempt with revoked secret -> 401.
        await using (var revokedHub = BuildClientHubConnection(factory, $"Device {paired.DeviceId:D}:{paired.DeviceSecret}"))
        {
            var act = () => revokedHub.StartAsync();
            var ex = await act.Should().ThrowAsync<HttpRequestException>();
            ex.Which.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }
    }

    [Fact]
    public async Task ClientHubValidatesHelloAndUpdatesDeviceAndActiveSessionOnHeartbeat()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 22, 5, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(clock);
        using var ownerSession = await SetupVerifiedOwnerAsync(factory, clock);
        var paired = await PairDeviceAsync(factory, ownerSession, "AA:BB:CC:DD:EE:02", "PC-02");

        // Seed an active session for this device to verify ISessionHeartbeatService integration.
        Guid activeSessionId;
        await using (var seedScope = factory.Services.CreateAsyncScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<BillingDbContext>();
            var session = new Session
            {
                DeviceId = paired.DeviceId,
                StartedAt = clock.GetUtcNow().AddMinutes(-15),
                LastSeenAt = clock.GetUtcNow().AddMinutes(-1),
                Status = SessionStatus.Active,
                Charged = Money.FromRupiah(0),
            };
            db.Sessions.Add(session);
            await db.SaveChangesAsync();
            activeSessionId = session.Id;
        }

        await using var clientHub = BuildClientHubConnection(factory, $"Device {paired.DeviceId:D}:{paired.DeviceSecret}");
        await clientHub.StartAsync();

        // Wrong protocol version -> HubException.
        var badProto = () => clientHub.InvokeAsync(
            nameof(IClientHub.Hello),
            new Hello(paired.DeviceId, "1.1.0", "PC-02-NEW", "AA:BB:CC:DD:EE:02") { ProtocolVersion = 999 });
        await badProto.Should().ThrowAsync<HubException>();

        // Spoofed deviceId -> HubException.
        var spoofedHello = () => clientHub.InvokeAsync(
            nameof(IClientHub.Hello),
            new Hello(Guid.CreateVersion7(), "1.1.0", "PC-SPOOF", "AA:BB:CC:DD:EE:02"));
        await spoofedHello.Should().ThrowAsync<HubException>();

        // Valid Hello updates version & hostname.
        await clientHub.InvokeAsync(
            nameof(IClientHub.Hello),
            new Hello(paired.DeviceId, "1.2.3", "PC-02-RENAMED", "AA:BB:CC:DD:EE:02"));

        // Spoofed Heartbeat -> HubException.
        var spoofedHb = () => clientHub.InvokeAsync<HeartbeatReply>(
            nameof(IClientHub.Heartbeat),
            new Heartbeat(Guid.CreateVersion7(), ClientSessionState.Active, 100_000));
        await spoofedHb.Should().ThrowAsync<HubException>();

        // Advance 3 seconds and send valid Heartbeat.
        clock.Advance(TimeSpan.FromSeconds(3));
        var expectedNow = clock.GetUtcNow();
        var reply = await clientHub.InvokeAsync<HeartbeatReply>(
            nameof(IClientHub.Heartbeat),
            new Heartbeat(paired.DeviceId, ClientSessionState.Active, 120_000));

        reply.ServerTimeUtc.Should().Be(expectedNow);
        reply.Session.Should().NotBeNull();
        reply.Session!.SessionId.Should().Be(activeSessionId);

        // Unknown member LoginRequest fails cleanly with HubException; Telemetry/Chat/Print do not throw.
        var loginAct = () => clientHub.InvokeAsync(
            nameof(IClientHub.LoginRequest),
            new ClientLoginRequest("user1", "1234"));
        await loginAct.Should().ThrowAsync<HubException>();

        await clientHub.InvokeAsync(
            nameof(IClientHub.Telemetry),
            new Telemetry(55.0, 62.0, 25.5, 40.0, 4_000_000_000, 16_000_000_000, 100_000_000_000, 500_000_000_000, true));
        await clientHub.InvokeAsync(nameof(IClientHub.ChatMessage), new ChatMessage("Halo operator"));
        await clientHub.InvokeAsync(nameof(IClientHub.PrintEvent), new PrintEvent(3, "HP LaserJet", "invoice.pdf"));

        // Verify persisted device & session timestamps before client logout.
        await using (var verifyScope = factory.Services.CreateAsyncScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<BillingDbContext>();
            var device = await db.Devices.AsNoTracking().SingleAsync(d => d.Id == paired.DeviceId);
            device.ClientVersion.Should().Be("1.2.3");
            device.Hostname.Should().Be("PC-02-RENAMED");
            device.Status.Should().Be(DeviceStatus.InUse);
            device.LastSeenAt.Should().Be(expectedNow);

            var session = await db.Sessions.AsNoTracking().SingleAsync(s => s.Id == activeSessionId);
            session.LastSeenAt.Should().Be(expectedNow);
        }

        // Stage 11: LogoutRequest closes active session cleanly; invoking again without an active session throws HubException.
        await clientHub.InvokeAsync(nameof(IClientHub.LogoutRequest), new LogoutRequest());
        var secondLogoutAct = () => clientHub.InvokeAsync(
            nameof(IClientHub.LogoutRequest),
            new LogoutRequest());
        await secondLogoutAct.Should().ThrowAsync<HubException>();
    }

    [Fact]
    public async Task DashboardHubReceivesConnectTamperGraceDisconnectAndWatchdogEvents()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 22, 10, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(clock);
        using var ownerSession = await SetupVerifiedOwnerAsync(factory, clock);
        using var operatorSession = await CreateAndLoginOperatorAsync(factory, ownerSession, "oprt1", "Oper!1234");
        var paired = await PairDeviceAsync(factory, ownerSession, "AA:BB:CC:DD:EE:03", "PC-03");

        // 1. Anonymous rejected from DashboardHub with 401.
        await using (var anonDash = BuildDashboardHubConnection(factory, cookieHeader: null))
        {
            var act = () => anonDash.StartAsync();
            var ex = await act.Should().ThrowAsync<HttpRequestException>();
            ex.Which.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // 2. Operator (CanOperate) connects to DashboardHub and records events.
        var statusEvents = new ConcurrentQueue<DeviceStatusChangedEvent>();
        var alertEvents = new ConcurrentQueue<AlertRaisedEvent>();
        var eventSignal = new SemaphoreSlim(0);

        await using var dashHub = BuildDashboardHubConnection(factory, operatorSession.GetCookieHeader());
        dashHub.On<DeviceStatusChangedEvent>(nameof(IDashboardCallbacks.DeviceStatusChanged), evt =>
        {
            if (evt.DeviceId == paired.DeviceId)
            {
                statusEvents.Enqueue(evt);
                eventSignal.Release();
            }
        });
        dashHub.On<AlertRaisedEvent>(nameof(IDashboardCallbacks.AlertRaised), alert =>
        {
            if (alert.DeviceId == paired.DeviceId)
            {
                alertEvents.Enqueue(alert);
                eventSignal.Release();
            }
        });
        await dashHub.StartAsync();

        // 3. Connect PC -> DashboardHub receives Locked.
        var clientHub1 = BuildClientHubConnection(factory, $"Device {paired.DeviceId:D}:{paired.DeviceSecret}");
        await clientHub1.StartAsync();
        await WaitForConditionAsync(() => statusEvents.Any(e => e.Status == DeviceStatus.Locked), eventSignal);

        // 4. TamperEvent -> DeviceStatusChanged(Tamper) + AlertRaised + audit_log.
        await clientHub1.InvokeAsync(
            nameof(IClientHub.TamperEvent),
            new TamperEvent("shell_killed", "explorer.exe terminated"));

        await WaitForConditionAsync(
            () => statusEvents.Any(e => e.Status == DeviceStatus.Tamper)
                && alertEvents.Any(a => a.Kind == "shell_killed" && a.Severity == "Critical"),
            eventSignal);

        // 4b. ChatMessage (Call Operator) -> DashboardHub receives AlertRaised("OperatorCalled").
        await clientHub1.InvokeAsync(
            nameof(IClientHub.ChatMessage),
            new ChatMessage("Minta bantuan headset"));

        await WaitForConditionAsync(
            () => alertEvents.Any(a =>
                a.Kind == "OperatorCalled"
                && a.Severity == "Info"
                && a.DeviceId == paired.DeviceId
                && a.Detail.Contains("Minta bantuan headset", StringComparison.Ordinal)),
            eventSignal);

        await using (var auditScope = factory.Services.CreateAsyncScope())
        {
            var db = auditScope.ServiceProvider.GetRequiredService<BillingDbContext>();
            var hasTamperAudit = await db.AuditLogs.AsNoTracking()
                .AnyAsync(a => a.Action == "devices.tamper_event" && a.Target == paired.DeviceId.ToString("D"));
            hasTamperAudit.Should().BeTrue();
        }

        var registry = factory.Services.GetRequiredService<ConnectionRegistry>();

        // 5. Disconnect and reconnect within 15s grace (after 10s) -> NO Offline flicker!
        await clientHub1.DisposeAsync();
        await WaitForPredicateAsync(() => registry.HasPendingDisconnectGrace(paired.DeviceId));
        clock.Advance(TimeSpan.FromSeconds(10));

        var clientHub2 = BuildClientHubConnection(factory, $"Device {paired.DeviceId:D}:{paired.DeviceSecret}");
        await clientHub2.StartAsync();
        await WaitForPredicateAsync(() => registry.IsConnected(paired.DeviceId));
        // Advance another 6 seconds (16s since first disconnect) -> grace was cancelled, still NOT Offline!
        clock.Advance(TimeSpan.FromSeconds(6));
        statusEvents.Should().NotContain(e => e.Status == DeviceStatus.Offline);

        // 6. Disconnect without reconnecting -> advance 15s grace -> Offline event pushed & persisted.
        await clientHub2.DisposeAsync();
        await WaitForPredicateAsync(() => registry.HasPendingDisconnectGrace(paired.DeviceId));
        clock.Advance(ClientHub.DisconnectGracePeriod);
        await WaitForConditionAsync(() => statusEvents.Any(e => e.Status == DeviceStatus.Offline), eventSignal);

        // 7. Reconnect, send heartbeat, then go silent for >20s -> DeviceWatchdog marks Offline!
        statusEvents.Clear();
        await using var clientHub3 = BuildClientHubConnection(factory, $"Device {paired.DeviceId:D}:{paired.DeviceSecret}");
        await clientHub3.StartAsync();
        await WaitForConditionAsync(() => statusEvents.Any(e => e.Status == DeviceStatus.Locked), eventSignal);

        clock.Advance(TimeSpan.FromSeconds(21));
        var watchdog = factory.Services.GetRequiredService<DeviceWatchdog>();
        await watchdog.SweepOnceAsync();

        await WaitForConditionAsync(() => statusEvents.Any(e => e.Status == DeviceStatus.Offline), eventSignal);

        await using (var verifyScope = factory.Services.CreateAsyncScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<BillingDbContext>();
            var device = await db.Devices.AsNoTracking().SingleAsync(d => d.Id == paired.DeviceId);
            device.Status.Should().Be(DeviceStatus.Offline);
        }
    }

    [Fact]
    public async Task RestCommandsDeliverAllFiveTypesWithAuditAndSub500MsLatency()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 22, 15, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(clock);
        using var ownerSession = await SetupVerifiedOwnerAsync(factory, clock);
        using var operatorSession = await CreateAndLoginOperatorAsync(factory, ownerSession, "oprt2", "Oper!1234");
        var paired = await PairDeviceAsync(factory, ownerSession, "AA:BB:CC:DD:EE:04", "PC-04");

        var receivedTypes = new ConcurrentQueue<string>();
        await using var clientHub = BuildClientHubConnection(factory, $"Device {paired.DeviceId:D}:{paired.DeviceSecret}");

        clientHub.On<LockCommand>(nameof(IClientCallbacks.Lock), async cmd =>
        {
            receivedTypes.Enqueue(nameof(LockCommand));
            await clientHub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true, null));
        });
        clientHub.On<Unlock>(nameof(IClientCallbacks.Unlock), async cmd =>
        {
            receivedTypes.Enqueue(nameof(Unlock));
            await clientHub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true, null));
        });
        clientHub.On<Message>(nameof(IClientCallbacks.Message), async cmd =>
        {
            receivedTypes.Enqueue($"{nameof(Message)}:{cmd.Text}");
            await clientHub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true, null));
        });
        clientHub.On<Restart>(nameof(IClientCallbacks.Restart), async cmd =>
        {
            receivedTypes.Enqueue($"{nameof(Restart)}:{cmd.DelaySeconds}");
            await clientHub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true, null));
        });
        clientHub.On<Shutdown>(nameof(IClientCallbacks.Shutdown), async cmd =>
        {
            receivedTypes.Enqueue($"{nameof(Shutdown)}:{cmd.DelaySeconds}");
            await clientHub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true, null));
        });

        await clientHub.StartAsync();
        var registry = factory.Services.GetRequiredService<ConnectionRegistry>();
        await WaitForPredicateAsync(() => registry.IsConnected(paired.DeviceId));

        // 1. Lock (with empty body, simulating curl without JSON body).
        var lockRes = await operatorSession.PostEmptyAsync($"/api/devices/{paired.DeviceId:D}/commands/lock");
        var lockRaw = await lockRes.Content.ReadAsStringAsync();
        lockRes.StatusCode.Should().Be(HttpStatusCode.OK, because: lockRaw);
        var lockBody = JsonSerializer.Deserialize<DeviceCommandDeliveryResult>(lockRaw, JsonSerializerOptions.Web)!;
        lockBody.Status.Should().Be(CommandStatus.Acked);
        lockBody.Attempts.Should().Be(1);

        // 2. Unlock (measure round-trip latency after warmup -> strictly < 500 ms).
        var sw = Stopwatch.StartNew();
        var unlockRes = await operatorSession.PostJsonAsync($"/api/devices/{paired.DeviceId:D}/commands/unlock", new DeviceCommandRequest());
        sw.Stop();
        unlockRes.StatusCode.Should().Be(HttpStatusCode.OK);
        sw.ElapsedMilliseconds.Should().BeLessThan(500);

        // 3. Message.
        var msgRes = await operatorSession.PostJsonAsync(
            $"/api/devices/{paired.DeviceId:D}/commands/message",
            new DeviceMessageCommandRequest("Waktu tersisa 5 menit"));
        msgRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // 4. Restart.
        var restartRes = await operatorSession.PostJsonAsync(
            $"/api/devices/{paired.DeviceId:D}/commands/restart",
            new DevicePowerCommandRequest(DelaySeconds: 30));
        restartRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // 5. Shutdown.
        var shutdownRes = await operatorSession.PostJsonAsync(
            $"/api/devices/{paired.DeviceId:D}/commands/shutdown",
            new DevicePowerCommandRequest(DelaySeconds: 0));
        shutdownRes.StatusCode.Should().Be(HttpStatusCode.OK);

        receivedTypes.Should().BeEquivalentTo([
            nameof(LockCommand),
            nameof(Unlock),
            "Message:Waktu tersisa 5 menit",
            "Restart:30",
            "Shutdown:0",
        ]);

        // List history endpoint returns all 5 Acked commands.
        var listRes = await operatorSession.Client.GetAsync($"/api/devices/{paired.DeviceId:D}/commands");
        listRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var history = (await listRes.Content.ReadFromJsonAsync<List<DeviceCommandDeliveryResult>>())!;
        history.Should().HaveCount(5);
        history.Should().OnlyContain(c => c.Status == CommandStatus.Acked);

        // Audit logs contain all 5 issued commands.
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        var auditCount = await db.AuditLogs.AsNoTracking()
            .CountAsync(a => a.Action == "devices.command_issued" && a.Target == paired.DeviceId.ToString("D"));
        auditCount.Should().Be(5);
    }

    [Fact]
    public async Task RestCommandsRetryWithSameCommandIdAndEnforceClientAndServerIdempotency()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 22, 20, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(clock);
        using var ownerSession = await SetupVerifiedOwnerAsync(factory, clock);
        var paired = await PairDeviceAsync(factory, ownerSession, "AA:BB:CC:DD:EE:05", "PC-05");

        var deliveredIds = new ConcurrentQueue<Guid>();
        var executedSet = new ConcurrentDictionary<Guid, byte>();
        var firstDeliveryReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var deliveries = 0;

        await using var clientHub = BuildClientHubConnection(factory, $"Device {paired.DeviceId:D}:{paired.DeviceSecret}");
        clientHub.On<LockCommand>(nameof(IClientCallbacks.Lock), async cmd =>
        {
            deliveredIds.Enqueue(cmd.CommandId);
            // Idempotent client: executes side effect only once per CommandId.
            executedSet.TryAdd(cmd.CommandId, 0);

            var count = Interlocked.Increment(ref deliveries);
            if (count == 1)
            {
                // Drop first ack to force server retry.
                firstDeliveryReceived.TrySetResult();
                return;
            }

            await clientHub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true, null));
        });
        await clientHub.StartAsync();
        var registry = factory.Services.GetRequiredService<ConnectionRegistry>();
        await WaitForPredicateAsync(() => registry.IsConnected(paired.DeviceId));

        var commandId = Guid.CreateVersion7();
        var postTask = ownerSession.PostJsonAsync(
            $"/api/devices/{paired.DeviceId:D}/commands/lock",
            new DeviceCommandRequest(commandId));

        await firstDeliveryReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        clock.Advance(CommandDispatcher.AckTimeout);

        var response = await postTask.WaitAsync(TimeSpan.FromSeconds(5));
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = (await response.Content.ReadFromJsonAsync<DeviceCommandDeliveryResult>())!;
        body.CommandId.Should().Be(commandId);
        body.Status.Should().Be(CommandStatus.Acked);
        body.Attempts.Should().Be(2);
        body.WasIdempotentReplay.Should().BeFalse();

        deliveredIds.Should().Equal(commandId, commandId);
        executedSet.Should().ContainSingle(kvp => kvp.Key == commandId);

        // Server-side idempotent replay with the same commandId must NOT re-send to client.
        var replayRes = await ownerSession.PostJsonAsync(
            $"/api/devices/{paired.DeviceId:D}/commands/lock",
            new DeviceCommandRequest(commandId));
        replayRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var replayBody = (await replayRes.Content.ReadFromJsonAsync<DeviceCommandDeliveryResult>())!;
        replayBody.WasIdempotentReplay.Should().BeTrue();
        replayBody.Status.Should().Be(CommandStatus.Acked);
        deliveries.Should().Be(2);
    }

    [Fact]
    public async Task OfflineCommandsFlushOnReconnectAndExpireOldMessages()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 22, 25, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(clock);
        using var ownerSession = await SetupVerifiedOwnerAsync(factory, clock);
        var paired = await PairDeviceAsync(factory, ownerSession, "AA:BB:CC:DD:EE:06", "PC-06");

        // Send Lock and Message while PC is offline -> both return 202 Accepted (Pending).
        var lockCommandId = Guid.CreateVersion7();
        var messageCommandId = Guid.CreateVersion7();

        var lockRes = await ownerSession.PostJsonAsync(
            $"/api/devices/{paired.DeviceId:D}/commands/lock",
            new DeviceCommandRequest(lockCommandId));
        lockRes.StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await lockRes.Content.ReadFromJsonAsync<DeviceCommandDeliveryResult>())!.Status.Should().Be(CommandStatus.Pending);

        var msgRes = await ownerSession.PostJsonAsync(
            $"/api/devices/{paired.DeviceId:D}/commands/message",
            new DeviceMessageCommandRequest("Pesan lama", messageCommandId));
        msgRes.StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await msgRes.Content.ReadFromJsonAsync<DeviceCommandDeliveryResult>())!.Status.Should().Be(CommandStatus.Pending);

        // Advance 6 minutes (> 5m Message expiry, < 24h Lock expiry).
        clock.Advance(TimeSpan.FromMinutes(6));

        var receivedLock = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        var receivedMessage = false;

        await using var clientHub = BuildClientHubConnection(factory, $"Device {paired.DeviceId:D}:{paired.DeviceSecret}");
        clientHub.On<LockCommand>(nameof(IClientCallbacks.Lock), async cmd =>
        {
            receivedLock.TrySetResult(cmd.CommandId);
            await clientHub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true, null));
        });
        clientHub.On<Message>(nameof(IClientCallbacks.Message), _ =>
        {
            receivedMessage = true;
            return Task.CompletedTask;
        });

        await clientHub.StartAsync();
        await clientHub.InvokeAsync(
            nameof(IClientHub.Hello),
            new Hello(paired.DeviceId, "1.0.0", "PC-06", "AA:BB:CC:DD:EE:06"));

        var deliveredLockId = await receivedLock.Task.WaitAsync(TimeSpan.FromSeconds(5));
        deliveredLockId.Should().Be(lockCommandId);
        receivedMessage.Should().BeFalse();

        // Wait until DB reflects both Acked (Lock) and Expired (Message).
        var deadline = Stopwatch.StartNew();
        List<DeviceCommandDeliveryResult> history = [];
        while (deadline.Elapsed < TimeSpan.FromSeconds(5))
        {
            var historyRes = await ownerSession.Client.GetAsync($"/api/devices/{paired.DeviceId:D}/commands");
            history = (await historyRes.Content.ReadFromJsonAsync<List<DeviceCommandDeliveryResult>>())!;
            if (history.Any(c => c.CommandId == lockCommandId && c.Status == CommandStatus.Acked)
                && history.Any(c => c.CommandId == messageCommandId && c.Status == CommandStatus.Expired))
            {
                break;
            }

            await Task.Delay(25);
        }

        history.Should().Contain(c => c.CommandId == lockCommandId && c.Status == CommandStatus.Acked);
        history.Should().Contain(c => c.CommandId == messageCommandId && c.Status == CommandStatus.Expired);
    }

    [Fact]
    public async Task RestCommandsEnforceAuthCsrfValidationNotFoundAndCommandIdConflict()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 22, 30, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(clock);
        using var ownerSession = await SetupVerifiedOwnerAsync(factory, clock);
        var deviceA = await PairDeviceAsync(factory, ownerSession, "AA:BB:CC:DD:EE:07", "PC-07");
        var deviceB = await PairDeviceAsync(factory, ownerSession, "AA:BB:CC:DD:EE:08", "PC-08");

        // 1. Unauthenticated -> 401.
        using var anonClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });
        (await anonClient.PostAsJsonAsync($"/api/devices/{deviceA.DeviceId:D}/commands/lock", new { }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 2. Missing CSRF -> 400.
        var noCsrf = await ownerSession.Client.PostAsJsonAsync($"/api/devices/{deviceA.DeviceId:D}/commands/lock", new { });
        noCsrf.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 3. Unknown device -> 404.
        (await ownerSession.PostJsonAsync($"/api/devices/{Guid.CreateVersion7():D}/commands/lock", new { }))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ownerSession.Client.GetAsync($"/api/devices/{Guid.CreateVersion7():D}/commands"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 4. Out-of-range DelaySeconds (-1 and 3601) -> 400.
        (await ownerSession.PostJsonAsync($"/api/devices/{deviceA.DeviceId:D}/commands/restart", new DevicePowerCommandRequest(-1)))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await ownerSession.PostJsonAsync($"/api/devices/{deviceA.DeviceId:D}/commands/shutdown", new DevicePowerCommandRequest(3601)))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 5. Blank message text -> 400.
        (await ownerSession.PostJsonAsync($"/api/devices/{deviceA.DeviceId:D}/commands/message", new DeviceMessageCommandRequest("   ")))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 6. Empty GUID CommandId -> 400.
        (await ownerSession.PostJsonAsync($"/api/devices/{deviceA.DeviceId:D}/commands/lock", new DeviceCommandRequest(Guid.Empty)))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 7. Reusing CommandId across two different devices -> 409 Conflict.
        var sharedCmdId = Guid.CreateVersion7();
        (await ownerSession.PostJsonAsync($"/api/devices/{deviceA.DeviceId:D}/commands/lock", new DeviceCommandRequest(sharedCmdId)))
            .StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await ownerSession.PostJsonAsync($"/api/devices/{deviceB.DeviceId:D}/commands/lock", new DeviceCommandRequest(sharedCmdId)))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 8. Malformed JSON -> 400; non-JSON body with content -> 415; empty body for restart/shutdown -> 202 with default 10s.
        using (var badJsonReq = new HttpRequestMessage(HttpMethod.Post, $"/api/devices/{deviceA.DeviceId:D}/commands/lock")
        {
            Content = new StringContent("{not-json", System.Text.Encoding.UTF8, "application/json"),
        })
        {
            badJsonReq.Headers.Add(AuthConstants.AntiforgeryHeaderName, ownerSession.CsrfToken);
            (await ownerSession.Client.SendAsync(badJsonReq)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        using (var textReq = new HttpRequestMessage(HttpMethod.Post, $"/api/devices/{deviceA.DeviceId:D}/commands/restart")
        {
            Content = new StringContent("delay=10", System.Text.Encoding.UTF8, "text/plain"),
        })
        {
            textReq.Headers.Add(AuthConstants.AntiforgeryHeaderName, ownerSession.CsrfToken);
            (await ownerSession.Client.SendAsync(textReq)).StatusCode.Should().Be(HttpStatusCode.UnsupportedMediaType);
        }

        (await ownerSession.PostEmptyAsync($"/api/devices/{deviceA.DeviceId:D}/commands/restart"))
            .StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await ownerSession.PostEmptyAsync($"/api/devices/{deviceA.DeviceId:D}/commands/shutdown"))
            .StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await ownerSession.PostEmptyAsync($"/api/devices/{deviceA.DeviceId:D}/commands/unlock"))
            .StatusCode.Should().Be(HttpStatusCode.Accepted);
    }

    private WebApplicationFactory<Program> CreateFactory(FakeTimeProvider clock)
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(Environments.Production);
            builder.UseSetting("Database:Provider", DatabaseOptions.SqliteProvider);
            builder.UseSetting("Database:ConnectionString", connectionString);
            builder.UseSetting("Server:CafeName", "Cakra SignalR Test");
            builder.UseSetting("Server:ConfigureKestrelEndpoints", "false");
            builder.UseSetting("Server:EnableHttpsRedirection", "false");
            builder.UseSetting("Server:EnableFileLogging", "false");
            builder.UseSetting("Server:UseEphemeralDataProtectionKeys", "true");
            builder.UseSetting("Server:AutoMigrate", "true");
            builder.UseSetting("Server:SeedDefaultData", "true");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(clock);
            });
        });
    }

    private static HubConnection BuildClientHubConnection(
        WebApplicationFactory<Program> factory,
        string? authorizationHeader)
    {
        return BuildHubConnection(
            factory,
            ProtocolConstants.HubRoute,
            authorizationHeader is null
                ? []
                : new Dictionary<string, string> { ["Authorization"] = authorizationHeader });
    }

    private static HubConnection BuildDashboardHubConnection(
        WebApplicationFactory<Program> factory,
        string? cookieHeader)
    {
        return BuildHubConnection(
            factory,
            DeviceConstants.DashboardHubRoute,
            string.IsNullOrEmpty(cookieHeader)
                ? []
                : new Dictionary<string, string> { ["Cookie"] = cookieHeader });
    }

    private static HubConnection BuildHubConnection(
        WebApplicationFactory<Program> factory,
        string route,
        IDictionary<string, string> headers)
    {
        return new HubConnectionBuilder()
            .WithUrl(new Uri($"https://localhost{route}"), options =>
            {
                options.Transports = HttpTransportType.WebSockets;
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                foreach (var kvp in headers)
                {
                    options.Headers[kvp.Key] = kvp.Value;
                }

                options.WebSocketFactory = async (context, cancellationToken) =>
                {
                    var wsClient = factory.Server.CreateWebSocketClient();
                    wsClient.ConfigureRequest = req =>
                    {
                        foreach (var kvp in headers)
                        {
                            req.Headers.Append(kvp.Key, kvp.Value);
                        }
                    };

                    return await wsClient.ConnectAsync(context.Uri, cancellationToken);
                };
            })
            .Build();
    }

    private static async Task<AuthenticatedSession> SetupVerifiedOwnerAsync(
        WebApplicationFactory<Program> factory,
        FakeTimeProvider clock)
    {
        var session = new AuthenticatedSession(factory);
        await session.RefreshCsrfAsync();

        var setupRes = await session.PostJsonAsync("/api/setup/owner", new SetupOwnerRequest("owner", "Owner!1234"));
        setupRes.StatusCode.Should().Be(HttpStatusCode.Created);

        await session.RefreshCsrfAsync();
        var twoFaRes = await session.PostJsonAsync("/api/auth/2fa/setup", new { });
        twoFaRes.StatusCode.Should().Be(HttpStatusCode.OK);
        using var twoFaDoc = JsonDocument.Parse(await twoFaRes.Content.ReadAsStringAsync());
        var secret = twoFaDoc.RootElement.GetProperty("manualSecret").GetString()!;

        var totp = new TotpService();
        var code = totp.ComputeCodeBase32(secret, clock.GetUtcNow());
        var verifyRes = await session.PostJsonAsync("/api/auth/2fa/verify", new TwoFactorVerifyRequest(code));
        verifyRes.StatusCode.Should().Be(HttpStatusCode.OK);
        await session.RefreshCsrfAsync();
        return session;
    }

    private static async Task<AuthenticatedSession> CreateAndLoginOperatorAsync(
        WebApplicationFactory<Program> factory,
        AuthenticatedSession ownerSession,
        string username,
        string password)
    {
        var createRes = await ownerSession.PostJsonAsync(
            "/api/users",
            new CreateUserRequest(username, password, UserRole.Operator));
        createRes.StatusCode.Should().Be(HttpStatusCode.Created);

        var opSession = new AuthenticatedSession(factory);
        await opSession.RefreshCsrfAsync();
        var loginRes = await opSession.PostJsonAsync("/api/auth/login", new AuthLoginRequest(username, password));
        loginRes.StatusCode.Should().Be(HttpStatusCode.OK);
        await opSession.RefreshCsrfAsync();
        return opSession;
    }

    private static async Task<PairDeviceResponse> PairDeviceAsync(
        WebApplicationFactory<Program> factory,
        AuthenticatedSession ownerSession,
        string mac,
        string hostname)
    {
        var tokenRes = await ownerSession.PostJsonAsync(
            "/api/pairing-tokens",
            new CreatePairingTokenRequest(MaxUses: 1, ExpiresInHours: 24, Label: hostname));
        tokenRes.StatusCode.Should().Be(HttpStatusCode.Created);
        using var doc = JsonDocument.Parse(await tokenRes.Content.ReadAsStringAsync());
        var plaintext = doc.RootElement.GetProperty("plaintextToken").GetString()!;

        using var anonClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });
        var pairRes = await anonClient.PostAsJsonAsync(
            "/api/devices/pair",
            new PairDeviceRequest(plaintext, mac, hostname, "1.0.0", $"fp-{hostname}"));
        pairRes.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await pairRes.Content.ReadFromJsonAsync<PairDeviceResponse>())!;
    }

    private static async Task WaitForConditionAsync(Func<bool> predicate, SemaphoreSlim signal)
    {
        var sw = Stopwatch.StartNew();
        while (!predicate())
        {
            var remaining = TimeSpan.FromSeconds(5) - sw.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }

            await signal.WaitAsync(remaining);
        }

        predicate().Should().BeTrue("expected realtime event to arrive before timeout");
    }

    private static async Task WaitForPredicateAsync(Func<bool> predicate)
    {
        var sw = Stopwatch.StartNew();
        while (!predicate() && sw.Elapsed < TimeSpan.FromSeconds(5))
        {
            await Task.Delay(10);
        }

        predicate().Should().BeTrue("expected server-side state transition before timeout");
    }

    private sealed class AuthenticatedSession : IDisposable
    {
        private static readonly Uri BaseUri = new("https://localhost");
        private readonly CookieTrackingHandler cookieHandler;
        private string csrfToken = string.Empty;

        public AuthenticatedSession(WebApplicationFactory<Program> factory)
        {
            cookieHandler = new CookieTrackingHandler(factory.Server.CreateHandler());
            Client = new HttpClient(cookieHandler) { BaseAddress = BaseUri };
        }

        public HttpClient Client { get; }

        public string CsrfToken => csrfToken;

        public string GetCookieHeader() => cookieHandler.Cookies.GetCookieHeader(BaseUri);

        public async Task RefreshCsrfAsync()
        {
            var res = await Client.GetAsync("/api/auth/antiforgery");
            res.StatusCode.Should().Be(HttpStatusCode.OK);
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            csrfToken = doc.RootElement.GetProperty("token").GetString()!;
        }

        public Task<HttpResponseMessage> PostJsonAsync<T>(string url, T payload)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(payload) };
            req.Headers.Add(AuthConstants.AntiforgeryHeaderName, csrfToken);
            return Client.SendAsync(req);
        }

        public Task<HttpResponseMessage> PostEmptyAsync(string url)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, url);
            req.Headers.Add(AuthConstants.AntiforgeryHeaderName, csrfToken);
            return Client.SendAsync(req);
        }

        public void Dispose()
        {
            Client.Dispose();
            cookieHandler.Dispose();
        }
    }

    private sealed class CookieTrackingHandler : DelegatingHandler
    {
        public CookieTrackingHandler(HttpMessageHandler innerHandler)
            : base(innerHandler)
        {
        }

        public CookieContainer Cookies { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.RequestUri is not null)
            {
                var header = Cookies.GetCookieHeader(request.RequestUri);
                if (!string.IsNullOrEmpty(header))
                {
                    request.Headers.Remove("Cookie");
                    request.Headers.TryAddWithoutValidation("Cookie", header);
                }
            }

            var response = await base.SendAsync(request, cancellationToken);
            if (request.RequestUri is not null && response.Headers.TryGetValues("Set-Cookie", out var setCookies))
            {
                foreach (var cookie in setCookies)
                {
                    Cookies.SetCookies(request.RequestUri, cookie);
                }
            }

            return response;
        }
    }
}
