using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Server.Api.Modules.Auth;
using Server.Api.Modules.Devices;
using Server.Api.Modules.Members;
using Server.Api.Modules.Sessions;
using Server.Core.Devices;
using Server.Core.Sessions;
using Server.Data;
using Server.Data.Seeding;
using Server.Pricing;
using Shared;
using Shared.Protocol;
using Testcontainers.PostgreSql;
using AuthLoginRequest = Server.Api.Modules.Auth.LoginRequest;
using ClientLoginRequest = Shared.Protocol.LoginRequest;
using LockCommand = Shared.Protocol.Lock;

namespace Server.Api.Tests;

internal sealed class ApiDockerFactAttribute : FactAttribute
{
    private static readonly Lazy<bool> LinuxDockerAvailable = new(CheckLinuxDockerDaemon);

    public ApiDockerFactAttribute()
    {
        if (!LinuxDockerAvailable.Value)
        {
            Skip = "Linux Docker daemon is not available (OSType != linux); PostgreSQL Server.Api integration tests are skipped automatically.";
        }
    }

    private static bool CheckLinuxDockerDaemon()
    {
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "docker",
                    Arguments = "info --format \"{{.OSType}}\"",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                },
            };

            if (!process.Start())
            {
                return false;
            }

            var outputTask = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(3000))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }

                return false;
            }

            var output = outputTask.GetAwaiter().GetResult();
            return process.ExitCode == 0
                && string.Equals(output.Trim(), "linux", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }
}

