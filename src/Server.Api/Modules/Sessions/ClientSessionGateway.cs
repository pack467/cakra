using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Server.Api.Modules.Audit;
using Server.Api.Modules.Members;
using Server.Api.Modules.Pricing;
using Server.Core.Sessions;
using Server.Data;
using Shared;
using ClientLoginRequest = Shared.Protocol.LoginRequest;

namespace Server.Api.Modules.Sessions;

public interface IClientSessionGateway
{
    Task HandleDeviceHelloAsync(Guid deviceId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);

    Task HandleLoginRequestAsync(Guid deviceId, ClientLoginRequest request, CancellationToken cancellationToken = default);

    Task HandleLogoutRequestAsync(Guid deviceId, CancellationToken cancellationToken = default);
}

public sealed class ClientSessionGateway : IClientSessionGateway
{
    private readonly BillingDbContext db;
    private readonly ISessionService sessionService;
    private readonly IWalletService walletService;
    private readonly MemberPinRateLimiter rateLimiter;
    private readonly IAuditLogger auditLogger;

    public ClientSessionGateway(
        BillingDbContext db,
        ISessionService sessionService,
        IWalletService walletService,
        MemberPinRateLimiter rateLimiter,
        IAuditLogger auditLogger)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(sessionService);
        ArgumentNullException.ThrowIfNull(walletService);
        ArgumentNullException.ThrowIfNull(rateLimiter);
        ArgumentNullException.ThrowIfNull(auditLogger);

        this.db = db;
        this.sessionService = sessionService;
        this.walletService = walletService;
        this.rateLimiter = rateLimiter;
        this.auditLogger = auditLogger;
    }

    public async Task HandleDeviceHelloAsync(Guid deviceId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        _ = await sessionService
            .RecoverOrBuildSessionInfoAsync(deviceId, nowUtc, dispatchSessionStartOnRecover: true, cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task HandleLoginRequestAsync(Guid deviceId, ClientLoginRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var actor = $"device:{deviceId:D}";
        if (rateLimiter.IsRateLimited(deviceId))
        {
            await auditLogger.LogAsync(
                actor,
                "sessions.member_login_rate_limited",
                deviceId.ToString("D"),
                new { username = request.Username?.Trim().ToLowerInvariant() },
                cancellationToken).ConfigureAwait(false);

            throw new HubException("Terlalu banyak percobaan login. Coba lagi dalam 1 menit.");
        }

        var verification = await walletService
            .VerifyPinAsync(request.Username, request.Pin, cancellationToken)
            .ConfigureAwait(false);

        if (!verification.Succeeded || verification.Member is null)
        {
            var failures = rateLimiter.RecordFailure(deviceId);
            await auditLogger.LogAsync(
                actor,
                "sessions.member_login_failed",
                deviceId.ToString("D"),
                new
                {
                    username = request.Username?.Trim().ToLowerInvariant(),
                    reason = verification.FailureReason ?? "invalid_credentials",
                    recentFailureCount = failures,
                },
                cancellationToken).ConfigureAwait(false);

            var message = string.Equals(verification.FailureReason, "member_inactive", StringComparison.Ordinal)
                ? "Akun member sedang nonaktif."
                : "Username atau PIN salah.";
            throw new HubException(message);
        }

        try
        {
            _ = await sessionService
                .StartSessionAsync(
                    new StartSessionRequest(deviceId, SessionType.Member, MemberId: verification.Member.MemberId),
                    actor: $"member:{verification.Member.Username}",
                    operatorId: null,
                    dispatchCommandsInBackground: true,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);

            rateLimiter.Reset(deviceId);
        }
        catch (Exception ex) when (ex is SessionRuleException or SessionConflictException or SessionNotFoundException or PricingTariffUnavailableException)
        {
            await auditLogger.LogAsync(
                $"member:{verification.Member.Username}",
                "sessions.member_login_rejected",
                deviceId.ToString("D"),
                new { memberId = verification.Member.MemberId, reason = ex.Message },
                cancellationToken).ConfigureAwait(false);

            throw new HubException(ex.Message);
        }
    }

    public async Task HandleLogoutRequestAsync(Guid deviceId, CancellationToken cancellationToken = default)
    {
        var activeSession = await db.Sessions
            .AsNoTracking()
            .Where(s => s.DeviceId == deviceId && s.Status != SessionStatus.Closed)
            .OrderByDescending(s => s.StartedAt)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (activeSession is null)
        {
            throw new HubException("Tidak ada sesi aktif pada perangkat ini.");
        }

        if (activeSession.Type == SessionType.PostpaidGuest)
        {
            await auditLogger.LogAsync(
                $"device:{deviceId:D}",
                "sessions.client_logout_blocked_postpaid",
                activeSession.Id.ToString("D"),
                new { deviceId },
                cancellationToken).ConfigureAwait(false);

            throw new HubException("Hubungi kasir untuk menutup sesi pascabayar.");
        }

        var actor = activeSession.MemberId.HasValue
            ? $"member:{activeSession.MemberId.Value:D}"
            : $"device:{deviceId:D}";

        _ = await sessionService
            .EndSessionAsync(
                activeSession.Id,
                SessionEndReason.Logout,
                actor,
                operatorId: null,
                explicitEndedAtUtc: null,
                dispatchCommandsInBackground: true,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }
}
