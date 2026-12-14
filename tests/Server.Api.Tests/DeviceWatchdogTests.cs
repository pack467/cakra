using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Server.Api.Modules.Devices;
using Server.Core.Devices;
using Server.Data;
using Shared;

namespace Server.Api.Tests;

public sealed class DeviceWatchdogTests : IAsyncLifetime
{
    private readonly string tempDir;
    private readonly string connectionString;

    public DeviceWatchdogTests()
    {
        tempDir = Path.Combine(Path.GetTempPath(), "cakra-watchdog-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        connectionString = new SqliteConnectionStringBuilder { DataSource = Path.Combine(tempDir, "wd.db") }.ToString();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(tempDir))
        {
            try
            {
                Directory.Delete(tempDir, recursive: true);
            }
            catch (IOException)
            {
            }
        }

        return Task.CompletedTask;
    }

    [Fact]
    public async Task SweepMarksDevicesStaleAfterTwentySecondsOfflineAndNotifiesDashboardUsingFakeTimeProvider()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 22, 0, 0, TimeSpan.Zero));
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Provider"] = DatabaseOptions.SqliteProvider,
                ["Database:ConnectionString"] = connectionString,
            })
            .Build();

        using var registry = new ConnectionRegistry(clock);
        var notifier = new RecordingDashboardNotifier();

        var services = new ServiceCollection();
        services.AddBillingData(config);
        using var provider = services.BuildServiceProvider();

        Guid freshId;
        Guid staleId;
        await using (var setupScope = provider.CreateAsyncScope())
        {
            var db = setupScope.ServiceProvider.GetRequiredService<BillingDbContext>();
            await db.Database.MigrateAsync();

            var fresh = new Device
            {
                Name = "PC-FRESH",
                Mac = "AA:BB:CC:DD:EE:01",
                Status = DeviceStatus.InUse,
                LastSeenAt = clock.GetUtcNow(),
                CreatedAt = clock.GetUtcNow(),
            };
            var stale = new Device
            {
                Name = "PC-STALE",
                Mac = "AA:BB:CC:DD:EE:02",
                Status = DeviceStatus.Locked,
                LastSeenAt = clock.GetUtcNow().AddSeconds(-10),
                CreatedAt = clock.GetUtcNow(),
            };
            db.Devices.AddRange(fresh, stale);
            await db.SaveChangesAsync();
            freshId = fresh.Id;
            staleId = stale.Id;
        }

        var abortedStale = false;
        registry.Register(staleId, "conn-stale", () => abortedStale = true);

        using var watchdog = new DeviceWatchdog(
            provider.GetRequiredService<IServiceScopeFactory>(),
            registry,
            notifier,
            clock,
            NullLogger<DeviceWatchdog>.Instance);

        // Advance 11s: stale is now 21s old (>20s -> Offline), fresh is 11s old (<=20s -> stays InUse).
        clock.Advance(TimeSpan.FromSeconds(11));
        var marked = await watchdog.SweepOnceAsync();

        marked.Should().Be(1);
        abortedStale.Should().BeTrue();
        notifier.StatusEvents.Should().ContainSingle(e => e.DeviceId == staleId && e.Status == DeviceStatus.Offline);

        await using (var verifyScope = provider.CreateAsyncScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<BillingDbContext>();
            (await db.Devices.SingleAsync(d => d.Id == freshId)).Status.Should().Be(DeviceStatus.InUse);
            (await db.Devices.SingleAsync(d => d.Id == staleId)).Status.Should().Be(DeviceStatus.Offline);
        }
    }

    private sealed class RecordingDashboardNotifier : IDashboardNotifier
    {
        public List<DeviceStatusChangedEvent> StatusEvents { get; } = [];

        public Task NotifyDeviceStatusChangedAsync(DeviceStatusChangedEvent payload, CancellationToken cancellationToken = default)
        {
            StatusEvents.Add(payload);
            return Task.CompletedTask;
        }

        public Task NotifySessionChangedAsync(SessionChangedEvent payload, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task NotifyAlertRaisedAsync(AlertRaisedEvent payload, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }
}