[Trait("Category", "Postgres")]
public sealed class ServerApiPostgresIntegrationTests
{
    [ApiDockerFact]
    public async Task HostAutoMigratesSeedsAndServesHealthAndSystemInfoOnPostgreSql()
    {
        await using var container = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await container.StartAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 15, 0, 0, TimeSpan.Zero));

        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(Environments.Production);
            builder.UseSetting("Database:Provider", DatabaseOptions.PostgresProvider);
            builder.UseSetting("Database:ConnectionString", container.GetConnectionString());
            builder.UseSetting("Server:CafeName", "Cakra PG Net");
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

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
        });

        var healthRes = await client.GetAsync("/health");
        healthRes.StatusCode.Should().Be(HttpStatusCode.OK);
        using var healthDoc = JsonDocument.Parse(await healthRes.Content.ReadAsStringAsync());
        healthDoc.RootElement.GetProperty("status").GetString().Should().Be("Healthy");
        healthDoc.RootElement.GetProperty("checks").GetProperty("database").GetProperty("provider").GetString()
            .Should().Be("PostgreSQL");

        var publicInfoRes = await client.GetAsync("/api/system/public-info");
        publicInfoRes.StatusCode.Should().Be(HttpStatusCode.OK);
        using var publicInfoDoc = JsonDocument.Parse(await publicInfoRes.Content.ReadAsStringAsync());
        publicInfoDoc.RootElement.GetProperty("cafeName").GetString().Should().Be("Cakra PG Net");
        publicInfoDoc.RootElement.GetProperty("setupRequired").GetBoolean().Should().BeTrue();
    }

    [ApiDockerFact]
    public async Task AuthSetup2FaUserCrudAndAuditPersistCorrectlyOnPostgreSql()
    {
        await using var container = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await container.StartAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 19, 30, 0, TimeSpan.Zero));
        var totp = new TotpService();

        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(Environments.Production);
            builder.UseSetting("Database:Provider", DatabaseOptions.PostgresProvider);
            builder.UseSetting("Database:ConnectionString", container.GetConnectionString());
            builder.UseSetting("Server:CafeName", "Cakra PG Auth");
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

        using var ownerClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

        // 1. Setup Owner on PostgreSQL.
        var csrf1 = await GetCsrfAsync(ownerClient);
        var setupRes = await PostWithCsrfAsync(ownerClient, "/api/setup/owner", new SetupOwnerRequest("pgowner", "PgOwner!123"), csrf1);
        setupRes.StatusCode.Should().Be(HttpStatusCode.Created);

        // 2. Owner without 2FA blocked on /api/users; enable 2FA.
        (await ownerClient.GetAsync("/api/users")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var csrfAuth = await GetCsrfAsync(ownerClient);
        var twoFaRes = await PostWithCsrfAsync(ownerClient, "/api/auth/2fa/setup", new { }, csrfAuth);
        twoFaRes.StatusCode.Should().Be(HttpStatusCode.OK);
        using var twoFaDoc = JsonDocument.Parse(await twoFaRes.Content.ReadAsStringAsync());
        var secret = twoFaDoc.RootElement.GetProperty("manualSecret").GetString()!;

        var code = totp.ComputeCodeBase32(secret, clock.GetUtcNow());
        (await PostWithCsrfAsync(ownerClient, "/api/auth/2fa/verify", new TwoFactorVerifyRequest(code), csrfAuth))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // 3. Owner creates an Operator and reads /api/system/info (verifies PostgreSQL provider).
        var infoRes = await ownerClient.GetAsync("/api/system/info");
        infoRes.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var infoDoc = JsonDocument.Parse(await infoRes.Content.ReadAsStringAsync()))
        {
            infoDoc.RootElement.GetProperty("databaseProvider").GetString().Should().Be("PostgreSQL");
        }

        var createOpRes = await PostWithCsrfAsync(
            ownerClient,
            "/api/users",
            new CreateUserRequest("pgoperator", "PgOper!123", UserRole.Operator),
            csrfAuth);
        createOpRes.StatusCode.Should().Be(HttpStatusCode.Created);

        // 4. Operator logs in and gets 403 on /api/users.
        using var opClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
        var opCsrf = await GetCsrfAsync(opClient);
        (await PostWithCsrfAsync(opClient, "/api/auth/login", new AuthLoginRequest("pgoperator", "PgOper!123"), opCsrf))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await opClient.GetAsync("/api/users")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 5. Verify audit logs persisted in PostgreSQL.
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        var actions = await db.AuditLogs.AsNoTracking().Select(a => a.Action).ToListAsync();
        actions.Should().Contain(["auth.setup_owner", "auth.2fa_enabled", "users.created", "auth.login_succeeded"]);
    }

    [ApiDockerFact]
    public async Task DevicesPairingAuthCloneDetectionAndRevokeWorkOnPostgreSql()
    {
        await using var container = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await container.StartAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 21, 45, 0, TimeSpan.Zero));
        var totp = new TotpService();

        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(Environments.Production);
            builder.UseSetting("Database:Provider", DatabaseOptions.PostgresProvider);
            builder.UseSetting("Database:ConnectionString", container.GetConnectionString());
            builder.UseSetting("Server:CafeName", "Cakra PG Devices");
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

        using var ownerClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

        // Setup verified Owner.
        var csrf1 = await GetCsrfAsync(ownerClient);
        (await PostWithCsrfAsync(ownerClient, "/api/setup/owner", new SetupOwnerRequest("pgowner", "PgOwner!123"), csrf1))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        var csrfAuth = await GetCsrfAsync(ownerClient);
        var twoFaRes = await PostWithCsrfAsync(ownerClient, "/api/auth/2fa/setup", new { }, csrfAuth);
        using var twoFaDoc = JsonDocument.Parse(await twoFaRes.Content.ReadAsStringAsync());
        var secret = twoFaDoc.RootElement.GetProperty("manualSecret").GetString()!;
        var code = totp.ComputeCodeBase32(secret, clock.GetUtcNow());
        (await PostWithCsrfAsync(ownerClient, "/api/auth/2fa/verify", new TwoFactorVerifyRequest(code), csrfAuth))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Create VIP group and multi-use pairing token on PostgreSQL.
        var groupRes = await PostWithCsrfAsync(
            ownerClient,
            "/api/device-groups",
            new CreateDeviceGroupRequest("PG VIP", PcClass.VIP, BillingDataSeeder.DefaultPricingProfileId),
            csrfAuth);
        groupRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var group = (await groupRes.Content.ReadFromJsonAsync<DeviceGroupResponse>())!;

        var tokenRes = await PostWithCsrfAsync(
            ownerClient,
            "/api/pairing-tokens",
            new CreatePairingTokenRequest(MaxUses: 2, ExpiresInHours: 24, Label: "PG Batch", DefaultGroupId: group.Id),
            csrfAuth);
        tokenRes.StatusCode.Should().Be(HttpStatusCode.Created);
        using var tokenDoc = JsonDocument.Parse(await tokenRes.Content.ReadAsStringAsync());
        var plaintextToken = tokenDoc.RootElement.GetProperty("plaintextToken").GetString()!;

        // Pair original PC and cloned PC (same fingerprint, different MAC).
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });
        var pair1Res = await client.PostAsJsonAsync(
            "/api/devices/pair",
            new PairDeviceRequest(plaintextToken, "AA:BB:CC:DD:EE:10", "PG-PC-01", "1.0.0", "PG-FP-SHARED"));
        pair1Res.StatusCode.Should().Be(HttpStatusCode.OK);
        var pair1 = (await pair1Res.Content.ReadFromJsonAsync<PairDeviceResponse>())!;

        var pair2Res = await client.PostAsJsonAsync(
            "/api/devices/pair",
            new PairDeviceRequest(plaintextToken, "AA:BB:CC:DD:EE:20", "PG-PC-01", "1.0.0", "PG-FP-SHARED"));
        pair2Res.StatusCode.Should().Be(HttpStatusCode.OK);
        var pair2 = (await pair2Res.Content.ReadFromJsonAsync<PairDeviceResponse>())!;
        pair2.DeviceId.Should().NotBe(pair1.DeviceId);
        pair2.CloneDetected.Should().BeTrue();

        // Authenticate via "Device" scheme, then revoke and verify 401.
        using (var authReq = new HttpRequestMessage(HttpMethod.Get, "/api/devices/me"))
        {
            authReq.Headers.TryAddWithoutValidation("Authorization", $"Device {pair1.DeviceId:D}:{pair1.DeviceSecret}");
            (await client.SendAsync(authReq)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        (await PostWithCsrfAsync(ownerClient, $"/api/devices/{pair1.DeviceId:D}/revoke", new { }, csrfAuth))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        using (var postRevokeReq = new HttpRequestMessage(HttpMethod.Get, "/api/devices/me"))
        {
            postRevokeReq.Headers.TryAddWithoutValidation("Authorization", $"Device {pair1.DeviceId:D}:{pair1.DeviceSecret}");
            (await client.SendAsync(postRevokeReq)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        var actions = await db.AuditLogs.AsNoTracking().Select(a => a.Action).ToListAsync();
        actions.Should().Contain(["device_groups.created", "devices.pairing_token_created", "devices.paired", "devices.revoked"]);
    }

    [ApiDockerFact]
    public async Task SignalRClientHubAndCommandDispatcherWorkOnPostgreSql()
    {
        await using var container = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await container.StartAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 22, 40, 0, TimeSpan.Zero));
        var totp = new TotpService();

        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(Environments.Production);
            builder.UseSetting("Database:Provider", DatabaseOptions.PostgresProvider);
            builder.UseSetting("Database:ConnectionString", container.GetConnectionString());
            builder.UseSetting("Server:CafeName", "Cakra PG SignalR");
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

        using var ownerClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

        // Setup verified Owner.
        var csrf1 = await GetCsrfAsync(ownerClient);
        (await PostWithCsrfAsync(ownerClient, "/api/setup/owner", new SetupOwnerRequest("pgowner", "PgOwner!123"), csrf1))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        var csrfAuth = await GetCsrfAsync(ownerClient);
        var twoFaRes = await PostWithCsrfAsync(ownerClient, "/api/auth/2fa/setup", new { }, csrfAuth);
        using var twoFaDoc = JsonDocument.Parse(await twoFaRes.Content.ReadAsStringAsync());
        var secret = twoFaDoc.RootElement.GetProperty("manualSecret").GetString()!;
        var code = totp.ComputeCodeBase32(secret, clock.GetUtcNow());
        (await PostWithCsrfAsync(ownerClient, "/api/auth/2fa/verify", new TwoFactorVerifyRequest(code), csrfAuth))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        csrfAuth = await GetCsrfAsync(ownerClient);

        // Pair one device on PostgreSQL.
        var tokenRes = await PostWithCsrfAsync(
            ownerClient,
            "/api/pairing-tokens",
            new CreatePairingTokenRequest(MaxUses: 1, ExpiresInHours: 24, Label: "PG SignalR"),
            csrfAuth);
        tokenRes.StatusCode.Should().Be(HttpStatusCode.Created);
        using var tokenDoc = JsonDocument.Parse(await tokenRes.Content.ReadAsStringAsync());
        var plaintextToken = tokenDoc.RootElement.GetProperty("plaintextToken").GetString()!;

        using var anonClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });
        var pairRes = await anonClient.PostAsJsonAsync(
            "/api/devices/pair",
            new PairDeviceRequest(plaintextToken, "AA:BB:CC:DD:EE:99", "PG-PC-SIGNALR", "1.0.0", "PG-FP-SIGNALR"));
        pairRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var paired = (await pairRes.Content.ReadFromJsonAsync<PairDeviceResponse>())!;

        // Connect SignalR client hub with "Device" header over WebSockets against TestServer.
        var authHeader = $"Device {paired.DeviceId:D}:{paired.DeviceSecret}";
        await using var clientHub = new HubConnectionBuilder()
            .WithUrl(new Uri($"https://localhost{ProtocolConstants.HubRoute}"), options =>
            {
                options.Transports = HttpTransportType.WebSockets;
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.Headers["Authorization"] = authHeader;
                options.WebSocketFactory = async (context, cancellationToken) =>
                {
                    var wsClient = factory.Server.CreateWebSocketClient();
                    wsClient.ConfigureRequest = req => req.Headers.Append("Authorization", authHeader);
                    return await wsClient.ConnectAsync(context.Uri, cancellationToken);
                };
            })
            .Build();

        clientHub.On<LockCommand>(nameof(IClientCallbacks.Lock), async cmd =>
        {
            await clientHub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true, null));
        });

        await clientHub.StartAsync();
        await clientHub.InvokeAsync(
            nameof(IClientHub.Hello),
            new Hello(paired.DeviceId, "1.0.0", "PG-PC-SIGNALR", "AA:BB:CC:DD:EE:99"));

        var reply = await clientHub.InvokeAsync<HeartbeatReply>(
            nameof(IClientHub.Heartbeat),
            new Heartbeat(paired.DeviceId, ClientSessionState.Locked, 42_000));
        reply.ServerTimeUtc.Should().Be(clock.GetUtcNow());

        // Dispatch REST Lock command and verify ACK + PostgreSQL persistence.
        var commandId = Guid.CreateVersion7();
        var cmdRes = await PostWithCsrfAsync(
            ownerClient,
            $"/api/devices/{paired.DeviceId:D}/commands/lock",
            new DeviceCommandRequest(commandId),
            csrfAuth);
        cmdRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var cmdBody = (await cmdRes.Content.ReadFromJsonAsync<DeviceCommandDeliveryResult>())!;
        cmdBody.CommandId.Should().Be(commandId);
        cmdBody.Status.Should().Be(CommandStatus.Acked);
        cmdBody.Attempts.Should().Be(1);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        var persistedCommand = await db.Commands.AsNoTracking().SingleAsync(c => c.Id == commandId);
        persistedCommand.Status.Should().Be(CommandStatus.Acked);
        persistedCommand.Attempts.Should().Be(1);
        persistedCommand.AckedAt.Should().Be(clock.GetUtcNow());

        var actions = await db.AuditLogs.AsNoTracking().Select(a => a.Action).ToListAsync();
        actions.Should().Contain("devices.command_issued");
    }

    [ApiDockerFact]
    public async Task SessionsConcurrencyMemberMoveAndLedgerSumWorkOnPostgreSql()
    {
        await using var container = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await container.StartAsync();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 11, 0, 0, TimeSpan.Zero));
        var totp = new TotpService();
        var webJson = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(Environments.Production);
            builder.UseSetting("Database:Provider", DatabaseOptions.PostgresProvider);
            builder.UseSetting("Database:ConnectionString", container.GetConnectionString());
            builder.UseSetting("Server:CafeName", "Cakra PG Sessions");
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

        using var ownerClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

        // Setup verified Owner.
        var csrf1 = await GetCsrfAsync(ownerClient);
        (await PostWithCsrfAsync(ownerClient, "/api/setup/owner", new SetupOwnerRequest("pgowner", "PgOwner!123"), csrf1))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        var csrfAuth = await GetCsrfAsync(ownerClient);
        var twoFaRes = await PostWithCsrfAsync(ownerClient, "/api/auth/2fa/setup", new { }, csrfAuth);
        using var twoFaDoc = JsonDocument.Parse(await twoFaRes.Content.ReadAsStringAsync());
        var secret = twoFaDoc.RootElement.GetProperty("manualSecret").GetString()!;
        var code = totp.ComputeCodeBase32(secret, clock.GetUtcNow());
        (await PostWithCsrfAsync(ownerClient, "/api/auth/2fa/verify", new TwoFactorVerifyRequest(code), csrfAuth))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        csrfAuth = await GetCsrfAsync(ownerClient);

        // Create VIP group and pair 2 PCs (VIP + Regular) plus 1 PC for concurrency check.
        var vipGroupRes = await PostWithCsrfAsync(
            ownerClient,
            "/api/device-groups",
            new CreateDeviceGroupRequest("PG VIP", PcClass.VIP, BillingDataSeeder.DefaultPricingProfileId, null),
            csrfAuth);
        vipGroupRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var vipGroup = (await vipGroupRes.Content.ReadFromJsonAsync<DeviceGroupResponse>(webJson))!;

        var tokenRes = await PostWithCsrfAsync(
            ownerClient,
            "/api/pairing-tokens",
            new CreatePairingTokenRequest(MaxUses: 3, ExpiresInHours: 24, Label: "PG Sessions"),
            csrfAuth);
        tokenRes.StatusCode.Should().Be(HttpStatusCode.Created);
        using var tokenDoc = JsonDocument.Parse(await tokenRes.Content.ReadAsStringAsync());
        var token = tokenDoc.RootElement.GetProperty("plaintextToken").GetString()!;

        using var anonClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });

        var pcVip = (await (await anonClient.PostAsJsonAsync(
            "/api/devices/pair",
            new PairDeviceRequest(token, "AA:BB:CC:DD:22:01", "PG-VIP", "1.0.0", "PG-FP-VIP")))
            .Content.ReadFromJsonAsync<PairDeviceResponse>(webJson))!;
        var pcReg = (await (await anonClient.PostAsJsonAsync(
            "/api/devices/pair",
            new PairDeviceRequest(token, "AA:BB:CC:DD:22:02", "PG-REG", "1.0.0", "PG-FP-REG")))
            .Content.ReadFromJsonAsync<PairDeviceResponse>(webJson))!;
        var pcRace = (await (await anonClient.PostAsJsonAsync(
            "/api/devices/pair",
            new PairDeviceRequest(token, "AA:BB:CC:DD:22:03", "PG-RACE", "1.0.0", "PG-FP-RACE")))
            .Content.ReadFromJsonAsync<PairDeviceResponse>(webJson))!;

        // Assign pcVip to VIP group.
        using (var putReq = new HttpRequestMessage(HttpMethod.Put, $"/api/devices/{pcVip.DeviceId:D}")
        {
            Content = JsonContent.Create(new UpdateDeviceRequest("PG-VIP", vipGroup.Id)),
        })
        {
            putReq.Headers.Add(AuthConstants.AntiforgeryHeaderName, csrfAuth);
            (await ownerClient.SendAsync(putReq)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // 1. Concurrent StartSession on pcRace -> PostgreSQL partial unique index guarantees exactly 1 winner!
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var startBody = new StartSessionRequest(pcRace.DeviceId, SessionType.PrepaidGuest, PrepaidAmount: Money.FromRupiah(5_000));
        var t1 = Task.Run(async () =>
        {
            await gate.Task;
            return await PostWithCsrfAsync(ownerClient, "/api/sessions/start", startBody, csrfAuth);
        });
        var t2 = Task.Run(async () =>
        {
            await gate.Task;
            return await PostWithCsrfAsync(ownerClient, "/api/sessions/start", startBody, csrfAuth);
        });
        gate.SetResult();
        var raceResponses = await Task.WhenAll(t1, t2);
        raceResponses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(1);
        raceResponses.Count(r => r.StatusCode == HttpStatusCode.Conflict).Should().Be(1);

        // 2. Member create -> top-up Rp 10.000 -> ClientHub login on VIP (30m = Rp 4.000) -> Move to Regular (30m = Rp 2.500) -> Logout!
        var memberRes = await PostWithCsrfAsync(ownerClient, "/api/members", new CreateMemberRequest("pgmember", "1357", "PG Member"), csrfAuth);
        memberRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var member = (await memberRes.Content.ReadFromJsonAsync<MemberSummary>(webJson))!;

        (await PostWithCsrfAsync(ownerClient, $"/api/members/{member.Id:D}/topup", new TopUpWalletRequest(Money.FromRupiah(10_000)), csrfAuth))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var vipStartTcs = new TaskCompletionSource<SessionStart>(TaskCreationOptions.RunContinuationsAsynchronously);
        var regEndTcs = new TaskCompletionSource<SessionEnd>(TaskCreationOptions.RunContinuationsAsynchronously);

        var vipAuth = $"Device {pcVip.DeviceId:D}:{pcVip.DeviceSecret}";
        await using var vipHub = new HubConnectionBuilder()
            .WithUrl(new Uri($"https://localhost{ProtocolConstants.HubRoute}"), opts =>
            {
                opts.Transports = HttpTransportType.WebSockets;
                opts.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                opts.Headers["Authorization"] = vipAuth;
                opts.WebSocketFactory = async (ctx, ct) =>
                {
                    var ws = factory.Server.CreateWebSocketClient();
                    ws.ConfigureRequest = r => r.Headers.Append("Authorization", vipAuth);
                    return await ws.ConnectAsync(ctx.Uri, ct);
                };
            })
            .Build();
        vipHub.On<SessionStart>(nameof(IClientCallbacks.SessionStart), async cmd =>
        {
            vipStartTcs.TrySetResult(cmd);
            await vipHub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true));
        });
        vipHub.On<SessionEnd>(nameof(IClientCallbacks.SessionEnd), cmd => vipHub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true)));
        vipHub.On<LockCommand>(nameof(IClientCallbacks.Lock), cmd => vipHub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true)));
        await vipHub.StartAsync();

        var regAuth = $"Device {pcReg.DeviceId:D}:{pcReg.DeviceSecret}";
        await using var regHub = new HubConnectionBuilder()
            .WithUrl(new Uri($"https://localhost{ProtocolConstants.HubRoute}"), opts =>
            {
                opts.Transports = HttpTransportType.WebSockets;
                opts.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                opts.Headers["Authorization"] = regAuth;
                opts.WebSocketFactory = async (ctx, ct) =>
                {
                    var ws = factory.Server.CreateWebSocketClient();
                    ws.ConfigureRequest = r => r.Headers.Append("Authorization", regAuth);
                    return await ws.ConnectAsync(ctx.Uri, ct);
                };
            })
            .Build();
        regHub.On<SessionStart>(nameof(IClientCallbacks.SessionStart), cmd => regHub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true)));
        regHub.On<SessionEnd>(nameof(IClientCallbacks.SessionEnd), async cmd =>
        {
            regEndTcs.TrySetResult(cmd);
            await regHub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true));
        });
        regHub.On<LockCommand>(nameof(IClientCallbacks.Lock), cmd => regHub.InvokeAsync(nameof(IClientHub.CommandAck), new CommandAck(cmd.CommandId, true)));
        await regHub.StartAsync();

        await vipHub.InvokeAsync(nameof(IClientHub.LoginRequest), new ClientLoginRequest("pgmember", "1357"));
        var started = await vipStartTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

        clock.Advance(TimeSpan.FromMinutes(30)); // 30m VIP = Rp 4.000
        (await PostWithCsrfAsync(ownerClient, $"/api/sessions/{started.Session.SessionId:D}/move", new MoveSessionRequest(pcReg.DeviceId), csrfAuth))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        clock.Advance(TimeSpan.FromMinutes(30)); // 30m Regular = Rp 2.500
        await regHub.InvokeAsync(nameof(IClientHub.LogoutRequest), new LogoutRequest());
        await regEndTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Verify SQL SUM(ledger_entries.amount) == 10000 - 6500 = 3500 directly in PostgreSQL!
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        var wallet = await db.Wallets.AsNoTracking().SingleAsync(w => w.MemberId == member.Id);
        (await db.GetWalletBalanceAsync(wallet.Id)).Should().Be(Money.FromRupiah(3_500));

        var closedSession = await db.Sessions
            .Include(s => s.Segments)
            .AsNoTracking()
            .SingleAsync(s => s.Id == started.Session.SessionId);
        closedSession.Status.Should().Be(SessionStatus.Closed);
        closedSession.Charged.Should().Be(Money.FromRupiah(6_500));
        closedSession.Segments.Should().HaveCount(2);
    }

    private static async Task<string> GetCsrfAsync(HttpClient client)
    {
        var res = await client.GetAsync("/api/auth/antiforgery");
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("token").GetString()!;
    }

    private static Task<HttpResponseMessage> PostWithCsrfAsync<T>(HttpClient client, string url, T payload, string csrf)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(payload) };
        request.Headers.Add(AuthConstants.AntiforgeryHeaderName, csrf);
        return client.SendAsync(request);
    }
}
