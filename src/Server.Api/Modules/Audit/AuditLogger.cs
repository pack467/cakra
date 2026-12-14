using System.Text.Json;
using Server.Core.Audit;
using Server.Data;

namespace Server.Api.Modules.Audit;

public sealed class AuditLogger : IAuditLogger
{
    private readonly BillingDbContext db;
    private readonly TimeProvider timeProvider;

    public AuditLogger(BillingDbContext db, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(timeProvider);

        this.db = db;
        this.timeProvider = timeProvider;
    }

    public void Stage(string actor, string action, string target, object? detail = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(action);
        ArgumentException.ThrowIfNullOrWhiteSpace(target);

        var entry = new AuditLog
        {
            Actor = Truncate(actor.Trim(), 128),
            Action = Truncate(action.Trim(), 128),
            Target = Truncate(target.Trim(), 256),
            DetailJson = detail is null ? "{}" : JsonSerializer.Serialize(detail, JsonSerializerOptions.Web),
            CreatedAt = timeProvider.GetUtcNow(),
        };

        db.AuditLogs.Add(entry);
    }

    public async Task LogAsync(
        string actor,
        string action,
        string target,
        object? detail = null,
        CancellationToken cancellationToken = default)
    {
        Stage(actor, action, target, detail);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}
