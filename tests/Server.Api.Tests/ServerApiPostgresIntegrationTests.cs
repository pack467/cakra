using System.Diagnostics;
using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Server.Data;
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
}
