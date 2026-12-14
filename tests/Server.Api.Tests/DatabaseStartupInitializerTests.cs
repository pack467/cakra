using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Server.Api.Configuration;
using Server.Api.Infrastructure;
using Server.Data;
using Server.Data.Seeding;

namespace Server.Api.Tests;

public sealed class DatabaseStartupInitializerTests : IAsyncLifetime
{
    private readonly string tempDir;
    private readonly string dbPath;
    private readonly string connectionString;

    public DatabaseStartupInitializerTests()
    {
        tempDir = Path.Combine(Path.GetTempPath(), "cakra-api-init-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        dbPath = Path.Combine(tempDir, "billing.db");
        connectionString = new SqliteConnectionStringBuilder { DataSource = dbPath }.ToString();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(tempDir))
        {
            Directory.Delete(tempDir, recursive: true);
        }

        return Task.CompletedTask;
    }

    [Fact]
    public async Task MigratesEmptySqliteDatabaseAndSeedsDefaultsWithoutCreatingBackup()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 13, 0, 0, TimeSpan.Zero));
        using var provider = BuildProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();

        var initializer = new DatabaseStartupInitializer(
            db,
            Options.Create(new ServerOptions()),
            clock,
            NullLogger<DatabaseStartupInitializer>.Instance);

        var result = await initializer.InitializeAsync();

        result.AppliedMigrationsCount.Should().BeGreaterThan(0);
        result.BackupFilePath.Should().BeNull();
        result.Seeded.Should().BeTrue();
        (await db.PricingProfiles.CountAsync()).Should().Be(1);
        (await db.DeviceGroups.SingleAsync()).Name.Should().Be(BillingDataSeeder.DefaultDeviceGroupName);
    }

    [Fact]
    public async Task BacksUpExistingSqliteDatabaseBeforeApplyingPendingMigrationsUsingTimeProvider()
    {
        // Create a pre-existing non-empty SQLite database before any EF migrations are applied.
        await using (var seedConn = new SqliteConnection(connectionString))
        {
            await seedConn.OpenAsync();
            await using var cmd = seedConn.CreateCommand();
            cmd.CommandText = "CREATE TABLE pre_existing_marker (id INTEGER PRIMARY KEY, label TEXT NOT NULL); INSERT INTO pre_existing_marker (id, label) VALUES (1, 'before-migration');";
            await cmd.ExecuteNonQueryAsync();
        }

        SqliteConnection.ClearAllPools();

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 15, 45, 30, TimeSpan.Zero));
        using var provider = BuildProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();

        var initializer = new DatabaseStartupInitializer(
            db,
            Options.Create(new ServerOptions()),
            clock,
            NullLogger<DatabaseStartupInitializer>.Instance);

        var result = await initializer.InitializeAsync();

        result.AppliedMigrationsCount.Should().BeGreaterThan(0);
        result.BackupFilePath.Should().NotBeNullOrWhiteSpace();
        Path.GetFileName(result.BackupFilePath!).Should().Be("billing.pre-migration-20261214T154530Z.db");
        File.Exists(result.BackupFilePath!).Should().BeTrue();

        // Backup contains the pre-migration table and does NOT contain post-migration EF tables.
        var backupConnStr = new SqliteConnectionStringBuilder { DataSource = result.BackupFilePath }.ToString();
        await using (var backupConn = new SqliteConnection(backupConnStr))
        {
            await backupConn.OpenAsync();
            await using var markerCmd = backupConn.CreateCommand();
            markerCmd.CommandText = "SELECT label FROM pre_existing_marker WHERE id = 1;";
            (await markerCmd.ExecuteScalarAsync()).Should().Be("before-migration");

            await using var devicesCmd = backupConn.CreateCommand();
            devicesCmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'devices';";
            Convert.ToInt64(await devicesCmd.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture)
                .Should().Be(0);
        }

        // Live database has migrated tables and seeded defaults.
        (await db.PricingProfiles.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task SecondRunWithNoPendingMigrationsIsIdempotentAndDoesNotCreateExtraBackups()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 16, 0, 0, TimeSpan.Zero));
        using var provider = BuildProvider();

        await using (var scope1 = provider.CreateAsyncScope())
        {
            var db = scope1.ServiceProvider.GetRequiredService<BillingDbContext>();
            var init1 = new DatabaseStartupInitializer(db, Options.Create(new ServerOptions()), clock, NullLogger<DatabaseStartupInitializer>.Instance);
            await init1.InitializeAsync();
        }

        clock.Advance(TimeSpan.FromMinutes(5));

        await using (var scope2 = provider.CreateAsyncScope())
        {
            var db = scope2.ServiceProvider.GetRequiredService<BillingDbContext>();
            var init2 = new DatabaseStartupInitializer(db, Options.Create(new ServerOptions()), clock, NullLogger<DatabaseStartupInitializer>.Instance);
            var secondResult = await init2.InitializeAsync();

            secondResult.AppliedMigrationsCount.Should().Be(0);
            secondResult.BackupFilePath.Should().BeNull();
            (await db.PricingProfiles.CountAsync()).Should().Be(1);
        }
    }

    private ServiceProvider BuildProvider()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Provider"] = DatabaseOptions.SqliteProvider,
                ["Database:ConnectionString"] = connectionString,
            })
            .Build();

        return new ServiceCollection().AddBillingData(config).BuildServiceProvider();
    }
}
