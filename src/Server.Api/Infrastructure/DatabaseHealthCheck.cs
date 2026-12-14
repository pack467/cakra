using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Server.Data;

namespace Server.Api.Infrastructure;

public sealed class DatabaseHealthCheck : IHealthCheck
{
    private readonly BillingDbContext db;

    public DatabaseHealthCheck(BillingDbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        this.db = db;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var provider = ResolveDatabaseProviderName(db);
        var data = new Dictionary<string, object>
        {
            ["provider"] = provider,
        };

        var canConnect = await db.Database.CanConnectAsync(cancellationToken).ConfigureAwait(false);
        return canConnect
            ? HealthCheckResult.Healthy("Database connection is healthy.", data)
            : HealthCheckResult.Unhealthy("Unable to connect to database.", data: data);
    }

    public static string ResolveDatabaseProviderName(BillingDbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);

        if (db.Database.IsSqlite())
        {
            return DatabaseOptions.SqliteProvider;
        }

        if (db.Database.IsNpgsql())
        {
            return DatabaseOptions.PostgresProvider;
        }

        return db.Database.ProviderName ?? "Unknown";
    }
}
