using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Server.Api.Modules.Auth;
using Server.Api.Modules.Devices;
using Server.Data;
using Server.Data.Seeding;
using Server.Pricing;
using Shared;

namespace Server.Api.Tests;

public sealed class DevicesManagementIntegrationTests : IAsyncLifetime
{
    private readonly string tempDir;
    private readonly string dbPath;
    private readonly string keysDir;
    private readonly string connectionString;

    public DevicesManagementIntegrationTests()
    {
        tempDir = Path.Combine(Path.GetTempPath(), "cakra-devices-mgmt-tests", Guid.NewGuid().ToString("N"));
        dbPath = Path.Combine(tempDir, "billing.db");
        keysDir = Path.Combine(tempDir, "keys");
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
    public async Task DeviceGroupsAndDevicesCrudRevokeAuditAndRoleGuardsWorkEndToEnd()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 21, 30, 0, TimeSpan.Zero));
        var terminator = new RecordingSessionTerminator();
        await using var factory = CreateFactory(clock, terminator);

        using var ownerClient = await SetupVerifiedOwnerAsync(factory, clock);
        var ownerCsrf = await GetCsrfAsync(ownerClient);

        // Create an Operator to test role separation (CanOperate read vs CanManage write).
        (await SendJsonWithCsrfAsync(
            ownerClient,
            HttpMethod.Post,
            "/api/users",
            new CreateUserRequest("op1", "OperPass!123", UserRole.Operator),
            ownerCsrf)).StatusCode.Should().Be(HttpStatusCode.Created);

        using var operatorClient = await LoginClientAsync(factory, "op1", "OperPass!123");
        var opCsrf = await GetCsrfAsync(operatorClient);

        // 1. Anonymous gets 401; Operator gets 403 on write endpoints; missing CSRF gets 400.
        using var anonClient = CreateHttpsClient(factory);
        (await anonClient.GetAsync("/api/devices")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonClient.GetAsync("/api/device-groups")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        (await operatorClient.GetAsync("/api/device-groups")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await operatorClient.GetAsync("/api/devices")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await SendJsonWithCsrfAsync(
            operatorClient,
            HttpMethod.Post,
            "/api/device-groups",
            new CreateDeviceGroupRequest("VIP", PcClass.VIP, BillingDataSeeder.DefaultPricingProfileId),
            opCsrf)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendJsonWithCsrfAsync(
            operatorClient,
            HttpMethod.Post,
            "/api/pairing-tokens",
            new CreatePairingTokenRequest(),
            opCsrf)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Missing CSRF token for Owner on state-changing request -> 400.
        var noCsrfGroup = await ownerClient.PostAsJsonAsync(
            "/api/device-groups",
            new CreateDeviceGroupRequest("VIP-NoCsrf", PcClass.VIP, BillingDataSeeder.DefaultPricingProfileId));
        noCsrfGroup.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 2. Create VIP Device Group; duplicate name -> 409; nonexistent pricingProfileId -> 400.
        var invalidProfileRes = await SendJsonWithCsrfAsync(
            ownerClient,
            HttpMethod.Post,
            "/api/device-groups",
            new CreateDeviceGroupRequest("BadProfile", PcClass.VIP, Guid.CreateVersion7()),
            ownerCsrf);
        invalidProfileRes.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var createVipRes = await SendJsonWithCsrfAsync(
            ownerClient,
            HttpMethod.Post,
            "/api/device-groups",
            new CreateDeviceGroupRequest("VIP Room", PcClass.VIP, BillingDataSeeder.DefaultPricingProfileId),
            ownerCsrf);
        createVipRes.StatusCode.Should().Be(HttpStatusCode.Created);
        var vipGroup = (await createVipRes.Content.ReadFromJsonAsync<DeviceGroupResponse>())!;
        vipGroup.Name.Should().Be("VIP Room");
        vipGroup.PcClass.Should().Be(PcClass.VIP);
        vipGroup.PricingProfileName.Should().Be("Default");

        var dupGroupRes = await SendJsonWithCsrfAsync(
            ownerClient,
            HttpMethod.Post,
            "/api/device-groups",
            new CreateDeviceGroupRequest("vip room", PcClass.VIP, BillingDataSeeder.DefaultPricingProfileId),
            ownerCsrf);
        dupGroupRes.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Update group name and class.
        var updateGroupRes = await SendJsonWithCsrfAsync(
            ownerClient,
            HttpMethod.Put,
            $"/api/device-groups/{vipGroup.Id:D}",
            new UpdateDeviceGroupRequest("VIP Arena", PcClass.VIP, BillingDataSeeder.DefaultPricingProfileId),
            ownerCsrf);
        updateGroupRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var updatedGroup = (await updateGroupRes.Content.ReadFromJsonAsync<DeviceGroupResponse>())!;
        updatedGroup.Name.Should().Be("VIP Arena");

        // 3. Pair a PC into VIP Arena group.
        var tokenRes = await SendJsonWithCsrfAsync(
            ownerClient,
            HttpMethod.Post,
            "/api/pairing-tokens",
            new CreatePairingTokenRequest(MaxUses: 2, ExpiresInHours: 24, Label: "VIP Setup", DefaultGroupId: vipGroup.Id),
            ownerCsrf);
        tokenRes.StatusCode.Should().Be(HttpStatusCode.Created);
        using var tokenDoc = JsonDocument.Parse(await tokenRes.Content.ReadAsStringAsync());
        var plaintextToken = tokenDoc.RootElement.GetProperty("plaintextToken").GetString()!;

        using var pairClient = CreateHttpsClient(factory);
        var pairRes = await pairClient.PostAsJsonAsync(
            "/api/devices/pair",
            new PairDeviceRequest(plaintextToken, "AA:BB:CC:DD:EE:42", "PC-VIP-01", "1.0.0", "fp-vip-01"));
        pairRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var paired = (await pairRes.Content.ReadFromJsonAsync<PairDeviceResponse>())!;

        // Group in use cannot be deleted (409).
        var deleteInUseRes = await SendJsonWithCsrfAsync<object?>(
            ownerClient,
            HttpMethod.Delete,
            $"/api/device-groups/{vipGroup.Id:D}",
            null,
            ownerCsrf);
        deleteInUseRes.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 4. List & Get Device: never exposes tokenHash or secret; update device name and move to Reguler group.
        var listDevicesRes = await ownerClient.GetAsync("/api/devices");
        listDevicesRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var listDevicesBody = await listDevicesRes.Content.ReadAsStringAsync();
        listDevicesBody.Should().NotContainEquivalentOf("tokenHash");
        listDevicesBody.Should().NotContain(paired.DeviceSecret);
        listDevicesBody.Should().Contain("PC-VIP-01");

        var getDeviceRes = await ownerClient.GetAsync($"/api/devices/{paired.DeviceId:D}");
        getDeviceRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var updateDeviceRes = await SendJsonWithCsrfAsync(
            ownerClient,
            HttpMethod.Put,
            $"/api/devices/{paired.DeviceId:D}",
            new UpdateDeviceRequest("PC-01-Utama", BillingDataSeeder.DefaultDeviceGroupId),
            ownerCsrf);
        updateDeviceRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var updatedDevice = (await updateDeviceRes.Content.ReadFromJsonAsync<DeviceResponse>())!;
        updatedDevice.Name.Should().Be("PC-01-Utama");
        updatedDevice.GroupName.Should().Be("Reguler");

        // Now VIP Arena is empty -> delete succeeds (204).
        var deleteEmptyRes = await SendJsonWithCsrfAsync<object?>(
            ownerClient,
            HttpMethod.Delete,
            $"/api/device-groups/{vipGroup.Id:D}",
            null,
            ownerCsrf);
        deleteEmptyRes.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // 5. Device authenticates before revoke -> 200; Operator cannot revoke -> 403; Owner revokes -> 200 + terminator called + auth immediately 401!
        using (var authReq = new HttpRequestMessage(HttpMethod.Get, "/api/devices/me"))
        {
            authReq.Headers.TryAddWithoutValidation("Authorization", $"Device {paired.DeviceId:D}:{paired.DeviceSecret}");
            (await pairClient.SendAsync(authReq)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        (await SendJsonWithCsrfAsync(
            operatorClient,
            HttpMethod.Post,
            $"/api/devices/{paired.DeviceId:D}/revoke",
            new { },
            opCsrf)).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var revokeDeviceRes = await SendJsonWithCsrfAsync(
            ownerClient,
            HttpMethod.Post,
            $"/api/devices/{paired.DeviceId:D}/revoke",
            new { },
            ownerCsrf);
        revokeDeviceRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var revokedDevice = (await revokeDeviceRes.Content.ReadFromJsonAsync<DeviceResponse>())!;
        revokedDevice.IsRevoked.Should().BeTrue();
        revokedDevice.IsPaired.Should().BeFalse();

        terminator.DisconnectedDeviceIds.Should().Contain(paired.DeviceId);

        using (var revokedAuthReq = new HttpRequestMessage(HttpMethod.Get, "/api/devices/me"))
        {
            revokedAuthReq.Headers.TryAddWithoutValidation("Authorization", $"Device {paired.DeviceId:D}:{paired.DeviceSecret}");
            (await pairClient.SendAsync(revokedAuthReq)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // 6. Audit logs record every sensitive management action.
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        var actions = await db.AuditLogs.AsNoTracking().Select(a => a.Action).ToListAsync();
        actions.Should().Contain([
            "device_groups.created",
            "device_groups.updated",
            "device_groups.deleted",
            "devices.updated",
            "devices.revoked",
        ]);
    }

    private sealed class RecordingSessionTerminator : IDeviceSessionTerminator
    {
        public List<Guid> DisconnectedDeviceIds { get; } = [];

        public Task DisconnectDeviceAsync(Guid deviceId, string reason, CancellationToken cancellationToken = default)
        {
            DisconnectedDeviceIds.Add(deviceId);
            return Task.CompletedTask;
        }
    }

    private WebApplicationFactory<Program> CreateFactory(
        FakeTimeProvider clock,
        IDeviceSessionTerminator terminator) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(Environments.Production);
            builder.UseSetting("Database:Provider", DatabaseOptions.SqliteProvider);
            builder.UseSetting("Database:ConnectionString", connectionString);
            builder.UseSetting("Server:CafeName", "Cakra Devices Mgmt");
            builder.UseSetting("Server:ConfigureKestrelEndpoints", "false");
            builder.UseSetting("Server:EnableHttpsRedirection", "false");
            builder.UseSetting("Server:EnableFileLogging", "false");
            builder.UseSetting("Server:KeysDirectory", keysDir);
            builder.UseSetting("Server:AutoMigrate", "true");
            builder.UseSetting("Server:SeedDefaultData", "true");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(clock);
                services.RemoveAll<IDeviceSessionTerminator>();
                services.AddSingleton(terminator);
            });
        });

    private static HttpClient CreateHttpsClient(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = true,
        });

    private static async Task<HttpClient> SetupVerifiedOwnerAsync(
        WebApplicationFactory<Program> factory,
        FakeTimeProvider clock)
    {
        var client = CreateHttpsClient(factory);
        var csrf1 = await GetCsrfAsync(client);
        var setupRes = await SendJsonWithCsrfAsync(client, HttpMethod.Post, "/api/setup/owner", new SetupOwnerRequest("owner", "OwnerPass!123"), csrf1);
        setupRes.StatusCode.Should().Be(HttpStatusCode.Created);

        var csrfAuth = await GetCsrfAsync(client);
        var twoFaRes = await SendJsonWithCsrfAsync(client, HttpMethod.Post, "/api/auth/2fa/setup", new { }, csrfAuth);
        using var doc = JsonDocument.Parse(await twoFaRes.Content.ReadAsStringAsync());
        var secret = doc.RootElement.GetProperty("manualSecret").GetString()!;
        var code = new TotpService().ComputeCodeBase32(secret, clock.GetUtcNow());
        var verifyRes = await SendJsonWithCsrfAsync(client, HttpMethod.Post, "/api/auth/2fa/verify", new TwoFactorVerifyRequest(code), csrfAuth);
        verifyRes.StatusCode.Should().Be(HttpStatusCode.OK);
        return client;
    }

    private static async Task<HttpClient> LoginClientAsync(
        WebApplicationFactory<Program> factory,
        string username,
        string password)
    {
        var client = CreateHttpsClient(factory);
        var csrf = await GetCsrfAsync(client);
        var res = await SendJsonWithCsrfAsync(client, HttpMethod.Post, "/api/auth/login", new LoginRequest(username, password), csrf);
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        return client;
    }

    private static async Task<string> GetCsrfAsync(HttpClient client)
    {
        var res = await client.GetAsync("/api/auth/antiforgery");
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("token").GetString()!;
    }

    private static Task<HttpResponseMessage> SendJsonWithCsrfAsync<T>(
        HttpClient client,
        HttpMethod method,
        string url,
        T? payload,
        string csrf)
    {
        var req = new HttpRequestMessage(method, url);
        if (payload is not null)
        {
            req.Content = JsonContent.Create(payload);
        }

        req.Headers.Add(AuthConstants.AntiforgeryHeaderName, csrf);
        return client.SendAsync(req);
    }
}
