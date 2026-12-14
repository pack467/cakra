using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Server.Api.Configuration;
using Server.Core.Auth;
using Server.Data;
using Shared;

namespace Server.Api.Tests;

public sealed class AuthInfrastructureTests : IAsyncLifetime
{
    private readonly string tempDir;
    private readonly string dbPath;
    private readonly string keysDir;
    private readonly string connectionString;

    public AuthInfrastructureTests()
    {
        tempDir = Path.Combine(Path.GetTempPath(), "cakra-auth-infra-tests", Guid.NewGuid().ToString("N"));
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
    public void ServerOptionsResolvesDefaultKeysDirectoryUnderProgramDataBillingKeys()
    {
        var overridden = new ServerOptions { KeysDirectory = @"C:\custom\keys" };
        overridden.ResolveKeysDirectory().Should().Be(@"C:\custom\keys");

        var defaults = new ServerOptions();
        defaults.ResolveKeysDirectory().Should().EndWith(Path.Combine("Billing", "keys"));
    }

    [Fact]
    public async Task WhenNoUsersExistPublicInfoAndHealthSucceedWhileOtherApiRoutesReturn409SetupRequired()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 15, 0, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(clock);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });

        var healthRes = await client.GetAsync("/health");
        healthRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var publicInfoRes = await client.GetAsync("/api/system/public-info");
        publicInfoRes.StatusCode.Should().Be(HttpStatusCode.OK);
        using var publicDoc = JsonDocument.Parse(await publicInfoRes.Content.ReadAsStringAsync());
        publicDoc.RootElement.GetProperty("cafeName").GetString().Should().Be("Cakra Auth Test");
        publicDoc.RootElement.GetProperty("version").GetString().Should().NotBeNullOrWhiteSpace();
        publicDoc.RootElement.GetProperty("setupRequired").GetBoolean().Should().BeTrue();
        // Public info must NOT expose internal DB provider or server config.
        publicDoc.RootElement.TryGetProperty("databaseProvider", out _).Should().BeFalse();

        // Antiforgery endpoint must work even before setup, setting a Secure/HttpOnly/SameSite=Strict cookie.
        var afRes = await client.GetAsync("/api/auth/antiforgery");
        afRes.StatusCode.Should().Be(HttpStatusCode.OK);
        using var afDoc = JsonDocument.Parse(await afRes.Content.ReadAsStringAsync());
        afDoc.RootElement.GetProperty("token").GetString().Should().NotBeNullOrWhiteSpace();
        var setCookies = afRes.Headers.TryGetValues("Set-Cookie", out var cookieValues)
            ? cookieValues.ToList()
            : [];
        setCookies.Should().Contain(c =>
            c.Contains("cakra.antiforgery=", StringComparison.Ordinal)
            && c.Contains("httponly", StringComparison.OrdinalIgnoreCase)
            && c.Contains("secure", StringComparison.OrdinalIgnoreCase)
            && c.Contains("samesite=strict", StringComparison.OrdinalIgnoreCase));

        // Protected API route returns 409 ProblemDetails with setupRequired = true when zero users exist.
        var infoRes = await client.GetAsync("/api/system/info");
        infoRes.StatusCode.Should().Be(HttpStatusCode.Conflict);
        using var conflictDoc = JsonDocument.Parse(await infoRes.Content.ReadAsStringAsync());
        conflictDoc.RootElement.GetProperty("status").GetInt32().Should().Be(409);
        conflictDoc.RootElement.GetProperty("setupRequired").GetBoolean().Should().BeTrue();

        // DataProtection keys persisted to configured KeysDirectory (not repo).
        Directory.Exists(keysDir).Should().BeTrue();
        Directory.GetFiles(keysDir, "key-*.xml").Should().NotBeEmpty();
    }

    [Fact]
    public async Task WhenUserExistsProtectedSystemInfoReturns401ProblemDetailsInsteadOfRedirect()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 15, 0, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(clock);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
            db.Users.Add(new User
            {
                Username = "owner",
                PasswordHash = "hash",
                Role = UserRole.Owner,
                TwoFactorEnabled = true,
                CreatedAt = clock.GetUtcNow(),
            });
            await db.SaveChangesAsync();
        }

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });

        var publicInfoRes = await client.GetAsync("/api/system/public-info");
        publicInfoRes.StatusCode.Should().Be(HttpStatusCode.OK);
        using var publicDoc = JsonDocument.Parse(await publicInfoRes.Content.ReadAsStringAsync());
        publicDoc.RootElement.GetProperty("setupRequired").GetBoolean().Should().BeFalse();

        // Unauthenticated call to CanManage endpoint returns 401 ProblemDetails (NOT 302 redirect).
        var infoRes = await client.GetAsync("/api/system/info");
        infoRes.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        infoRes.Headers.Location.Should().BeNull();
        using var problemDoc = JsonDocument.Parse(await infoRes.Content.ReadAsStringAsync());
        problemDoc.RootElement.GetProperty("status").GetInt32().Should().Be(401);
    }

    private WebApplicationFactory<Program> CreateFactory(FakeTimeProvider clock) =>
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
            builder.UseSetting("Server:AutoMigrate", "true");
            builder.UseSetting("Server:SeedDefaultData", "true");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(clock);
            });
        });
}
