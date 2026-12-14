using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Server.Data;
using Shared;

namespace Server.Api.Modules.Devices;

public sealed partial class DeviceWatchdog : BackgroundService
{
    public static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan OfflineThreshold = TimeSpan.FromSeconds(20);

    private readonly IServiceScopeFactory scopeFactory;
    private readonly ConnectionRegistry registry;
    private readonly IDashboardNotifier dashboardNotifier;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<DeviceWatchdog> logger;

    public DeviceWatchdog(
        IServiceScopeFactory scopeFactory,
        ConnectionRegistry registry,
        IDashboardNotifier dashboardNotifier,
        TimeProvider timeProvider,
        ILogger<DeviceWatchdog> logger)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(dashboardNotifier);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        this.scopeFactory = scopeFactory;
        this.registry = registry;
        this.dashboardNotifier = dashboardNotifier;
        this.timeProvider = timeProvider;
        this.logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(SweepInterval, timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    await SweepOnceAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    LogWatchdogSweepFailed(ex);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal graceful shutdown.
        }
    }

    public async Task<int> SweepOnceAsync(CancellationToken cancellationToken = default)
    {
        var nowUtc = timeProvider.GetUtcNow();
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetService<BillingDbContext>();
        if (db is null)
        {
            return 0;
        }

        var activeDevices = await db.Devices
            .Where(d => d.Status != DeviceStatus.Offline)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var staleDevices = activeDevices
            .Where(d => !d.LastSeenAt.HasValue || (nowUtc - d.LastSeenAt.Value) > OfflineThreshold)
            .ToList();

        if (staleDevices.Count == 0)
        {
            return 0;
        }

        foreach (var device in staleDevices)
        {
            device.Status = DeviceStatus.Offline;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        foreach (var device in staleDevices)
        {
            registry.AbortAndRemove(device.Id);
            await dashboardNotifier.NotifyDeviceStatusChangedAsync(
                new DeviceStatusChangedEvent(
                    DeviceId: device.Id,
                    DeviceName: device.Name,
                    Status: DeviceStatus.Offline,
                    LastSeenAtUtc: device.LastSeenAt,
                    OccurredAtUtc: nowUtc),
                cancellationToken).ConfigureAwait(false);
        }

        LogMarkedStaleDevicesOffline(staleDevices.Count);
        return staleDevices.Count;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "DeviceWatchdog marked {Count} stale device(s) offline.")]
    private partial void LogMarkedStaleDevicesOffline(int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "DeviceWatchdog sweep encountered an error.")]
    private partial void LogWatchdogSweepFailed(Exception exception);
}
