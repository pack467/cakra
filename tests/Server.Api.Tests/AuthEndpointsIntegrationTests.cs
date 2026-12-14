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
using Server.Data;

namespace Server.Api.Tests;

public sealed class AuthEndpointsIntegrationTests : IAsyncLifetime
{
    private readonly string tempDir;
    private readonly string dbPath;
    private readonly string keysDir;
    private readonly string connectionString;

    public AuthEndpointsIntegrationTests()
    {
        tempDir = Path.Combine(Path.GetTempPath(), "cakra-auth-endpoints-tests", Guid.NewGuid().ToString("N"));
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
    public async Task SetupOwnerRequiresAntiforgerySucceedsOnceEvenUnderConcurrencyAndSetsSecureCookie()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 15, 0, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(clock);

        using var noCsrfClient = CreateHttpsClient(factory);
        var statusBefore = await noCsrfClient.GetAsync("/api/setup/status");
        statusBefore.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var doc = JsonDocument.Parse(await statusBefore.Content.ReadAsStringAsync()))
        {
            doc.RootElement.GetProperty("setupRequired").GetBoolean().Should().BeTrue();
        }

        // Missing antiforgery token -> 400 Bad Request.
        var missingCsrfRes = await noCsrfClient.PostAsJsonAsync("/api/setup/owner", new SetupOwnerRequest("owner1", "OwnerPass!123"));
        missingCsrfRes.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Concurrent calls: 8 separate clients with valid CSRF tokens race to create the first Owner.
        var clients = Enumerable.Range(0, 8).Select(_ => CreateHttpsClient(factory)).ToList();
        try
        {
            var csrfTokens = await Task.WhenAll(clients.Select(GetAntiforgeryTokenAsync));
            var responses = await Task.WhenAll(clients.Select((client, i) =>
                PostJsonWithCsrfAsync(
                    client,
                    "/api/setup/owner",
                    new SetupOwnerRequest($"owner{i}", "OwnerPass!123"),
                    csrfTokens[i])));

            var created = responses.Where(r => r.StatusCode == HttpStatusCode.Created).ToList();
            var conflicts = responses.Where(r => r.StatusCode == HttpStatusCode.Conflict).ToList();

            created.Should().HaveCount(1, "hanya satu Owner boleh terbuat meski ada pemanggilan bersamaan");
            conflicts.Should().HaveCount(7);

            // Check auth cookie attributes on the winning 201 response.
            var setCookies = created[0].Headers.TryGetValues("Set-Cookie", out var cookieValues)
                ? cookieValues.ToList()
                : [];
            setCookies.Should().Contain(c =>
                c.Contains("cakra.auth=", StringComparison.Ordinal)
                && c.Contains("httponly", StringComparison.OrdinalIgnoreCase)
                && c.Contains("secure", StringComparison.OrdinalIgnoreCase)
                && c.Contains("samesite=strict", StringComparison.OrdinalIgnoreCase));

            var createdBody = await created[0].Content.ReadAsStringAsync();
            createdBody.Should().NotContain("OwnerPass!123");
            createdBody.Should().NotContainEquivalentOf("passwordHash");
            createdBody.Should().NotContainEquivalentOf("totpSecret");

            // Confirm database has strictly 1 user and an audit entry.
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
            (await db.Users.CountAsync()).Should().Be(1);
            (await db.AuditLogs.AnyAsync(a => a.Action == "auth.setup_owner")).Should().BeTrue();
        }
        finally
        {
            foreach (var c in clients)
            {
                c.Dispose();
            }
        }

