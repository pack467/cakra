using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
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
using Server.Api.Modules.Members;
using Server.Api.Modules.Sessions;
using Server.Core.Sessions;
using Server.Data;
using Server.Data.Seeding;
using Server.Pricing;
using Shared;
using Shared.Protocol;
using AuthLoginRequest = Server.Api.Modules.Auth.LoginRequest;
using ClientLoginRequest = Shared.Protocol.LoginRequest;
using LockCommand = Shared.Protocol.Lock;

namespace Server.Api.Tests;

public sealed class SessionsBillingIntegrationTests : IAsyncLifetime
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    private readonly string tempDir;
    private readonly string dbPath;
    private readonly string connectionString;

    public SessionsBillingIntegrationTests()
    {
        tempDir = Path.Combine(Path.GetTempPath(), "cakra-sessions-tests", Guid.NewGuid().ToString("N"));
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
    public async Task PrepaidSessionWarnsAtTenAndOneMinuteResetsOnExtendAndExpiresOnTime()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 3, 0, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(clock);
        using var owner = await SetupVerifiedOwnerAsync(factory, clock);
        var pc = await PairDeviceAsync(factory, owner, "AA:BB:CC:DD:11:01", "PC-PREPAID");

        var receivedStarts = new ConcurrentQueue<SessionStart>();
        var receivedExtends = new ConcurrentQueue<SessionExtended>();
        var receivedMessages = new ConcurrentQueue<Message>();
        var receivedEnds = new ConcurrentQueue<SessionEnd>();
        var receivedLocks = new ConcurrentQueue<LockCommand>();

        await using var hub = BuildClientHubConnection(factory, pc.AuthHeader);
        hub.On<SessionStart>(nameof(IClientCallbacks.SessionStart), async cmd =>
        {
            receivedStarts.Enqueue(cmd);
            await hub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true));
        });
        hub.On<SessionExtended>(nameof(IClientCallbacks.SessionExtended), async cmd =>
        {
            receivedExtends.Enqueue(cmd);
            await hub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true));
        });
        hub.On<Message>(nameof(IClientCallbacks.Message), async cmd =>
        {
            receivedMessages.Enqueue(cmd);
            await hub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true));
        });
        hub.On<SessionEnd>(nameof(IClientCallbacks.SessionEnd), async cmd =>
        {
            receivedEnds.Enqueue(cmd);
            await hub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true));
        });
        hub.On<LockCommand>(nameof(IClientCallbacks.Lock), async cmd =>
        {
            receivedLocks.Enqueue(cmd);
            await hub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true));
        });

        await hub.StartAsync();
        await hub.InvokeAsync(nameof(IClientHub.Hello), new Hello(pc.DeviceId, "1.0.0", "PC-PREPAID", "AA:BB:CC:DD:11:01"));

        // Start Prepaid Rp 5.000 on Regular (Rp 5.000/h = 60 minutes).
        var startRes = await owner.PostJsonAsync(
            "/api/sessions/start",
            new StartSessionRequest(pc.DeviceId, SessionType.PrepaidGuest, PrepaidAmount: Money.FromRupiah(5_000)));
        startRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var session = (await startRes.Content.ReadFromJsonAsync<SessionDto>(WebJson))!;
        session.RemainingSeconds.Should().Be(3600);
        receivedStarts.Should().ContainSingle(s => s.Session.SessionId == session.Id && s.Session.RemainingSeconds == 3600);

        var ticker = factory.Services.GetRequiredService<SessionTicker>();

        // Advance 50 min -> 10 min left -> 10-minute warning sent once!
        clock.Advance(TimeSpan.FromMinutes(50));
        var tick10 = await ticker.TickOnceAsync();
        tick10.WarningsSent.Should().Be(1);
        receivedMessages.Should().ContainSingle(m => m.Text.Contains("10 menit", StringComparison.OrdinalIgnoreCase));

        // Second tick at 9m30s left -> no duplicate 10m warning.
        clock.Advance(TimeSpan.FromSeconds(30));
        (await ticker.TickOnceAsync()).WarningsSent.Should().Be(0);

        // Extend by +Rp 2.500 (+30 min) -> warning flags reset & client receives SessionExtended!
        var extendRes = await owner.PostJsonAsync(
            $"/api/sessions/{session.Id:D}/extend",
            new ExtendSessionRequest(AdditionalAmount: Money.FromRupiah(2_500)));
        extendRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var extended = (await extendRes.Content.ReadFromJsonAsync<SessionDto>(WebJson))!;
        extended.PrepaidCredit.Should().Be(Money.FromRupiah(7_500));
        extended.RemainingSeconds.Should().Be(2370);
        receivedExtends.Should().ContainSingle();

        // Advance 29m30s (total 80m -> 10m left again) -> 10m warning fires again!
        clock.Advance(TimeSpan.FromMinutes(29) + TimeSpan.FromSeconds(30));
        (await ticker.TickOnceAsync()).WarningsSent.Should().Be(1);
        receivedMessages.Count.Should().Be(2);

        // Advance 9 min (1 min left) -> 1m warning fires!
        clock.Advance(TimeSpan.FromMinutes(9));
        (await ticker.TickOnceAsync()).WarningsSent.Should().Be(1);
        receivedMessages.Should().ContainSingle(m => m.Text.Contains("1 menit", StringComparison.OrdinalIgnoreCase));

        // Advance 1 min (total 90 min) -> expires & auto-closes with Charged == Rp 7.500!
        clock.Advance(TimeSpan.FromMinutes(1));
        var tickExpire = await ticker.TickOnceAsync();
        tickExpire.ExpiredClosed.Should().Be(1);

        var getRes = await owner.Client.GetAsync($"/api/sessions/{session.Id:D}");
        getRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var closed = (await getRes.Content.ReadFromJsonAsync<SessionDto>(WebJson))!;
        closed.Status.Should().Be(SessionStatus.Closed);
        closed.EndReason.Should().Be(SessionEndReason.Expired);
        closed.Charged.Should().Be(Money.FromRupiah(7_500));
        receivedEnds.Should().ContainSingle(e => e.SessionId == session.Id);
        receivedLocks.Should().NotBeEmpty();
    }

    [Fact]
    public async Task ClientClockSkewDoesNotAffectPostpaidBillingAndClientLogoutOnPostpaidIsBlocked()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 4, 0, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(clock);
        using var owner = await SetupVerifiedOwnerAsync(factory, clock);
        var pc = await PairDeviceAsync(factory, owner, "AA:BB:CC:DD:11:02", "PC-POSTPAID");

        await using var hub = BuildClientHubConnection(factory, pc.AuthHeader);
        RegisterAutoAckHandlers(hub);
        await hub.StartAsync();

        var startRes = await owner.PostJsonAsync(
            "/api/sessions/start",
            new StartSessionRequest(pc.DeviceId, SessionType.PostpaidGuest));
        startRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var session = (await startRes.Content.ReadFromJsonAsync<SessionDto>(WebJson))!;
        session.RemainingSeconds.Should().BeNull();

        // Client claims arbitrary huge uptime / skewed clock; server uses ONLY server TimeProvider (+30 min).
        clock.Advance(TimeSpan.FromMinutes(30));
        var reply = await hub.InvokeAsync<HeartbeatReply>(
            nameof(IClientHub.Heartbeat),
            new Heartbeat(pc.DeviceId, ClientSessionState.Active, 999_999_999));
        reply.ServerTimeUtc.Should().Be(clock.GetUtcNow());
        reply.Session!.RemainingSeconds.Should().BeNull();

        // Postpaid guest cannot self-logout from client; cashier must close & collect payment.
        var selfLogout = () => hub.InvokeAsync(nameof(IClientHub.LogoutRequest), new LogoutRequest());
        await selfLogout.Should().ThrowAsync<HubException>()
            .WithMessage("*kasir*");

        // Operator closes session -> exact 30 min at Rp 5.000/h = Rp 2.500, PostpaidStatus = PendingPayment.
        var endRes = await owner.PostJsonAsync($"/api/sessions/{session.Id:D}/end", new EndSessionRequest(SessionEndReason.OperatorClosed));
        endRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var closed = (await endRes.Content.ReadFromJsonAsync<SessionDto>(WebJson))!;
        closed.Status.Should().Be(SessionStatus.Closed);
        closed.Charged.Should().Be(Money.FromRupiah(2_500));
        closed.PostpaidStatus.Should().Be(PostpaidBillingStatus.PendingPayment);
    }

    [Fact]
    public async Task PowerLossRecoveryResumesWithinThreeMinutesUnbilledAndClosesAtLastSeenAfterTenMinutes()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 5, 0, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(clock);
        using var owner = await SetupVerifiedOwnerAsync(factory, clock);
        var pcRecover = await PairDeviceAsync(factory, owner, "AA:BB:CC:DD:11:03", "PC-RECOVER");
        var pcTimeout = await PairDeviceAsync(factory, owner, "AA:BB:CC:DD:11:04", "PC-TIMEOUT");

        await using var hubRecover = BuildClientHubConnection(factory, pcRecover.AuthHeader);
        var recoverStarts = new ConcurrentQueue<SessionStart>();
        hubRecover.On<SessionStart>(nameof(IClientCallbacks.SessionStart), async cmd =>
        {
            recoverStarts.Enqueue(cmd);
            await hubRecover.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true));
        });
        hubRecover.On<SessionEnd>(nameof(IClientCallbacks.SessionEnd), cmd => hubRecover.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true)));
        hubRecover.On<LockCommand>(nameof(IClientCallbacks.Lock), cmd => hubRecover.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true)));
        await hubRecover.StartAsync();

        var sRecover = (await (await owner.PostJsonAsync("/api/sessions/start", new StartSessionRequest(pcRecover.DeviceId, SessionType.PostpaidGuest)))
            .Content.ReadFromJsonAsync<SessionDto>(WebJson))!;
        var sTimeout = (await (await owner.PostJsonAsync("/api/sessions/start", new StartSessionRequest(pcTimeout.DeviceId, SessionType.PostpaidGuest)))
            .Content.ReadFromJsonAsync<SessionDto>(WebJson))!;

        // Both run 30 minutes and record last_seen_at = T0 + 30m.
        clock.Advance(TimeSpan.FromMinutes(30));
        var lastSeenBeforeOutage = clock.GetUtcNow();
        await hubRecover.InvokeAsync<HeartbeatReply>(nameof(IClientHub.Heartbeat), new Heartbeat(pcRecover.DeviceId, ClientSessionState.Active, 1800_000));
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var hb = scope.ServiceProvider.GetRequiredService<ISessionHeartbeatService>();
            await hb.RecordHeartbeatAsync(pcTimeout.DeviceId, lastSeenBeforeOutage);
        }

        // Simulate power loss -> server restarts -> MarkActiveSessionsRecoveringOnStartupAsync marks both Recovering.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var recovery = scope.ServiceProvider.GetRequiredService<ISessionRecoveryService>();
            var marked = await recovery.MarkActiveSessionsRecoveringOnStartupAsync();
            marked.Should().Be(2);
        }

        // Advance 2 minutes (<= 3 min window): pcRecover reconnects & sends Hello -> resumes with 2-min unbilled RecoveryGap!
        clock.Advance(TimeSpan.FromMinutes(2));
        await hubRecover.InvokeAsync(nameof(IClientHub.Hello), new Hello(pcRecover.DeviceId, "1.0.0", "PC-RECOVER", "AA:BB:CC:DD:11:03"));

        var resumedDto = (await (await owner.Client.GetAsync($"/api/sessions/{sRecover.Id:D}")).Content.ReadFromJsonAsync<SessionDto>(WebJson))!;
        resumedDto.Status.Should().Be(SessionStatus.Active);
        resumedDto.Segments.Should().Contain(seg => seg.Kind == SessionSegmentKind.RecoveryGap && !seg.IsBillable && seg.Charged == Money.Zero);

        // Advance another 8 minutes (total 10 min since outage): pcTimeout NEVER came back -> SessionTicker closes it at lastSeenBeforeOutage!
        clock.Advance(TimeSpan.FromMinutes(8));
        var ticker = factory.Services.GetRequiredService<SessionTicker>();
        var tickResult = await ticker.TickOnceAsync();
        tickResult.PowerLossClosed.Should().Be(1);

        var timeoutClosed = (await (await owner.Client.GetAsync($"/api/sessions/{sTimeout.Id:D}")).Content.ReadFromJsonAsync<SessionDto>(WebJson))!;
        timeoutClosed.Status.Should().Be(SessionStatus.Closed);
        timeoutClosed.EndReason.Should().Be(SessionEndReason.PowerLoss);
        timeoutClosed.EndedAtUtc.Should().Be(lastSeenBeforeOutage);
        timeoutClosed.Charged.Should().Be(Money.FromRupiah(2_500)); // Exactly 30 min, NOT 40 min!

        // pcRecover plays another 22 minutes (total 30 min after recovery + 30 min before = 60 min active, 2 min gap unbilled).
        clock.Advance(TimeSpan.FromMinutes(22));
        var recoverClosed = (await (await owner.PostJsonAsync($"/api/sessions/{sRecover.Id:D}/end", new EndSessionRequest()))
            .Content.ReadFromJsonAsync<SessionDto>(WebJson))!;
        recoverClosed.Charged.Should().Be(Money.FromRupiah(5_000)); // 60 min billed; 2-min outage was Rp 0!
    }

    [Fact]
    public async Task ConcurrentStartSessionOnSameDeviceAllowsOnlyOneWinner()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 6, 0, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(clock);
        using var owner1 = await SetupVerifiedOwnerAsync(factory, clock);
        using var op2 = await CreateAndLoginOperatorAsync(factory, owner1, "oper_race", "Oper!1234");
        var pc = await PairDeviceAsync(factory, owner1, "AA:BB:CC:DD:11:05", "PC-RACE");

        var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reqBody = new StartSessionRequest(pc.DeviceId, SessionType.PrepaidGuest, PrepaidAmount: Money.FromRupiah(5_000));

        var task1 = Task.Run(async () =>
        {
            await startGate.Task;
            return await owner1.PostJsonAsync("/api/sessions/start", reqBody);
        });
        var task2 = Task.Run(async () =>
        {
            await startGate.Task;
            return await op2.PostJsonAsync("/api/sessions/start", reqBody);
        });

        startGate.SetResult();
        var responses = await Task.WhenAll(task1, task2);

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).Should().Be(1);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        var activeCount = await db.Sessions.CountAsync(s => s.DeviceId == pc.DeviceId && s.Status != SessionStatus.Closed);
        activeCount.Should().Be(1);
    }

    [Fact]
    public async Task MoveSessionFromVipToRegularCalculatesTwoSegmentsWithDifferentRates()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 7, 0, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(clock);
        using var owner = await SetupVerifiedOwnerAsync(factory, clock);

        // Create VIP group (DefaultPricingProfile has VIP = Rp 8.000/h, Regular = Rp 5.000/h).
        var vipGroupRes = await owner.PostJsonAsync(
            "/api/device-groups",
            new CreateDeviceGroupRequest("VIP Arena", PcClass.VIP, BillingDataSeeder.DefaultPricingProfileId, null));
        vipGroupRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var vipGroup = (await vipGroupRes.Content.ReadFromJsonAsync<DeviceGroupResponse>(WebJson))!;

        var vipPc = await PairDeviceAsync(factory, owner, "AA:BB:CC:DD:11:06", "PC-VIP-1", vipGroup.Id);
        var regPc = await PairDeviceAsync(factory, owner, "AA:BB:CC:DD:11:07", "PC-REG-1");

        var vipEnds = new ConcurrentQueue<SessionEnd>();
        var regStarts = new ConcurrentQueue<SessionStart>();

        await using var vipHub = BuildClientHubConnection(factory, vipPc.AuthHeader);
        vipHub.On<SessionStart>(nameof(IClientCallbacks.SessionStart), cmd => vipHub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true)));
        vipHub.On<SessionEnd>(nameof(IClientCallbacks.SessionEnd), async cmd =>
        {
            vipEnds.Enqueue(cmd);
            await vipHub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true));
        });
        vipHub.On<LockCommand>(nameof(IClientCallbacks.Lock), cmd => vipHub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true)));
        await vipHub.StartAsync();

        await using var regHub = BuildClientHubConnection(factory, regPc.AuthHeader);
        regHub.On<SessionStart>(nameof(IClientCallbacks.SessionStart), async cmd =>
        {
            regStarts.Enqueue(cmd);
            await regHub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true));
        });
        regHub.On<SessionEnd>(nameof(IClientCallbacks.SessionEnd), cmd => regHub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true)));
        regHub.On<LockCommand>(nameof(IClientCallbacks.Lock), cmd => regHub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true)));
        await regHub.StartAsync();

        var started = (await (await owner.PostJsonAsync("/api/sessions/start", new StartSessionRequest(vipPc.DeviceId, SessionType.PostpaidGuest)))
            .Content.ReadFromJsonAsync<SessionDto>(WebJson))!;

        // 30 minutes on VIP = Rp 4.000.
        clock.Advance(TimeSpan.FromMinutes(30));

        var moveRes = await owner.PostJsonAsync($"/api/sessions/{started.Id:D}/move", new MoveSessionRequest(regPc.DeviceId));
        moveRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var moved = (await moveRes.Content.ReadFromJsonAsync<SessionDto>(WebJson))!;
        moved.DeviceId.Should().Be(regPc.DeviceId);
        vipEnds.Should().ContainSingle(e => e.SessionId == started.Id);
        regStarts.Should().ContainSingle(s => s.Session.SessionId == started.Id);

        // 30 minutes on Regular = Rp 2.500.
        clock.Advance(TimeSpan.FromMinutes(30));

        var closed = (await (await owner.PostJsonAsync($"/api/sessions/{started.Id:D}/end", new EndSessionRequest()))
            .Content.ReadFromJsonAsync<SessionDto>(WebJson))!;
        closed.Charged.Should().Be(Money.FromRupiah(6_500));
        closed.Segments.Should().HaveCount(2);
        closed.Segments[0].PcClass.Should().Be(PcClass.VIP);
        closed.Segments[0].Charged.Should().Be(Money.FromRupiah(4_000));
        closed.Segments[1].PcClass.Should().Be(PcClass.Regular);
        closed.Segments[1].Charged.Should().Be(Money.FromRupiah(2_500));
    }

    [Fact]
    public async Task ConsolePcWithoutTariffIsRejectedOnStartAndMoveButEndSessionStillClosesSafelyWithAuditAndAlert()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 8, 0, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(clock);
        using var owner = await SetupVerifiedOwnerAsync(factory, clock);

        var consoleGroupRes = await owner.PostJsonAsync(
            "/api/device-groups",
            new CreateDeviceGroupRequest("Console Room", PcClass.Console, BillingDataSeeder.DefaultPricingProfileId, null));
        consoleGroupRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var consoleGroup = (await consoleGroupRes.Content.ReadFromJsonAsync<DeviceGroupResponse>(WebJson))!;

        var consolePc = await PairDeviceAsync(factory, owner, "AA:BB:CC:DD:11:08", "PS5-01", consoleGroup.Id);
        var regularPc = await PairDeviceAsync(factory, owner, "AA:BB:CC:DD:11:09", "PC-REG-2");

        // 1. StartSession on Console PC without tariff -> 422 ProblemDetails.
        var badStart = await owner.PostJsonAsync(
            "/api/sessions/start",
            new StartSessionRequest(consolePc.DeviceId, SessionType.PostpaidGuest));
        badStart.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await badStart.Content.ReadAsStringAsync()).Should().Contain("pricing_rule_missing_for_pc_class");

        // 2. Start on Regular succeeds, then MoveSession to Console PC -> 422 ProblemDetails.
        var validSession = (await (await owner.PostJsonAsync("/api/sessions/start", new StartSessionRequest(regularPc.DeviceId, SessionType.PostpaidGuest)))
            .Content.ReadFromJsonAsync<SessionDto>(WebJson))!;
        var badMove = await owner.PostJsonAsync($"/api/sessions/{validSession.Id:D}/move", new MoveSessionRequest(consolePc.DeviceId));
        badMove.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // 3. Subscribe to DashboardHub AlertRaised, delete Regular rule mid-session, then EndSession -> STILL closes safely!
        var alertTcs = new TaskCompletionSource<AlertRaisedEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var dashboardHub = BuildDashboardHubConnection(factory, owner.GetCookieHeader());
        dashboardHub.On<AlertRaisedEvent>(nameof(IDashboardCallbacks.AlertRaised), evt =>
        {
            if (evt.Kind == "PricingTariffMissing")
            {
                alertTcs.TrySetResult(evt);
            }
        });
        await dashboardHub.StartAsync();

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
            var rules = await db.PricingRules.Where(r => r.ProfileId == BillingDataSeeder.DefaultPricingProfileId).ToListAsync();
            db.PricingRules.RemoveRange(rules);
            await db.SaveChangesAsync();
        }

        clock.Advance(TimeSpan.FromMinutes(15));
        var safeEnd = await owner.PostJsonAsync($"/api/sessions/{validSession.Id:D}/end", new EndSessionRequest());
        safeEnd.StatusCode.Should().Be(HttpStatusCode.OK);
        var closed = (await safeEnd.Content.ReadFromJsonAsync<SessionDto>(WebJson))!;
        closed.Status.Should().Be(SessionStatus.Closed);
        closed.PricingAnomalyFlagged.Should().BeTrue();
        closed.Charged.Should().Be(Money.Zero);

        var alert = await alertTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        alert.DeviceId.Should().Be(regularPc.DeviceId);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
            var actions = await db.AuditLogs.AsNoTracking().Select(a => a.Action).ToListAsync();
            actions.Should().Contain("sessions.pricing_anomaly_on_close");
        }
    }

    [Fact]
    public async Task MemberClientHubLoginRateLimitsEnforcesBalanceStartsSessionAndDeductsLedgerOnLogout()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(clock);
        using var owner = await SetupVerifiedOwnerAsync(factory, clock);
        var pc = await PairDeviceAsync(factory, owner, "AA:BB:CC:DD:11:10", "PC-MEMBER-1");

        // Create member via API; confirm PinHash never appears in list response.
        var createMemberRes = await owner.PostJsonAsync(
            "/api/members",
            new CreateMemberRequest("budi99", "2580", "Budi Santoso", "08111111"));
        createMemberRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var member = (await createMemberRes.Content.ReadFromJsonAsync<MemberSummary>(WebJson))!;

        var listRaw = await owner.Client.GetStringAsync("/api/members");
        listRaw.Should().NotContain("pinHash").And.NotContain("2580");

        var sessionStartTcs = new TaskCompletionSource<SessionStart>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sessionEndTcs = new TaskCompletionSource<SessionEnd>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var hub = BuildClientHubConnection(factory, pc.AuthHeader);
        hub.On<SessionStart>(nameof(IClientCallbacks.SessionStart), async cmd =>
        {
            sessionStartTcs.TrySetResult(cmd);
            await hub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true));
        });
        hub.On<SessionEnd>(nameof(IClientCallbacks.SessionEnd), async cmd =>
        {
            sessionEndTcs.TrySetResult(cmd);
            await hub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true));
        });
        hub.On<LockCommand>(nameof(IClientCallbacks.Lock), cmd => hub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true)));
        await hub.StartAsync();

        // 1. Member with Rp 0 balance cannot log in.
        var zeroBalLogin = () => hub.InvokeAsync(nameof(IClientHub.LoginRequest), new ClientLoginRequest("budi99", "2580"));
        await zeroBalLogin.Should().ThrowAsync<HubException>().WithMessage("*Saldo*");

        // 2. Top-up Rp 10.000 to ledger.
        var topUpRes = await owner.PostJsonAsync($"/api/members/{member.Id:D}/topup", new TopUpWalletRequest(Money.FromRupiah(10_000), "initial"));
        topUpRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var balRes = await owner.Client.GetFromJsonAsync<WalletBalanceResponse>($"/api/members/{member.Id:D}/balance", WebJson);
        balRes!.Balance.Should().Be(Money.FromRupiah(10_000));

        // 3. Wrong PIN 5x -> 6th attempt triggers 1-minute rate limit even with right PIN!
        for (var i = 0; i < 5; i++)
        {
            var badPin = () => hub.InvokeAsync(nameof(IClientHub.LoginRequest), new ClientLoginRequest("budi99", "0000"));
            await badPin.Should().ThrowAsync<HubException>().WithMessage("*Username atau PIN salah*");
        }

        var rateLimited = () => hub.InvokeAsync(nameof(IClientHub.LoginRequest), new ClientLoginRequest("budi99", "2580"));
        await rateLimited.Should().ThrowAsync<HubException>().WithMessage("*Terlalu banyak*");

        // 4. Advance 1 minute -> valid LoginRequest succeeds & pushes SessionStart!
        clock.Advance(TimeSpan.FromMinutes(1));
        await hub.InvokeAsync(nameof(IClientHub.LoginRequest), new ClientLoginRequest("budi99", "2580"));

        var startedCmd = await sessionStartTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        startedCmd.Session.MemberName.Should().Be("Budi Santoso");
        startedCmd.Session.BalanceRupiah.Should().Be(10_000);
        startedCmd.Session.RemainingSeconds.Should().Be(7200); // Rp 10.000 @ Rp 5.000/h = 2 hours!

        // 5. Advance 30 minutes -> Heartbeat reports updated remaining time (5400s) & balance (7500).
        clock.Advance(TimeSpan.FromMinutes(30));
        var hbReply = await hub.InvokeAsync<HeartbeatReply>(
            nameof(IClientHub.Heartbeat),
            new Heartbeat(pc.DeviceId, ClientSessionState.Active, 1800_000));
        hbReply.Session!.RemainingSeconds.Should().Be(5400);
        hbReply.Session.BalanceRupiah.Should().Be(7500);
        hbReply.Session.MemberName.Should().Be("Budi Santoso");

        // 6. Client LogoutRequest closes session and deducts exact Rp 2.500 via append-only ledger!
        await hub.InvokeAsync(nameof(IClientHub.LogoutRequest), new LogoutRequest());
        var endCmd = await sessionEndTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        endCmd.SessionId.Should().Be(startedCmd.Session.SessionId);

        var finalBal = await owner.Client.GetFromJsonAsync<WalletBalanceResponse>($"/api/members/{member.Id:D}/balance", WebJson);
        finalBal!.Balance.Should().Be(Money.FromRupiah(7_500));

        var sessionFinal = await owner.Client.GetFromJsonAsync<SessionDto>($"/api/sessions/{startedCmd.Session.SessionId:D}", WebJson);
        sessionFinal!.Status.Should().Be(SessionStatus.Closed);
        sessionFinal.EndReason.Should().Be(SessionEndReason.Logout);
        sessionFinal.Charged.Should().Be(Money.FromRupiah(2_500));
    }

    [Fact]
    public async Task EndpointsEnforceAuthCsrfMoneyValidationPauseResumeAndAuditLog()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(clock);
        using var owner = await SetupVerifiedOwnerAsync(factory, clock);
        using var oper = await CreateAndLoginOperatorAsync(factory, owner, "op_sess", "Oper!1234");
        var pc = await PairDeviceAsync(factory, owner, "AA:BB:CC:DD:11:11", "PC-PAUSE");

        // 1. Anonymous rejected 401.
        using var anon = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        (await anon.GetAsync("/api/sessions")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 2. Operator forbidden (403) from creating member (CanManage), allowed on sessions & topup (CanOperate).
        (await oper.PostJsonAsync("/api/members", new CreateMemberRequest("m_op", "1234", "M")))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 3. Missing CSRF rejected 400.
        var noCsrf = await oper.Client.PostAsJsonAsync("/api/sessions/start", new StartSessionRequest(pc.DeviceId, SessionType.PostpaidGuest));
        noCsrf.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 4. Invalid Money JSON rejected 400 (never coerced to 0).
        using (var badMoneyReq = new HttpRequestMessage(HttpMethod.Post, "/api/sessions/start"))
        {
            badMoneyReq.Headers.Add("X-XSRF-TOKEN", oper.CsrfToken);
            badMoneyReq.Content = new StringContent(
                $$$"""{"deviceId":"{{{pc.DeviceId:D}}}","type":"PrepaidGuest","prepaidAmount":"5000"}""",
                Encoding.UTF8,
                "application/json");
            (await oper.Client.SendAsync(badMoneyReq)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        // 5. Pause & Resume excludes paused duration from billing.
        var started = (await (await oper.PostJsonAsync("/api/sessions/start", new StartSessionRequest(pc.DeviceId, SessionType.PostpaidGuest)))
            .Content.ReadFromJsonAsync<SessionDto>(WebJson))!;

        clock.Advance(TimeSpan.FromMinutes(30)); // 30 min active = Rp 2.500
        var pauseRes = await oper.PostJsonAsync($"/api/sessions/{started.Id:D}/pause", new { });
        pauseRes.StatusCode.Should().Be(HttpStatusCode.OK);
        (await pauseRes.Content.ReadFromJsonAsync<SessionDto>(WebJson))!.Status.Should().Be(SessionStatus.Paused);

        clock.Advance(TimeSpan.FromMinutes(20)); // 20 min paused = Rp 0!
        var resumeRes = await oper.PostJsonAsync($"/api/sessions/{started.Id:D}/resume", new { });
        resumeRes.StatusCode.Should().Be(HttpStatusCode.OK);
        (await resumeRes.Content.ReadFromJsonAsync<SessionDto>(WebJson))!.Status.Should().Be(SessionStatus.Active);

        clock.Advance(TimeSpan.FromMinutes(30)); // 30 min active = Rp 2.500
        var endRes = await oper.PostJsonAsync($"/api/sessions/{started.Id:D}/end", new EndSessionRequest());
        endRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var closed = (await endRes.Content.ReadFromJsonAsync<SessionDto>(WebJson))!;
        closed.Charged.Should().Be(Money.FromRupiah(5_000));
        closed.Segments.Should().ContainSingle(s => s.Kind == SessionSegmentKind.Paused && !s.IsBillable && s.Charged == Money.Zero);

        // ListSessions filter works.
        var listActive = await oper.Client.GetFromJsonAsync<IReadOnlyList<SessionDto>>("/api/sessions?activeOnly=true", WebJson);
        listActive.Should().BeEmpty();
        var listAll = await oper.Client.GetFromJsonAsync<IReadOnlyList<SessionDto>>($"/api/sessions?deviceId={pc.DeviceId:D}", WebJson);
        listAll.Should().ContainSingle(s => s.Id == started.Id);

        // Audit logs recorded.
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        var actions = await db.AuditLogs.AsNoTracking().Select(a => a.Action).ToListAsync();
        actions.Should().Contain(["sessions.started", "sessions.paused", "sessions.resumed", "sessions.ended"]);
    }

    private WebApplicationFactory<Program> CreateFactory(FakeTimeProvider clock) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(Environments.Production);
            builder.UseSetting("Database:Provider", DatabaseOptions.SqliteProvider);
            builder.UseSetting("Database:ConnectionString", connectionString);
            builder.UseSetting("Server:CafeName", "Cakra Sessions Test");
            builder.UseSetting("Server:ConfigureKestrelEndpoints", "false");
            builder.UseSetting("Server:EnableHttpsRedirection", "false");
            builder.UseSetting("Server:EnableFileLogging", "false");
            builder.UseSetting("Server:UseEphemeralDataProtectionKeys", "true");
            builder.UseSetting("Server:AutoMigrate", "true");
            builder.UseSetting("Server:SeedDefaultData", "true");
            builder.UseSetting("Server:RecoveryWindowMinutes", "3");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(clock);

                // Remove background PeriodicTimer loops so large FakeTimeProvider jumps (30-50 min) do not abort
                // mock hubs via DeviceWatchdog or race with deterministic SessionTicker.TickOnceAsync() calls.
                var backgroundTimers = services
                    .Where(d => d.ServiceType == typeof(IHostedService)
                        && (d.ImplementationFactory?.Method.DeclaringType?.FullName?.Contains(nameof(DevicesModule), StringComparison.Ordinal) == true
                            || d.ImplementationFactory?.Method.DeclaringType?.FullName?.Contains(nameof(SessionsModule), StringComparison.Ordinal) == true))
                    .ToList();
                foreach (var descriptor in backgroundTimers)
                {
                    services.Remove(descriptor);
                }
            });
        });

    private static void RegisterAutoAckHandlers(HubConnection hub)
    {
        hub.On<SessionStart>(nameof(IClientCallbacks.SessionStart), cmd => hub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true)));
        hub.On<SessionExtended>(nameof(IClientCallbacks.SessionExtended), cmd => hub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true)));
        hub.On<SessionEnd>(nameof(IClientCallbacks.SessionEnd), cmd => hub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true)));
        hub.On<LockCommand>(nameof(IClientCallbacks.Lock), cmd => hub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true)));
        hub.On<Message>(nameof(IClientCallbacks.Message), cmd => hub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true)));
    }

    private static HubConnection BuildClientHubConnection(WebApplicationFactory<Program> factory, string authHeader) =>
        new HubConnectionBuilder()
            .WithUrl(new Uri($"https://localhost{ProtocolConstants.HubRoute}"), options =>
            {
                options.Transports = HttpTransportType.WebSockets;
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.Headers["Authorization"] = authHeader;
                options.WebSocketFactory = async (context, cancellationToken) =>
                {
                    var ws = factory.Server.CreateWebSocketClient();
                    ws.ConfigureRequest = req => req.Headers.Append("Authorization", authHeader);
                    return await ws.ConnectAsync(context.Uri, cancellationToken);
                };
            })
            .Build();

    private static HubConnection BuildDashboardHubConnection(WebApplicationFactory<Program> factory, string cookieHeader) =>
        new HubConnectionBuilder()
            .WithUrl(new Uri($"https://localhost{DeviceConstants.DashboardHubRoute}"), options =>
            {
                options.Transports = HttpTransportType.WebSockets;
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.Headers["Cookie"] = cookieHeader;
                options.WebSocketFactory = async (context, cancellationToken) =>
                {
                    var ws = factory.Server.CreateWebSocketClient();
                    ws.ConfigureRequest = req => req.Headers.Append("Cookie", cookieHeader);
                    return await ws.ConnectAsync(context.Uri, cancellationToken);
                };
            })
            .Build();

    private static async Task<AuthSession> SetupVerifiedOwnerAsync(WebApplicationFactory<Program> factory, FakeTimeProvider clock)
    {
        var session = new AuthSession(factory);
        await session.RefreshCsrfAsync();
        (await session.PostJsonAsync("/api/setup/owner", new SetupOwnerRequest("owner", "Owner!1234")))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        await session.RefreshCsrfAsync();
        var setup2fa = await session.PostJsonAsync("/api/auth/2fa/setup", new { });
        setup2fa.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = JsonDocument.Parse(await setup2fa.Content.ReadAsStringAsync());
        var secret = doc.RootElement.GetProperty("manualSecret").GetString()!;
        var totp = new TotpService().ComputeCodeBase32(secret, clock.GetUtcNow());
        (await session.PostJsonAsync("/api/auth/2fa/verify", new TwoFactorVerifyRequest(totp)))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        await session.RefreshCsrfAsync();
        return session;
    }

    private static async Task<AuthSession> CreateAndLoginOperatorAsync(
        WebApplicationFactory<Program> factory,
        AuthSession owner,
        string username,
        string password)
    {
        (await owner.PostJsonAsync("/api/users", new CreateUserRequest(username, password, UserRole.Operator)))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        var op = new AuthSession(factory);
        await op.RefreshCsrfAsync();
        (await op.PostJsonAsync("/api/auth/login", new AuthLoginRequest(username, password)))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        await op.RefreshCsrfAsync();
        return op;
    }

    private static async Task<PairedDevice> PairDeviceAsync(
        WebApplicationFactory<Program> factory,
        AuthSession owner,
        string mac,
        string hostname,
        Guid? groupId = null)
    {
        var tokenRes = await owner.PostJsonAsync(
            "/api/pairing-tokens",
            new CreatePairingTokenRequest(MaxUses: 1, ExpiresInHours: 24, Label: hostname, DefaultGroupId: groupId));
        tokenRes.StatusCode.Should().Be(HttpStatusCode.Created);
        using var doc = JsonDocument.Parse(await tokenRes.Content.ReadAsStringAsync());
        var token = doc.RootElement.GetProperty("plaintextToken").GetString()!;

        using var anon = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        var pairRes = await anon.PostAsJsonAsync(
            "/api/devices/pair",
            new PairDeviceRequest(token, mac, hostname, "1.0.0", $"FP-{hostname}"));
        pairRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var pair = (await pairRes.Content.ReadFromJsonAsync<PairDeviceResponse>(WebJson))!;
        return new PairedDevice(pair.DeviceId, pair.DeviceSecret);
    }

    private sealed record PairedDevice(Guid DeviceId, string DeviceSecret)
    {
        public string AuthHeader => $"Device {DeviceId:D}:{DeviceSecret}";
    }

    private sealed class AuthSession : IDisposable
    {
        private readonly CookieContainer cookies = new();
        private readonly HttpMessageHandler innerHandler;

        public AuthSession(WebApplicationFactory<Program> factory)
        {
            innerHandler = new CookieAwareHandler(factory.Server.CreateHandler(), cookies);
            Client = new HttpClient(innerHandler) { BaseAddress = new Uri("https://localhost") };
        }

        public HttpClient Client { get; }

        public string CsrfToken { get; private set; } = string.Empty;

        public async Task RefreshCsrfAsync()
        {
            var res = await Client.GetAsync("/api/auth/antiforgery");
            res.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            CsrfToken = doc.RootElement.GetProperty("token").GetString()!;
        }

        public async Task<HttpResponseMessage> PostJsonAsync<T>(string url, T body)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = JsonContent.Create(body, options: WebJson),
            };
            req.Headers.Add("X-XSRF-TOKEN", CsrfToken);
            return await Client.SendAsync(req);
        }

        public string GetCookieHeader() => cookies.GetCookieHeader(new Uri("https://localhost"));

        public void Dispose()
        {
            Client.Dispose();
            innerHandler.Dispose();
        }
    }

    private sealed class CookieAwareHandler(HttpMessageHandler inner, CookieContainer cookies) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var header = cookies.GetCookieHeader(request.RequestUri!);
            if (!string.IsNullOrEmpty(header))
            {
                request.Headers.Remove("Cookie");
                request.Headers.Add("Cookie", header);
            }

            var response = await base.SendAsync(request, cancellationToken);
            if (response.Headers.TryGetValues("Set-Cookie", out var setCookies))
            {
                foreach (var sc in setCookies)
                {
                    cookies.SetCookies(request.RequestUri!, sc);
                }
            }

            return response;
        }
    }
}
