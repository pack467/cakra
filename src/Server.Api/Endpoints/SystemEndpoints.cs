using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Server.Api.Configuration;
using Server.Api.Infrastructure;
using Server.Api.Modules.Auth;
using Server.Data;

namespace Server.Api.Endpoints;

public sealed record PublicSystemInfoResponse(
    string CafeName,
    string Version,
    bool SetupRequired);

public sealed record SystemInfoResponse(
    string ProductName,
    string CafeName,
    string Version,
    DateTimeOffset ServerTimeUtc,
    string DatabaseProvider,
    long UptimeSeconds,
    string OfflinePolicy,
    int RecoveryWindowMinutes,
    int OfflineGraceMinutes);

public static class SystemEndpoints
{
    private static readonly string AssemblyVersion = ResolveVersion();

    public static IEndpointRouteBuilder MapSystemEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapHealthChecks("/health", new HealthCheckOptions
        {
            ResponseWriter = WriteHealthResponseAsync,
        }).AllowAnonymous();

        endpoints.MapGet("/api/system/public-info", async (
            BillingDbContext db,
            IOptions<ServerOptions> options,
            CancellationToken cancellationToken) =>
        {
            var hasUsers = await db.Users.AsNoTracking().AnyAsync(cancellationToken).ConfigureAwait(false);
            var response = new PublicSystemInfoResponse(
                CafeName: options.Value.CafeName,
                Version: AssemblyVersion,
                SetupRequired: !hasUsers);

            return Results.Ok(response);
        })
        .AllowAnonymous()
        .WithName("GetPublicSystemInfo")
        .WithTags("System")
        .Produces<PublicSystemInfoResponse>(StatusCodes.Status200OK);

        endpoints.MapGet("/api/system/info", (
            BillingDbContext db,
            TimeProvider timeProvider,
            ServerUptime uptime,
            IOptions<ServerOptions> options) =>
        {
            var opts = options.Value;
            var response = new SystemInfoResponse(
                ProductName: "Cakra Billing",
                CafeName: opts.CafeName,
                Version: AssemblyVersion,
                ServerTimeUtc: timeProvider.GetUtcNow(),
                DatabaseProvider: DatabaseHealthCheck.ResolveDatabaseProviderName(db),
                UptimeSeconds: uptime.GetUptimeSeconds(),
                OfflinePolicy: opts.OfflinePolicy.ToString(),
                RecoveryWindowMinutes: opts.RecoveryWindowMinutes,
                OfflineGraceMinutes: opts.OfflineGraceMinutes);

            return Results.Ok(response);
        })
        .RequireAuthorization(AuthConstants.CanManagePolicy)
        .WithName("GetSystemInfo")
        .WithTags("System")
        .Produces<SystemInfoResponse>(StatusCodes.Status200OK);

        return endpoints;
    }

    private static Task WriteHealthResponseAsync(HttpContext context, HealthReport report)
    {
        var timeProvider = context.RequestServices.GetRequiredService<TimeProvider>();
        var uptime = context.RequestServices.GetRequiredService<ServerUptime>();

        context.Response.ContentType = "application/json; charset=utf-8";

        var payload = new
        {
            status = report.Status.ToString(),
            uptimeSeconds = uptime.GetUptimeSeconds(),
            startedAtUtc = uptime.StartedAtUtc,
            serverTimeUtc = timeProvider.GetUtcNow(),
            checks = report.Entries.ToDictionary(
                entry => entry.Key,
                entry => new
                {
                    status = entry.Value.Status.ToString(),
                    description = entry.Value.Description,
                    provider = entry.Value.Data.TryGetValue("provider", out var provider) ? provider : null,
                }),
        };

        return context.Response.WriteAsync(
            JsonSerializer.Serialize(payload, JsonSerializerOptions.Web),
            context.RequestAborted);
    }

    private static string ResolveVersion()
    {
        var assembly = typeof(SystemEndpoints).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            var plusIndex = informational.IndexOf('+', StringComparison.Ordinal);
            return plusIndex > 0 ? informational[..plusIndex] : informational;
        }

        return assembly.GetName().Version?.ToString(3) ?? "1.0.0";
    }
}
