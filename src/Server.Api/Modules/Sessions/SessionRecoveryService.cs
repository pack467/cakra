using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Server.Api.Modules.Audit;
using Server.Api.Modules.Members;
using Server.Api.Modules.Pricing;
using Server.Core.Sessions;
using Server.Data;
using Server.Pricing;
using Shared;

namespace Server.Api.Modules.Sessions;

public interface ISessionRecoveryService
{
    Task<int> MarkActiveSessionsRecoveringOnStartupAsync(CancellationToken cancellationToken = default);
}

public sealed partial class SessionRecoveryService : ISessionRecoveryService
{
    private readonly BillingDbContext db;
    private readonly IPricingEngine pricingEngine;
    private readonly IPricingContextLoader pricingLoader;
    private readonly IWalletService walletService;
    private readonly IAuditLogger auditLogger;
    private readonly ILogger<SessionRecoveryService> logger;

    public SessionRecoveryService(
        BillingDbContext db,
        IPricingEngine pricingEngine,
        IPricingContextLoader pricingLoader,
        IWalletService walletService,
        IAuditLogger auditLogger,
        ILogger<SessionRecoveryService> logger)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(pricingEngine);
        ArgumentNullException.ThrowIfNull(pricingLoader);
        ArgumentNullException.ThrowIfNull(walletService);
        ArgumentNullException.ThrowIfNull(auditLogger);
        ArgumentNullException.ThrowIfNull(logger);

        this.db = db;
        this.pricingEngine = pricingEngine;
        this.pricingLoader = pricingLoader;
        this.walletService = walletService;
        this.auditLogger = auditLogger;
        this.logger = logger;
    }

    public async Task<int> MarkActiveSessionsRecoveringOnStartupAsync(CancellationToken cancellationToken = default)
    {
        var activeSessions = await db.Sessions
            .Include(s => s.Segments)
            .Where(s => s.Status == SessionStatus.Active)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (activeSessions.Count == 0)
        {
            return 0;
        }

        foreach (var session in activeSessions)
        {
            var memberInfo = session.MemberId.HasValue
                ? await walletService.GetMemberInfoAsync(session.MemberId.Value, cancellationToken).ConfigureAwait(false)
                : null;

            // Close pre-outage active segment cleanly at last_seen_at so outage gap is excluded from billing.
            var openSegment = session.Segments
                .Where(s => !s.EndedAt.HasValue)
                .OrderByDescending(s => s.Sequence)
                .FirstOrDefault();

            if (openSegment is not null)
            {
                var segmentEnd = session.LastSeenAt >= openSegment.StartedAt
                    ? session.LastSeenAt
                    : openSegment.StartedAt;
                openSegment.EndedAt = segmentEnd;

                if (openSegment.IsBillable && segmentEnd > openSegment.StartedAt)
                {
                    var ctx = await pricingLoader
                        .TryBuildContextAsync(
                            openSegment.PricingProfileId,
                            openSegment.PcClass,
                            memberInfo?.LevelName,
                            memberInfo?.DiscountPercent ?? 0,
                            cancellationToken)
                        .ConfigureAwait(false);

                    if (ctx is not null)
                    {
                        try
                        {
                            openSegment.Charged = pricingEngine.Estimate(ctx, openSegment.StartedAt, segmentEnd).Total;
                        }
                        catch (InvalidOperationException)
                        {
                            openSegment.Charged = Money.Zero;
                            openSegment.Notes = "pricing_rule_missing_on_recovery_snapshot";
                            session.PricingAnomalyFlagged = true;
                        }
                    }
                    else
                    {
                        openSegment.Charged = Money.Zero;
                        openSegment.Notes = "pricing_profile_missing_on_recovery_snapshot";
                        session.PricingAnomalyFlagged = true;
                    }
                }
            }

            session.Status = SessionStatus.Recovering;
            auditLogger.Stage(
                "system:startup",
                "sessions.marked_recovering",
                session.Id.ToString("D"),
                new
                {
                    deviceId = session.DeviceId,
                    lastSeenAtUtc = session.LastSeenAt,
                });
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        LogMarkedRecovering(activeSessions.Count);
        return activeSessions.Count;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Marked {Count} active session(s) as Recovering on server startup.")]
    private partial void LogMarkedRecovering(int count);
}
