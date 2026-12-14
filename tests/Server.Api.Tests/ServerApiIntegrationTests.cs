using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Server.Core.Auth;
using Server.Data;
using Shared;

namespace Server.Api.Tests;

public sealed class ServerApiIntegrationTests : IAsyncLifetime
{
    private readonly string tempDir;
    private readonly string dbPath;
    private readonly string logDir;
    private readonly string keysDir;
    private readonly string webRootDir;
    private readonly string connectionString;

    public ServerApiIntegrationTests()
    {
        tempDir = Path.Combine(Path.GetTempPath(), "cakra-api-tests", Guid.NewGuid().ToString("N"));
        dbPath = Path.Combine(tempDir, "billing.db");
        logDir = Path.Combine(tempDir, "logs");
        keysDir = Path.Combine(tempDir, "keys");
        webRootDir = Path.Combine(tempDir, "wwwroot");
        Directory.CreateDirectory(tempDir);
        Directory.CreateDirectory(webRootDir);
        File.WriteAllText(
            Path.Combine(webRootDir, "index.html"),
            "<!doctype html><html><head><title>Cakra Web</title></head><body><div id=\"root\">Halo</div></body></html>");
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
    public async Task HealthAndPublicSystemInfoReturn200WithDeterministicTimeProviderAndSqliteProvider()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 14, 0, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(Environments.Development, clock);
        using var client = factory.CreateClient();

        clock.Advance(TimeSpan.FromSeconds(42));

        var healthRes = await client.GetAsync("/health");
        healthRes.StatusCode.Should().Be(HttpStatusCode.OK);
        using var healthDoc = JsonDocument.Parse(await healthRes.Content.ReadAsStringAsync());
        healthDoc.RootElement.GetProperty("status").GetString().Should().Be("Healthy");
        healthDoc.RootElement.GetProperty("uptimeSeconds").GetInt64().Should().Be(42);
        healthDoc.RootElement.GetProperty("serverTimeUtc").GetDateTimeOffset()
            .Should().Be(new DateTimeOffset(2026, 12, 14, 14, 0, 42, TimeSpan.Zero));
        healthDoc.RootElement.GetProperty("checks").GetProperty("database").GetProperty("status").GetString()
            .Should().Be("Healthy");

        var publicInfoRes = await client.GetAsync("/api/system/public-info");
        publicInfoRes.StatusCode.Should().Be(HttpStatusCode.OK);
        using var publicInfoDoc = JsonDocument.Parse(await publicInfoRes.Content.ReadAsStringAsync());
        publicInfoDoc.RootElement.GetProperty("cafeName").GetString().Should().Be("Cakra Test Net");
        publicInfoDoc.RootElement.GetProperty("version").GetString().Should().NotBeNullOrWhiteSpace();
        publicInfoDoc.RootElement.GetProperty("setupRequired").GetBoolean().Should().BeTrue();

        // Protected /api/system/info returns 409 setupRequired before initial owner setup.
        var infoRes = await client.GetAsync("/api/system/info");
        infoRes.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task OpenApiAndSwaggerAreEnabledOnlyInDevelopment()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 14, 0, 0, TimeSpan.Zero));

        await using (var devFactory = CreateFactory(Environments.Development, clock))
        using (var devClient = devFactory.CreateClient())
        {
            var openApiRes = await devClient.GetAsync("/openapi/v1.json");
            openApiRes.StatusCode.Should().Be(HttpStatusCode.OK);
            var openApiBody = await openApiRes.Content.ReadAsStringAsync();
            openApiBody.Should().Contain("/api/system/info");

            var swaggerRes = await devClient.GetAsync("/swagger/index.html");
            swaggerRes.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        await using (var prodFactory = CreateFactory(Environments.Production, clock))
        using (var prodClient = prodFactory.CreateClient())
        {
            var openApiRes = await prodClient.GetAsync("/openapi/v1.json");
            openApiRes.StatusCode.Should().Be(HttpStatusCode.NotFound);

            var swaggerRes = await prodClient.GetAsync("/swagger/index.html");
            swaggerRes.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
    }

    [Fact]
    public async Task StaticWebServesIndexAndSpaFallbackWhileUnknownApiRoutesReturn404ProblemDetails()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 14, 0, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(Environments.Production, clock);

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

        using var client = factory.CreateClient();

        var rootRes = await client.GetAsync("/");
        rootRes.StatusCode.Should().Be(HttpStatusCode.OK);
        (await rootRes.Content.ReadAsStringAsync()).Should().Contain("Cakra Web");

        var spaRes = await client.GetAsync("/dashboard/devices/pc-01");
        spaRes.StatusCode.Should().Be(HttpStatusCode.OK);
        (await spaRes.Content.ReadAsStringAsync()).Should().Contain("Cakra Web");

        var missingApiRes = await client.GetAsync("/api/non-existent-route");
        missingApiRes.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var missingApiBody = await missingApiRes.Content.ReadAsStringAsync();
        missingApiBody.Should().NotContain("Cakra Web");
        using var problemDoc = JsonDocument.Parse(missingApiBody);
        problemDoc.RootElement.GetProperty("status").GetInt32().Should().Be(404);
    }

    [Fact]
    public async Task HttpsRedirectionRedirectsHttpRequestsToConfiguredHttpsPort()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 14, 0, 0, TimeSpan.Zero));
        await using var factory = CreateFactory(Environments.Production, clock, enableHttpsRedirection: true);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("http://localhost:5080"),
        });

        var res = await client.GetAsync("/api/system/info");
        res.StatusCode.Should().Be(HttpStatusCode.TemporaryRedirect);
        res.Headers.Location.Should().Be(new Uri("https://localhost:5443/api/system/info"));
    }

    private WebApplicationFactory<Program> CreateFactory(
        string environmentName,
        FakeTimeProvider clock,
        bool enableHttpsRedirection = false) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environmentName);
            builder.UseWebRoot(webRootDir);
            builder.UseSetting("Database:Provider", DatabaseOptions.SqliteProvider);
            builder.UseSetting("Database:ConnectionString", connectionString);
            builder.UseSetting("Server:CafeName", "Cakra Test Net");
            builder.UseSetting("Server:HttpsPort", "5443");
            builder.UseSetting("Server:HttpPort", "5080");
            builder.UseSetting("Server:ConfigureKestrelEndpoints", "false");
            builder.UseSetting("Server:EnableHttpsRedirection", enableHttpsRedirection ? "true" : "false");
            builder.UseSetting("Server:EnableFileLogging", "false");
            builder.UseSetting("Server:LogDirectory", logDir);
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
