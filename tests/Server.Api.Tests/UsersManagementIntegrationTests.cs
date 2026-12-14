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
using Shared;

namespace Server.Api.Tests;

public sealed class UsersManagementIntegrationTests : IAsyncLifetime
{
    private readonly string tempDir;
    private readonly string dbPath;
    private readonly string keysDir;
    private readonly string connectionString;

    public UsersManagementIntegrationTests()
    {
        tempDir = Path.Combine(Path.GetTempPath(), "cakra-users-tests", Guid.NewGuid().ToString("N"));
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
    public async Task RolePolicyMatrixEnforces401And403ForCanOperateCanManageAndOwnerOnly()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 18, 0, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(clock);

        using var ownerClient = await SetupVerifiedOwnerAsync(factory, clock, "owner1", "OwnerPass!123");

        // Owner creates Admin and Operator.
        var ownerCsrf = await GetAntiforgeryTokenAsync(ownerClient);
        var adminCreateRes = await SendJsonWithCsrfAsync(
            ownerClient,
            HttpMethod.Post,
            "/api/users",
            new CreateUserRequest("admin1", "AdminPass!123", UserRole.Admin),
            ownerCsrf);
        adminCreateRes.StatusCode.Should().Be(HttpStatusCode.Created);

        var opCreateRes = await SendJsonWithCsrfAsync(
            ownerClient,
            HttpMethod.Post,
            "/api/users",
            new CreateUserRequest("operator1", "OperPass!123", UserRole.Operator),
            ownerCsrf);
        opCreateRes.StatusCode.Should().Be(HttpStatusCode.Created);
        using var opDoc = JsonDocument.Parse(await opCreateRes.Content.ReadAsStringAsync());
        var operatorId = opDoc.RootElement.GetProperty("id").GetGuid();

        // Anonymous -> 401 across CanOperate, CanManage, and OwnerOnly endpoints.
        using var anonClient = CreateHttpsClient(factory);
        (await anonClient.GetAsync("/api/users")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonClient.GetAsync("/api/system/info")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var anonCsrf = await GetAntiforgeryTokenAsync(anonClient);
        (await SendJsonWithCsrfAsync(anonClient, HttpMethod.Post, "/api/auth/change-password", new ChangePasswordRequest("a", "NewPass!123"), anonCsrf))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await SendJsonWithCsrfAsync(anonClient, HttpMethod.Post, $"/api/users/{operatorId:D}/reset-2fa", new { }, anonCsrf))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Operator -> CanOperate succeeds, CanManage returns 403, OwnerOnly returns 403.
        using var operatorClient = await LoginClientAsync(factory, "operator1", "OperPass!123");
        (await operatorClient.GetAsync("/api/users")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await operatorClient.GetAsync("/api/system/info")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var opCsrf = await GetAntiforgeryTokenAsync(operatorClient);
        (await SendJsonWithCsrfAsync(operatorClient, HttpMethod.Post, $"/api/users/{operatorId:D}/reset-2fa", new { }, opCsrf))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendJsonWithCsrfAsync(operatorClient, HttpMethod.Post, "/api/auth/change-password", new ChangePasswordRequest("OperPass!123", "OperPass!456"), opCsrf))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Admin -> CanOperate & CanManage succeed, OwnerOnly returns 403.
        using var adminClient = await LoginClientAsync(factory, "admin1", "AdminPass!123");
        (await adminClient.GetAsync("/api/users")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await adminClient.GetAsync("/api/system/info")).StatusCode.Should().Be(HttpStatusCode.OK);
        var adminCsrf = await GetAntiforgeryTokenAsync(adminClient);
        (await SendJsonWithCsrfAsync(adminClient, HttpMethod.Post, $"/api/users/{operatorId:D}/reset-2fa", new { }, adminCsrf))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Owner -> OwnerOnly succeeds.
        (await SendJsonWithCsrfAsync(ownerClient, HttpMethod.Post, $"/api/users/{operatorId:D}/reset-2fa", new { }, ownerCsrf))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task AdminCannotManageOwnerAndLastActiveOwnerCannotBeDeactivatedOrDemoted()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 19, 0, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(clock);

        using var ownerClient = await SetupVerifiedOwnerAsync(factory, clock, "owner1", "OwnerPass!123");
        var ownerMeRes = await ownerClient.GetAsync("/api/auth/me");
        using var ownerMeDoc = JsonDocument.Parse(await ownerMeRes.Content.ReadAsStringAsync());
        var ownerId = ownerMeDoc.RootElement.GetProperty("id").GetGuid();

        var ownerCsrf = await GetAntiforgeryTokenAsync(ownerClient);
        var adminCreateRes = await SendJsonWithCsrfAsync(
            ownerClient,
            HttpMethod.Post,
            "/api/users",
            new CreateUserRequest("admin1", "AdminPass!123", UserRole.Admin),
            ownerCsrf);
        adminCreateRes.StatusCode.Should().Be(HttpStatusCode.Created);

        var opCreateRes = await SendJsonWithCsrfAsync(
            ownerClient,
            HttpMethod.Post,
            "/api/users",
            new CreateUserRequest("op1", "OperPass!123", UserRole.Operator),
            ownerCsrf);
        opCreateRes.StatusCode.Should().Be(HttpStatusCode.Created);
        using var opDoc = JsonDocument.Parse(await opCreateRes.Content.ReadAsStringAsync());
        var opId = opDoc.RootElement.GetProperty("id").GetGuid();

        // Admin cannot create Owner, modify Owner, promote Operator to Owner, or deactivate Owner.
        using var adminClient = await LoginClientAsync(factory, "admin1", "AdminPass!123");
        var adminCsrf = await GetAntiforgeryTokenAsync(adminClient);

        (await SendJsonWithCsrfAsync(adminClient, HttpMethod.Post, "/api/users", new CreateUserRequest("rogueowner", "RoguePass!123", UserRole.Owner), adminCsrf))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendJsonWithCsrfAsync(adminClient, HttpMethod.Put, $"/api/users/{ownerId:D}", new UpdateUserRequest(Role: UserRole.Admin, IsActive: null, NewPassword: null), adminCsrf))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendJsonWithCsrfAsync(adminClient, HttpMethod.Put, $"/api/users/{opId:D}", new UpdateUserRequest(Role: UserRole.Owner, IsActive: null, NewPassword: null), adminCsrf))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendJsonWithCsrfAsync<object?>(adminClient, HttpMethod.Delete, $"/api/users/{ownerId:D}", null, adminCsrf))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Missing antiforgery on write returns 400.
        var noCsrfRes = await adminClient.PostAsJsonAsync("/api/users", new CreateUserRequest("op2", "OperPass!123", UserRole.Operator));
        noCsrfRes.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Last active Owner cannot be deactivated or demoted even by themselves.
        (await SendJsonWithCsrfAsync<object?>(ownerClient, HttpMethod.Delete, $"/api/users/{ownerId:D}", null, ownerCsrf))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await SendJsonWithCsrfAsync(ownerClient, HttpMethod.Put, $"/api/users/{ownerId:D}", new UpdateUserRequest(Role: UserRole.Admin, IsActive: null, NewPassword: null), ownerCsrf))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await SendJsonWithCsrfAsync(ownerClient, HttpMethod.Put, $"/api/users/{ownerId:D}", new UpdateUserRequest(Role: null, IsActive: false, NewPassword: null), ownerCsrf))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Admin CAN deactivate Operator, which immediately invalidates Operator's existing cookie session!
        using var opClient = await LoginClientAsync(factory, "op1", "OperPass!123");
        (await opClient.GetAsync("/api/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);

        var deactivateOpRes = await SendJsonWithCsrfAsync<object?>(adminClient, HttpMethod.Delete, $"/api/users/{opId:D}", null, adminCsrf);
        deactivateOpRes.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Operator's active session is immediately rejected by SecurityStamp + IsActive check.
        (await opClient.GetAsync("/api/auth/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // GET /api/users never exposes password_hash or totp_secret.
        var listRes = await ownerClient.GetAsync("/api/users");
        listRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var listBody = await listRes.Content.ReadAsStringAsync();
        listBody.Should().NotContainEquivalentOf("passwordHash");
        listBody.Should().NotContainEquivalentOf("password_hash");
        listBody.Should().NotContainEquivalentOf("totpSecret");
        listBody.Should().NotContain("OwnerPass!123");
        listBody.Should().NotContain("AdminPass!123");

        // Owner creates a second Owner, then CAN demote the second Owner without violating last-active-Owner rule.
        var secondOwnerRes = await SendJsonWithCsrfAsync(
            ownerClient,
            HttpMethod.Post,
            "/api/users",
            new CreateUserRequest("owner2", "OwnerTwo!123", UserRole.Owner),
            ownerCsrf);
        secondOwnerRes.StatusCode.Should().Be(HttpStatusCode.Created);
        using var secondOwnerDoc = JsonDocument.Parse(await secondOwnerRes.Content.ReadAsStringAsync());
        var owner2Id = secondOwnerDoc.RootElement.GetProperty("id").GetGuid();

        var demoteSecondRes = await SendJsonWithCsrfAsync(
            ownerClient,
            HttpMethod.Put,
            $"/api/users/{owner2Id:D}",
            new UpdateUserRequest(Role: UserRole.Admin, IsActive: null, NewPassword: null),
            ownerCsrf);
        demoteSecondRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // Audit logs capture create, update, and deactivate events.
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        var actions = await db.AuditLogs.AsNoTracking().Select(a => a.Action).ToListAsync();
        actions.Should().Contain(["users.created", "users.updated", "users.deactivated"]);
    }

    private WebApplicationFactory<Program> CreateFactory(FakeTimeProvider clock) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(Environments.Production);
            builder.UseSetting("Database:Provider", DatabaseOptions.SqliteProvider);
            builder.UseSetting("Database:ConnectionString", connectionString);
            builder.UseSetting("Server:CafeName", "Cakra Users Test");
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
        FakeTimeProvider clock,
        string username,
        string password)
    {
        var client = CreateHttpsClient(factory);
        var csrf1 = await GetAntiforgeryTokenAsync(client);
        var setupRes = await SendJsonWithCsrfAsync(client, HttpMethod.Post, "/api/setup/owner", new SetupOwnerRequest(username, password), csrf1);
        setupRes.StatusCode.Should().Be(HttpStatusCode.Created);

        var csrfAuth = await GetAntiforgeryTokenAsync(client);
        var setup2FaRes = await SendJsonWithCsrfAsync(client, HttpMethod.Post, "/api/auth/2fa/setup", new { }, csrfAuth);
        setup2FaRes.StatusCode.Should().Be(HttpStatusCode.OK);
        using var twoFaDoc = JsonDocument.Parse(await setup2FaRes.Content.ReadAsStringAsync());
        var secret = twoFaDoc.RootElement.GetProperty("manualSecret").GetString()!;

        var totp = new TotpService();
        var code = totp.ComputeCodeBase32(secret, clock.GetUtcNow());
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
        var csrf = await GetAntiforgeryTokenAsync(client);
        var loginRes = await SendJsonWithCsrfAsync(client, HttpMethod.Post, "/api/auth/login", new LoginRequest(username, password), csrf);
        loginRes.StatusCode.Should().Be(HttpStatusCode.OK);
        return client;
    }

    private static async Task<string> GetAntiforgeryTokenAsync(HttpClient client)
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
        string csrfToken)
    {
        var request = new HttpRequestMessage(method, url);
        if (payload is not null)
        {
            request.Content = JsonContent.Create(payload);
        }

        request.Headers.Add(AuthConstants.AntiforgeryHeaderName, csrfToken);
        return client.SendAsync(request);
    }
}
