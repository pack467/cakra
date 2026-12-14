using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Server.Data;
using Shared;

namespace Server.Api.Modules.Devices;

public sealed class SignalRDeviceSessionTerminator : IDeviceSessionTerminator
{
    private readonly ConnectionRegistry registry;
    private readonly IDashboardNotifier dashboardNotifier;
    private readonly IServiceScopeFactory scopeFactory;
    private readonly TimeProvider timeProvider;

    public SignalRDeviceSessionTerminator(
        ConnectionRegistry registry,
        IDashboardNotifier dashboardNotifier,
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(dashboardNotifier);
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(timeProvider);

        this.registry = registry;
        this.dashboardNotifier = dashboardNotifier;
        this.scopeFactory = scopeFactory;
        this.timeProvider = timeProvider;
    }

    public async Task DisconnectDeviceAsync(
        Guid deviceId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        registry.AbortAndRemove(deviceId);

        string deviceName = deviceId.ToString("D");
        DateTimeOffset? lastSeenAt = null;

        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetService<BillingDbContext>();
            if (db is not null)
            {
                var info = await db.Devices
                    .AsNoTracking()
                    .Where(d => d.Id == deviceId)
                    .Select(d => new { d.Name, d.LastSeenAt })
                    .SingleOrDefaultAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (info is not null)
                {
                    deviceName = info.Name;
                    lastSeenAt = info.LastSeenAt;
                }
            }
        }

        await dashboardNotifier.NotifyDeviceStatusChangedAsync(
            new DeviceStatusChangedEvent(
                DeviceId: deviceId,
                DeviceName: deviceName,
                Status: DeviceStatus.Offline,
                LastSeenAtUtc: lastSeenAt,
                OccurredAtUtc: timeProvider.GetUtcNow()),
            cancellationToken).ConfigureAwait(false);
    }
}