        // Subsequent setup status is false and another attempt returns 409.
        var statusAfter = await noCsrfClient.GetAsync("/api/setup/status");
        using (var doc = JsonDocument.Parse(await statusAfter.Content.ReadAsStringAsync()))
        {
            doc.RootElement.GetProperty("setupRequired").GetBoolean().Should().BeFalse();
        }
    }

    [Fact]
    public async Task OwnerWithout2FaIsBlockedUntilSetupVerifiedThenEnforces2FaAndReplayPreventionOnLogin()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 15, 0, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(clock);
        using var client = CreateHttpsClient(factory);
        var totp = new TotpService();

        // 1. Setup Owner -> automatically signed in, but 2FA not yet active.
        var csrf1 = await GetAntiforgeryTokenAsync(client);
        var setupRes = await PostJsonWithCsrfAsync(client, "/api/setup/owner", new SetupOwnerRequest("boss", "BossSecret!123"), csrf1);
        setupRes.StatusCode.Should().Be(HttpStatusCode.Created);

        // 2. Owner without 2FA is blocked from /api/system/info with 403 twoFactorSetupRequired.
        var blockedRes = await client.GetAsync("/api/system/info");
        blockedRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using (var doc = JsonDocument.Parse(await blockedRes.Content.ReadAsStringAsync()))
        {
            doc.RootElement.GetProperty("code").GetString().Should().Be("two_factor_setup_required");
            doc.RootElement.GetProperty("twoFactorSetupRequired").GetBoolean().Should().BeTrue();
        }

        // 3. /api/auth/me works and flags requiresTwoFactorSetup = true without leaking secrets.
        var meRes = await client.GetAsync("/api/auth/me");
        meRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var meBody = await meRes.Content.ReadAsStringAsync();
        meBody.Should().NotContainEquivalentOf("passwordHash");
        meBody.Should().NotContainEquivalentOf("totpSecret");
        using (var doc = JsonDocument.Parse(meBody))
        {
            doc.RootElement.GetProperty("username").GetString().Should().Be("boss");
            doc.RootElement.GetProperty("requiresTwoFactorSetup").GetBoolean().Should().BeTrue();
        }

        // 4. Refresh CSRF for authenticated user and start 2FA setup.
        var csrfAuth = await GetAntiforgeryTokenAsync(client);
        var setup2FaRes = await PostJsonWithCsrfAsync(client, "/api/auth/2fa/setup", new { }, csrfAuth);
        setup2FaRes.StatusCode.Should().Be(HttpStatusCode.OK);
        using var setup2FaDoc = JsonDocument.Parse(await setup2FaRes.Content.ReadAsStringAsync());
        var manualSecret = setup2FaDoc.RootElement.GetProperty("manualSecret").GetString()!;
        manualSecret.Should().NotBeNullOrWhiteSpace();
        setup2FaDoc.RootElement.GetProperty("otpAuthUri").GetString()!.Should().StartWith("otpauth://totp/");

        // Wrong code fails verification with 400.
        var badVerifyRes = await PostJsonWithCsrfAsync(client, "/api/auth/2fa/verify", new TwoFactorVerifyRequest("000000"), csrfAuth);
        badVerifyRes.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Valid TOTP code activates 2FA and upgrades session cookie.
        var initialCode = totp.ComputeCodeBase32(manualSecret, clock.GetUtcNow());
        var verifyRes = await PostJsonWithCsrfAsync(client, "/api/auth/2fa/verify", new TwoFactorVerifyRequest(initialCode), csrfAuth);
        verifyRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var verifyBody = await verifyRes.Content.ReadAsStringAsync();
        verifyBody.Should().NotContain(manualSecret);

        // 5. Now /api/system/info succeeds (200 OK).
        var infoRes = await client.GetAsync("/api/system/info");
        infoRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // 6. Logout clears session.
        var csrfLogout = await GetAntiforgeryTokenAsync(client);
        var logoutRes = await PostJsonWithCsrfAsync(client, "/api/auth/logout", new { }, csrfLogout);
        logoutRes.StatusCode.Should().Be(HttpStatusCode.NoContent);

        var meAfterLogout = await client.GetAsync("/api/auth/me");
        meAfterLogout.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 7. Step 1 login (password only) requests 2FA code without setting session cookie.
        var csrfAnon = await GetAntiforgeryTokenAsync(client);
        var step1Res = await PostJsonWithCsrfAsync(client, "/api/auth/login", new LoginRequest("boss", "BossSecret!123"), csrfAnon);
        step1Res.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var step1Doc = JsonDocument.Parse(await step1Res.Content.ReadAsStringAsync()))
        {
            step1Doc.RootElement.GetProperty("authenticated").GetBoolean().Should().BeFalse();
            step1Doc.RootElement.GetProperty("requiresTwoFactor").GetBoolean().Should().BeTrue();
        }

        // Still unauthenticated before step 2.
        (await client.GetAsync("/api/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 8. Replaying the verification code in the same 30s window is REJECTED (401 replayed_totp).
        var replayRes = await PostJsonWithCsrfAsync(
            client,
            "/api/auth/login",
            new LoginRequest("boss", "BossSecret!123", initialCode),
            csrfAnon);
        replayRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using (var replayDoc = JsonDocument.Parse(await replayRes.Content.ReadAsStringAsync()))
        {
            replayDoc.RootElement.GetProperty("code").GetString().Should().Be("replayed_totp");
        }

        // 9. Advancing 30s produces a fresh code -> login succeeds!
        clock.Advance(TimeSpan.FromSeconds(30));
        var freshCode = totp.ComputeCodeBase32(manualSecret, clock.GetUtcNow());
        var step2Res = await PostJsonWithCsrfAsync(
            client,
            "/api/auth/login",
            new LoginRequest("boss", "BossSecret!123", freshCode),
            csrfAnon);
        step2Res.StatusCode.Should().Be(HttpStatusCode.OK);
        var step2Body = await step2Res.Content.ReadAsStringAsync();
        step2Body.Should().NotContain(manualSecret);
        step2Body.Should().NotContain("BossSecret!123");
        using (var step2Doc = JsonDocument.Parse(step2Body))
        {
            step2Doc.RootElement.GetProperty("authenticated").GetBoolean().Should().BeTrue();
        }

        (await client.GetAsync("/api/system/info")).StatusCode.Should().Be(HttpStatusCode.OK);

        // 10. Audit logs recorded every sensitive auth event without leaking secrets or passwords.
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        var logs = await db.AuditLogs.AsNoTracking().ToListAsync();
        var actions = logs.Select(l => l.Action).ToList();
        actions.Should().Contain([
            "auth.setup_owner",
            "auth.2fa_setup_initiated",
            "auth.2fa_verify_failed",
            "auth.2fa_enabled",
            "auth.logout",
            "auth.login_failed",
            "auth.login_succeeded",
        ]);
        foreach (var log in logs)
        {
            log.DetailJson.Should().NotContain("BossSecret!123");
            log.DetailJson.Should().NotContain(manualSecret);
            log.DetailJson.Should().NotContain(initialCode);
            log.DetailJson.Should().NotContain(freshCode);
        }
    }

    [Fact]
    public async Task LoginLocksAccountAtFifthFailureForFifteenMinutesAndUsesGenericErrorMessages()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 16, 0, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(clock);
        using var client = CreateHttpsClient(factory);

        var csrf = await GetAntiforgeryTokenAsync(client);
        (await PostJsonWithCsrfAsync(client, "/api/setup/owner", new SetupOwnerRequest("owner", "ValidPass!123"), csrf))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        // Logout so we can test login attempts anonymously.
        var csrfOut = await GetAntiforgeryTokenAsync(client);
        (await PostJsonWithCsrfAsync(client, "/api/auth/logout", new { }, csrfOut)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var csrfAnon = await GetAntiforgeryTokenAsync(client);

        // Nonexistent username produces identical generic 401 message as wrong password.
        var ghostRes = await PostJsonWithCsrfAsync(client, "/api/auth/login", new LoginRequest("tidakada", "WrongPass!123"), csrfAnon);
        ghostRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using var ghostDoc = JsonDocument.Parse(await ghostRes.Content.ReadAsStringAsync());
        var ghostDetail = ghostDoc.RootElement.GetProperty("detail").GetString();

        for (var i = 1; i <= 4; i++)
        {
            var failRes = await PostJsonWithCsrfAsync(client, "/api/auth/login", new LoginRequest("owner", "WrongPass!123"), csrfAnon);
            failRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            using var failDoc = JsonDocument.Parse(await failRes.Content.ReadAsStringAsync());
            failDoc.RootElement.GetProperty("detail").GetString().Should().Be(ghostDetail);
        }

        // Exact 5th failure locks account (423 Locked).
        var fifthRes = await PostJsonWithCsrfAsync(client, "/api/auth/login", new LoginRequest("owner", "WrongPass!123"), csrfAnon);
        fifthRes.StatusCode.Should().Be(HttpStatusCode.Locked);
        using (var lockDoc = JsonDocument.Parse(await fifthRes.Content.ReadAsStringAsync()))
        {
            lockDoc.RootElement.GetProperty("code").GetString().Should().Be("account_locked");
            lockDoc.RootElement.GetProperty("retryAfterSeconds").GetInt32().Should().Be(900);
        }

        // Even with the CORRECT password, login stays locked during the 15-minute window.
        clock.Advance(TimeSpan.FromMinutes(14));
        var stillLockedRes = await PostJsonWithCsrfAsync(client, "/api/auth/login", new LoginRequest("owner", "ValidPass!123"), csrfAnon);
        stillLockedRes.StatusCode.Should().Be(HttpStatusCode.Locked);

        // After 15 minutes total, login succeeds and resets FailedAttempts.
        clock.Advance(TimeSpan.FromMinutes(1));
        var unlockedRes = await PostJsonWithCsrfAsync(client, "/api/auth/login", new LoginRequest("owner", "ValidPass!123"), csrfAnon);
        unlockedRes.StatusCode.Should().Be(HttpStatusCode.OK);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        var owner = await db.Users.SingleAsync(u => u.Username == "owner");
        owner.FailedAttempts.Should().Be(0);
        owner.LockedUntil.Should().BeNull();
        (await db.AuditLogs.AnyAsync(a => a.Action == "auth.lockout")).Should().BeTrue();
    }

    [Fact]
    public async Task LoginEndpointEnforcesPerIpRateLimitWith429ProblemDetails()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 17, 0, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(clock, loginRateLimitPermitLimit: 3);
        using var client = CreateHttpsClient(factory);

        var csrf = await GetAntiforgeryTokenAsync(client);
        (await PostJsonWithCsrfAsync(client, "/api/setup/owner", new SetupOwnerRequest("owner", "ValidPass!123"), csrf))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        var csrfOut = await GetAntiforgeryTokenAsync(client);
        (await PostJsonWithCsrfAsync(client, "/api/auth/logout", new { }, csrfOut)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var csrfAnon = await GetAntiforgeryTokenAsync(client);
        for (var i = 0; i < 3; i++)
        {
            var res = await PostJsonWithCsrfAsync(client, "/api/auth/login", new LoginRequest("nobody", "WrongPass!123"), csrfAnon);
            res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // 4th request from same IP hits 429 Too Many Requests.
        var limitedRes = await PostJsonWithCsrfAsync(client, "/api/auth/login", new LoginRequest("nobody", "WrongPass!123"), csrfAnon);
        limitedRes.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        using var limitedDoc = JsonDocument.Parse(await limitedRes.Content.ReadAsStringAsync());
        limitedDoc.RootElement.GetProperty("code").GetString().Should().Be("rate_limit_exceeded");
    }

    [Fact]
    public async Task ChangePasswordRotatesSecurityStampAndInvalidatesOtherSessions()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 18, 0, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(clock);
        var totp = new TotpService();

        using var sessionA = CreateHttpsClient(factory);
        using var sessionB = CreateHttpsClient(factory);

        // Setup Owner + enable 2FA on sessionA.
        var csrfSetup = await GetAntiforgeryTokenAsync(sessionA);
        (await PostJsonWithCsrfAsync(sessionA, "/api/setup/owner", new SetupOwnerRequest("owner", "OldPass!1234"), csrfSetup))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        var csrfA = await GetAntiforgeryTokenAsync(sessionA);
        var twoFaSetupRes = await PostJsonWithCsrfAsync(sessionA, "/api/auth/2fa/setup", new { }, csrfA);
        using var twoFaDoc = JsonDocument.Parse(await twoFaSetupRes.Content.ReadAsStringAsync());
        var secret = twoFaDoc.RootElement.GetProperty("manualSecret").GetString()!;
        var verifyCode = totp.ComputeCodeBase32(secret, clock.GetUtcNow());
        (await PostJsonWithCsrfAsync(sessionA, "/api/auth/2fa/verify", new TwoFactorVerifyRequest(verifyCode), csrfA))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Advance 30s and log in on sessionB.
        clock.Advance(TimeSpan.FromSeconds(30));
        var csrfB = await GetAntiforgeryTokenAsync(sessionB);
        var codeB = totp.ComputeCodeBase32(secret, clock.GetUtcNow());
        (await PostJsonWithCsrfAsync(sessionB, "/api/auth/login", new LoginRequest("owner", "OldPass!1234", codeB), csrfB))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await sessionB.GetAsync("/api/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);

        // SessionA changes password -> SecurityStamp rotates.
        var csrfChange = await GetAntiforgeryTokenAsync(sessionA);
        var changeRes = await PostJsonWithCsrfAsync(
            sessionA,
            "/api/auth/change-password",
            new ChangePasswordRequest("OldPass!1234", "NewPass!5678"),
            csrfChange);
        changeRes.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // SessionA stays valid (re-issued cookie), while SessionB is immediately rejected (401)!
        (await sessionA.GetAsync("/api/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await sessionB.GetAsync("/api/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        (await db.AuditLogs.AnyAsync(a => a.Action == "auth.password_changed")).Should().BeTrue();
    }

    private WebApplicationFactory<Program> CreateFactory(
        FakeTimeProvider clock,
        int loginRateLimitPermitLimit = 20) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(Environments.Production);
            builder.UseSetting("Database:Provider", DatabaseOptions.SqliteProvider);
            builder.UseSetting("Database:ConnectionString", connectionString);
            builder.UseSetting("Server:CafeName", "Cakra Auth Test");
            builder.UseSetting("Server:ConfigureKestrelEndpoints", "false");
            builder.UseSetting("Server:EnableHttpsRedirection", "false");
            builder.UseSetting("Server:EnableFileLogging", "false");
            builder.UseSetting("Server:KeysDirectory", keysDir);
            builder.UseSetting("Server:LoginRateLimitPermitLimit", loginRateLimitPermitLimit.ToString(System.Globalization.CultureInfo.InvariantCulture));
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

    private static async Task<string> GetAntiforgeryTokenAsync(HttpClient client)
    {
        var res = await client.GetAsync("/api/auth/antiforgery");
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("token").GetString()!;
    }

    private static Task<HttpResponseMessage> PostJsonWithCsrfAsync<T>(
        HttpClient client,
        string url,
        T payload,
        string csrfToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(payload),
        };
        request.Headers.Add(AuthConstants.AntiforgeryHeaderName, csrfToken);
        return client.SendAsync(request);
    }
}
