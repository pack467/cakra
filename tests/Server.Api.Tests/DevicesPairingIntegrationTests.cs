using System.Globalization;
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
using Shared;

namespace Server.Api.Tests;

public sealed class DevicesPairingIntegrationTests : IAsyncLifetime
{
    private readonly string tempDir;
    private readonly string dbPath;
    private readonly string keysDir;
    private readonly string connectionString;

    public DevicesPairingIntegrationTests()
    {
        tempDir = Path.Combine(Path.GetTempPath(), "cakra-devices-pair-tests", Guid.NewGuid().ToString("N"));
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
    public async Task PairEndpointIsBlockedBySetupGateWhenNoOwnerExistsAndEnforcesRateLimit()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 21, 0, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(clock, pairRateLimitPermitLimit: 3);
        using var client = CreateHttpsClient(factory);

        // Before setup -> 409 setupRequired even without CSRF token.
        var preSetupRes = await client.PostAsJsonAsync(
            "/api/devices/pair",
            new PairDeviceRequest("ABCD2345", "AA:BB:CC:DD:EE:01", "PC-01", "1.0.0", "fp-1"));
        preSetupRes.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Setup verified Owner so setup gate passes.
        using var ownerClient = await SetupVerifiedOwnerAsync(factory, clock);

        // Pre-setup call consumed permit #1 of 3; next 2 invalid attempts return 401 without CSRF; 4th hits 429.
        for (var i = 0; i < 2; i++)
        {
            var res = await client.PostAsJsonAsync(
                "/api/devices/pair",
                new PairDeviceRequest("ABCD2345", $"AA:BB:CC:DD:EE:0{i + 1}", $"PC-0{i + 1}", "1.0.0", $"fp-{i}"));
            res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        var rateLimited = await client.PostAsJsonAsync(
            "/api/devices/pair",
            new PairDeviceRequest("ABCD2345", "AA:BB:CC:DD:EE:09", "PC-09", "1.0.0", "fp-9"));
        rateLimited.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task PairingEnforcesExpiryRevokeQuotaConcurrencyCloneDetectionRePairAndDeviceAuth()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 21, 0, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(clock, certificateThumbprint: "ABCDEF0123456789");
        using var ownerClient = await SetupVerifiedOwnerAsync(factory, clock);
        var ownerCsrf = await GetCsrfAsync(ownerClient);

        // 1. Create a single-use token and test 5 concurrent pairing requests -> strictly 1 succeeds, 4 fail!
        var singleTokenRes = await SendJsonWithCsrfAsync(
            ownerClient,
            HttpMethod.Post,
            "/api/pairing-tokens",
            new CreatePairingTokenRequest(MaxUses: 1, ExpiresInHours: 24, Label: "Single PC", DefaultGroupId: null),
            ownerCsrf);
        singleTokenRes.StatusCode.Should().Be(HttpStatusCode.Created);
        using var singleTokenDoc = JsonDocument.Parse(await singleTokenRes.Content.ReadAsStringAsync());
        var singlePlaintext = singleTokenDoc.RootElement.GetProperty("plaintextToken").GetString()!;
        singlePlaintext.Should().HaveLength(8);

        var raceClients = Enumerable.Range(0, 5).Select(_ => CreateHttpsClient(factory)).ToList();
        PairDeviceResponse? winner = null;
        try
        {
            var raceResponses = await Task.WhenAll(raceClients.Select((c, idx) =>
                c.PostAsJsonAsync(
                    "/api/devices/pair",
                    new PairDeviceRequest(
                        singlePlaintext,
                        $"AA:BB:CC:DD:EE:1{idx}",
                        $"PC-RACE-{idx}",
                        "1.0.0",
                        $"fp-race-{idx}"))));

            var succeeded = raceResponses.Where(r => r.StatusCode == HttpStatusCode.OK).ToList();
            var failed = raceResponses.Where(r => r.StatusCode == HttpStatusCode.Unauthorized).ToList();
            succeeded.Should().HaveCount(1, "kuota token 1 hanya boleh berhasil sekali meski ada 5 permintaan paralel");
            failed.Should().HaveCount(4);

            winner = await succeeded[0].Content.ReadFromJsonAsync<PairDeviceResponse>();
            winner.Should().NotBeNull();
            winner!.DeviceSecret.Should().HaveLength(43);
            winner.ServerCertThumbprint.Should().Be("ABCDEF0123456789");
            winner.CloneDetected.Should().BeFalse();
            winner.IsRePaired.Should().BeFalse();
        }
        finally
        {
            foreach (var c in raceClients)
            {
                c.Dispose();
            }
        }

        // 2. Verify "Device" authentication scheme on GET /api/devices/me.
        using var deviceClient = CreateHttpsClient(factory);
        (await deviceClient.GetAsync("/api/devices/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        using (var wrongSecretReq = new HttpRequestMessage(HttpMethod.Get, "/api/devices/me"))
        {
            wrongSecretReq.Headers.TryAddWithoutValidation("Authorization", $"Device {winner!.DeviceId:D}:wrong-secret");
            (await deviceClient.SendAsync(wrongSecretReq)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        using (var malformedReq = new HttpRequestMessage(HttpMethod.Get, "/api/devices/me"))
        {
            malformedReq.Headers.TryAddWithoutValidation("Authorization", "Device malformed");
            (await deviceClient.SendAsync(malformedReq)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        using (var validReq = new HttpRequestMessage(HttpMethod.Get, "/api/devices/me"))
        {
            validReq.Headers.TryAddWithoutValidation("Authorization", $"Device {winner!.DeviceId:D}:{winner.DeviceSecret}");
            var meRes = await deviceClient.SendAsync(validReq);
            meRes.StatusCode.Should().Be(HttpStatusCode.OK);
            using var meDoc = JsonDocument.Parse(await meRes.Content.ReadAsStringAsync());
            meDoc.RootElement.GetProperty("deviceId").GetGuid().Should().Be(winner.DeviceId);
            meDoc.RootElement.GetProperty("groupName").GetString().Should().Be("Reguler");
        }

        // 3. Create multi-use token for cloning + re-pair tests.
        var multiRes = await SendJsonWithCsrfAsync(
            ownerClient,
            HttpMethod.Post,
            "/api/pairing-tokens",
            new CreatePairingTokenRequest(MaxUses: 5, ExpiresInHours: 24, Label: "Lab Clone", DefaultGroupId: null),
            ownerCsrf);
        multiRes.StatusCode.Should().Be(HttpStatusCode.Created);
        using var multiDoc = JsonDocument.Parse(await multiRes.Content.ReadAsStringAsync());
        var multiToken = multiDoc.RootElement.GetProperty("plaintextToken").GetString()!;

        using var pairClient = CreateHttpsClient(factory);
        var originalRes = await pairClient.PostAsJsonAsync(
            "/api/devices/pair",
            new PairDeviceRequest(multiToken, "11:22:33:44:55:01", "PC-GOLD", "1.0.0", "SHARED-FINGERPRINT-99"));
        originalRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var original = (await originalRes.Content.ReadFromJsonAsync<PairDeviceResponse>())!;

        // Cloned image: SAME fingerprint, DIFFERENT MAC -> MUST create a NEW device!
        var cloneRes = await pairClient.PostAsJsonAsync(
            "/api/devices/pair",
            new PairDeviceRequest(multiToken, "11-22-33-44-55-02", "PC-GOLD", "1.0.0", "SHARED-FINGERPRINT-99"));
        cloneRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var clone = (await cloneRes.Content.ReadFromJsonAsync<PairDeviceResponse>())!;
        clone.DeviceId.Should().NotBe(original.DeviceId);
        clone.CloneDetected.Should().BeTrue();
        clone.IsRePaired.Should().BeFalse();

        // Re-pair SAME MAC -> updates same device ID and rotates deviceSecret (old secret stops working!).
        var repairRes = await pairClient.PostAsJsonAsync(
            "/api/devices/pair",
            new PairDeviceRequest(multiToken, "11:22:33:44:55:01", "PC-GOLD-UPDATED", "1.1.0", "SHARED-FINGERPRINT-99"));
        repairRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var repaired = (await repairRes.Content.ReadFromJsonAsync<PairDeviceResponse>())!;
        repaired.DeviceId.Should().Be(original.DeviceId);
        repaired.IsRePaired.Should().BeTrue();
        repaired.DeviceSecret.Should().NotBe(original.DeviceSecret);

        using (var oldSecretReq = new HttpRequestMessage(HttpMethod.Get, "/api/devices/me"))
        {
            oldSecretReq.Headers.TryAddWithoutValidation("Authorization", $"Device {original.DeviceId:D}:{original.DeviceSecret}");
            (await deviceClient.SendAsync(oldSecretReq)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        using (var newSecretReq = new HttpRequestMessage(HttpMethod.Get, "/api/devices/me"))
        {
            newSecretReq.Headers.TryAddWithoutValidation("Authorization", $"Device {repaired.DeviceId:D}:{repaired.DeviceSecret}");
            (await deviceClient.SendAsync(newSecretReq)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        // 4. Revoked token is rejected.
        var revokeTargetRes = await SendJsonWithCsrfAsync(
            ownerClient,
            HttpMethod.Post,
            "/api/pairing-tokens",
            new CreatePairingTokenRequest(MaxUses: 2, ExpiresInHours: 24, Label: "To Revoke", DefaultGroupId: null),
            ownerCsrf);
        using var revokeTargetDoc = JsonDocument.Parse(await revokeTargetRes.Content.ReadAsStringAsync());
        var revokeTokenId = revokeTargetDoc.RootElement.GetProperty("token").GetProperty("id").GetGuid();
        var revokedPlaintext = revokeTargetDoc.RootElement.GetProperty("plaintextToken").GetString()!;

        var revokeRes = await SendJsonWithCsrfAsync(
            ownerClient,
            HttpMethod.Post,
            $"/api/pairing-tokens/{revokeTokenId:D}/revoke",
            new { },
            ownerCsrf);
        revokeRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var useRevokedRes = await pairClient.PostAsJsonAsync(
            "/api/devices/pair",
            new PairDeviceRequest(revokedPlaintext, "AA:BB:CC:DD:EE:90", "PC-REV", "1.0.0", "fp-rev"));
        useRevokedRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await useRevokedRes.Content.ReadAsStringAsync()).Should().Contain("pairing_token_revoked");

        // 5. Expired token is rejected when clock advances past ExpiresAt.
        var expTokenRes = await SendJsonWithCsrfAsync(
            ownerClient,
            HttpMethod.Post,
            "/api/pairing-tokens",
            new CreatePairingTokenRequest(MaxUses: 2, ExpiresInHours: 1, Label: "Short", DefaultGroupId: null),
            ownerCsrf);
        using var expDoc = JsonDocument.Parse(await expTokenRes.Content.ReadAsStringAsync());
        var expPlaintext = expDoc.RootElement.GetProperty("plaintextToken").GetString()!;

        clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));
        var useExpiredRes = await pairClient.PostAsJsonAsync(
            "/api/devices/pair",
            new PairDeviceRequest(expPlaintext, "AA:BB:CC:DD:EE:91", "PC-EXP", "1.0.0", "fp-exp"));
        useExpiredRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await useExpiredRes.Content.ReadAsStringAsync()).Should().Contain("pairing_token_expired");

        // 6. GET /api/pairing-tokens and audit logs never leak plaintext tokens, hashes, or device secrets.
        var listTokensRes = await ownerClient.GetAsync("/api/pairing-tokens");
        listTokensRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var listTokensBody = await listTokensRes.Content.ReadAsStringAsync();
        listTokensBody.Should().NotContain(singlePlaintext);
        listTokensBody.Should().NotContain(multiToken);
        listTokensBody.Should().NotContainEquivalentOf("tokenHash");

        // Cross-module read-only lookups work for pricing profiles & policies.
        var profilesRes = await ownerClient.GetAsync("/api/pricing/profiles");
        profilesRes.StatusCode.Should().Be(HttpStatusCode.OK);
        (await profilesRes.Content.ReadAsStringAsync()).Should().Contain("Default");

        var policiesRes = await ownerClient.GetAsync("/api/policies");
        policiesRes.StatusCode.Should().Be(HttpStatusCode.OK);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        var logs = await db.AuditLogs.AsNoTracking().ToListAsync();
        logs.Select(l => l.Action).Should().Contain([
            "devices.pairing_token_created",
            "devices.pairing_token_revoked",
            "devices.paired",
            "devices.pair_failed",
        ]);
        foreach (var log in logs)
        {
            log.DetailJson.Should().NotContain(singlePlaintext);
            log.DetailJson.Should().NotContain(multiToken);
            log.DetailJson.Should().NotContain(original.DeviceSecret);
            log.DetailJson.Should().NotContain(repaired.DeviceSecret);
        }
    }

    private WebApplicationFactory<Program> CreateFactory(
        FakeTimeProvider clock,
        int pairRateLimitPermitLimit = 30,
        string? certificateThumbprint = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(Environments.Production);
            builder.UseSetting("Database:Provider", DatabaseOptions.SqliteProvider);
            builder.UseSetting("Database:ConnectionString", connectionString);
            builder.UseSetting("Server:CafeName", "Cakra Devices Test");
            builder.UseSetting("Server:ConfigureKestrelEndpoints", "false");
            builder.UseSetting("Server:EnableHttpsRedirection", "false");
            builder.UseSetting("Server:EnableFileLogging", "false");
            builder.UseSetting("Server:KeysDirectory", keysDir);
            builder.UseSetting("Server:PairRateLimitPermitLimit", pairRateLimitPermitLimit.ToString(CultureInfo.InvariantCulture));
            if (certificateThumbprint is not null)
            {
                builder.UseSetting("Server:CertificateThumbprint", certificateThumbprint);
            }

            builder.UseSetting("Server:AutoMigrate", "true");
            builder.UseSetting("Server:SeedDefaultData", "true");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(clock);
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
        T payload,
        string csrf)
    {
        var req = new HttpRequestMessage(method, url) { Content = JsonContent.Create(payload) };
        req.Headers.Add(AuthConstants.AntiforgeryHeaderName, csrf);
        return client.SendAsync(req);
    }
}
