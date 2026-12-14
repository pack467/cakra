using Microsoft.EntityFrameworkCore;
using Server.Data;
using Shared;
using Shared.Protocol;

namespace Server.Api.Modules.Sessions;

public interface ISessionHeartbeatService
{
    Task<SessionInfo?> RecordHeartbeatAsync(
        Guid deviceId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default);
}

public sealed class SessionHeartbeatService : ISessionHeartbeatService
{
    private readonly BillingDbContext db;

    public SessionHeartbeatService(BillingDbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        this.db = db;
    }

    public async Task<SessionInfo?> RecordHeartbeatAsync(
        Guid deviceId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default)
    {
        var activeSession = await db.Sessions
            .Where(s => s.DeviceId == deviceId
                && (s.Status == SessionStatus.Active
                    || s.Status == SessionStatus.Paused
                    || s.Status == SessionStatus.Recovering))
            .OrderByDescending(s => s.StartedAt)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (activeSession is null)
        {
            return null;
        }

        activeSession.LastSeenAt = nowUtc;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return new SessionInfo(
            SessionId: activeSession.Id,
            StartedAt: activeSession.StartedAt,
            RemainingSeconds: null,
            BalanceRupiah: null,
            MemberName: null);
    }
}
