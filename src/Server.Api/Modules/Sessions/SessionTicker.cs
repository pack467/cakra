using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Server.Api.Configuration;
using Server.Api.Modules.Devices;
using Server.Core.Sessions;
using Server.Data;
using Shared;
using Shared.Protocol;

namespace Server.Api.Modules.Sessions;

public sealed record SessionTickSummary(
    int WarningsSent,
    int ExpiredClosed,
    int PowerLossClosed);

public sealed partial class SessionTicker : BackgroundService
{
    public static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(5);

    private readonly IServiceScopeFactory scopeFactory;
    private readonly ICommandDispatcher commandDispatcher;
    private readonly IDashboardNotifier dashboardNotifier;
    private readonly ServerOptions serverOptions;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<SessionTicker> logger;

    public SessionTicker(
        IServiceScopeFactory scopeFactory,
        ICommandDispatcher commandDispatcher,
        IDashboardNotifier dashboardNotifier,
        IOptions<ServerOptions> serverOptions,
        TimeProvider timeProvider,
        ILogger<SessionTicker> logger)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(commandDispatcher);
        ArgumentNullException.ThrowIfNull(dashboardNotifier);
        ArgumentNullException.ThrowIfNull(serverOptions);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        this.scopeFactory = scopeFactory;
        this.commandDispatcher = commandDispatcher;
        this.dashboardNotifier = dashboardNotifier;
        this.serverOptions = serverOptions.Value;
        this.timeProvider = timeProvider;
        this.logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TickInterval, timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    _ = await TickOnceAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    LogTickFailed(ex);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal graceful shutdown.
        }
    }

    public async Task<SessionTickSummary> TickOnceAsync(CancellationToken cancellationToken = default)
    {
        var nowUtc = timeProvider.GetUtcNow();
        var recoveryWindow = TimeSpan.FromMinutes(serverOptions.RecoveryWindowMinutes);
        var warningsSent = 0;
        var expiredClosed = 0;
        var powerLossClosed = 0;

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetService<BillingDbContext>();
        var sessionService = scope.ServiceProvider.GetService<ISessionService>();
        if (db is null || sessionService is null)
        {
            return new SessionTickSummary(0, 0, 0);
        }

        var openSessions = await db.Sessions
            .Include(s => s.Segments)
            .Where(s => s.Status == SessionStatus.Active || s.Status == SessionStatus.Recovering)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var session in openSessions)
        {
            if (session.Status == SessionStatus.Recovering)
            {
                if ((nowUtc - session.LastSeenAt) > recoveryWindow)
                {
                    await sessionService.EndSessionAsync(
                        session.Id,
                        SessionEndReason.PowerLoss,
                        actor: "system:recovery",
                        operatorId: null,
                        explicitEndedAtUtc: session.LastSeenAt,
                        dispatchCommandsInBackground: false,
                        cancellationToken: cancellationToken).ConfigureAwait(false);
                    powerLossClosed++;
                }

                continue;
            }

            if (session.Type == SessionType.PostpaidGuest)
            {
                continue;
            }

            var metrics = await sessionService
                .ComputeLiveMetricsAsync(session, nowUtc, cancellationToken)
                .ConfigureAwait(false);

            if (!metrics.RemainingSeconds.HasValue)
            {
                continue;
            }

            if (metrics.RemainingSeconds.Value <= 0)
            {
                await sessionService.EndSessionAsync(
                    session.Id,
                    SessionEndReason.Expired,
                    actor: "system:ticker",
                    operatorId: null,
                    explicitEndedAtUtc: nowUtc,
                    dispatchCommandsInBackground: false,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                expiredClosed++;
                continue;
            }

            if (metrics.RemainingSeconds.Value <= SessionService.OneMinuteWarningThresholdSeconds
                && !session.OneMinuteWarningSent)
            {
                session.TenMinuteWarningSent = true;
                session.OneMinuteWarningSent = true;
                await SendExpirationWarningAsync(
                    db,
                    session.DeviceId,
                    "Sisa waktu Anda kurang dari 1 menit.",
                    nowUtc,
                    cancellationToken).ConfigureAwait(false);
                warningsSent++;
            }
            else if (metrics.RemainingSeconds.Value <= SessionService.TenMinuteWarningThresholdSeconds
                && !session.TenMinuteWarningSent)
            {
                session.TenMinuteWarningSent = true;
                await SendExpirationWarningAsync(
                    db,
                    session.DeviceId,
                    "Sisa waktu Anda kurang dari 10 menit.",
                    nowUtc,
                    cancellationToken).ConfigureAwait(false);
                warningsSent++;
            }
        }

        if (warningsSent > 0 || expiredClosed > 0 || powerLossClosed > 0)
        {
            LogTickProcessed(warningsSent, expiredClosed, powerLossClosed);
        }

        return new SessionTickSummary(warningsSent, expiredClosed, powerLossClosed);
    }

    private async Task SendExpirationWarningAsync(
        BillingDbContext db,
        Guid deviceId,
        string warningText,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var device = await db.Devices
            .SingleOrDefaultAsync(d => d.Id == deviceId, cancellationToken)
            .ConfigureAwait(false);

        var statusChanged = false;
        if (device is not null && device.Status != DeviceStatus.Tamper && device.Status != DeviceStatus.Expiring)
        {
            device.Status = DeviceStatus.Expiring;
            statusChanged = true;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        await commandDispatcher
            .SendAsync(deviceId, new Message(Guid.CreateVersion7(), nowUtc, warningText), cancellationToken)
            .ConfigureAwait(false);

        if (statusChanged && device is not null)
        {
            await dashboardNotifier.NotifyDeviceStatusChangedAsync(
                new DeviceStatusChangedEvent(device.Id, device.Name, device.Status, device.LastSeenAt, nowUtc),
                cancellationToken).ConfigureAwait(false);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "SessionTicker processed tick: Warnings={Warnings}, Expired={Expired}, PowerLoss={PowerLoss}.")]
    private partial void LogTickProcessed(int warnings, int expired, int powerLoss);

    [LoggerMessage(Level = LogLevel.Warning, Message = "SessionTicker encountered an error during tick.")]
    private partial void LogTickFailed(Exception exception);
}
