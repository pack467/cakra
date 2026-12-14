using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Server.Api.Modules.Auth;
using Server.Data;
using Shared;
using Testcontainers.PostgreSql;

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
        (await PostWithCsrfAsync(opClient, "/api/auth/login", new LoginRequest("pgoperator", "PgOper!123"), opCsrf))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await opClient.GetAsync("/api/users")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 5. Verify audit logs persisted in PostgreSQL.
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        var actions = await db.AuditLogs.AsNoTracking().Select(a => a.Action).ToListAsync();
        actions.Should().Contain(["auth.setup_owner", "auth.2fa_enabled", "users.created", "auth.login_succeeded"]);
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
