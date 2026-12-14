using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Server.Api.Configuration;
using Server.Data;
using Server.Data.Seeding;

namespace Server.Api.Infrastructure;

public sealed record DatabaseInitializationResult(
    int AppliedMigrationsCount,
    string? BackupFilePath,
    bool Seeded);

public sealed partial class DatabaseStartupInitializer
{
    private readonly BillingDbContext db;
    private readonly ServerOptions options;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<DatabaseStartupInitializer> logger;

    public DatabaseStartupInitializer(
        BillingDbContext db,
        IOptions<ServerOptions> options,
        TimeProvider timeProvider,
        ILogger<DatabaseStartupInitializer> logger)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        this.db = db;
        this.options = options.Value;
        this.timeProvider = timeProvider;
        this.logger = logger;
    }

    public async Task<DatabaseInitializationResult> InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (!options.AutoMigrate)
        {
            return new DatabaseInitializationResult(0, null, false);
        }

        string? backupPath = null;
        var pendingMigrations = (await db.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false)).ToList();

        if (pendingMigrations.Count > 0)
        {
            if (db.Database.IsSqlite())
            {
                backupPath = await BackupSqliteDatabaseIfExistsAsync(cancellationToken).ConfigureAwait(false);
            }

            LogApplyingMigrations(pendingMigrations.Count);
            await db.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
        }

        var seeded = false;
        if (options.SeedDefaultData)
        {
            await BillingDataSeeder.SeedAsync(db, cancellationToken).ConfigureAwait(false);
            seeded = true;
        }

        return new DatabaseInitializationResult(pendingMigrations.Count, backupPath, seeded);
    }

    private async Task<string?> BackupSqliteDatabaseIfExistsAsync(CancellationToken cancellationToken)
    {
        var rawConnectionString = db.Database.GetConnectionString();
        if (string.IsNullOrWhiteSpace(rawConnectionString))
        {
            return null;
        }

        var builder = new SqliteConnectionStringBuilder(rawConnectionString);
        if (string.IsNullOrWhiteSpace(builder.DataSource)
            || string.Equals(builder.DataSource, ":memory:", StringComparison.OrdinalIgnoreCase)
            || builder.Mode == SqliteOpenMode.Memory)
        {
            return null;
        }

        var sourcePath = Path.GetFullPath(builder.DataSource);
        if (!File.Exists(sourcePath) || new FileInfo(sourcePath).Length == 0)
        {
            return null;
        }

        var directory = Path.GetDirectoryName(sourcePath) ?? AppContext.BaseDirectory;
        var backupDirectory = Path.Combine(directory, "backups");
        Directory.CreateDirectory(backupDirectory);

        var timestamp = timeProvider.GetUtcNow().ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var fileName = Path.GetFileNameWithoutExtension(sourcePath);
        var extension = Path.GetExtension(sourcePath);
        var backupPath = Path.Combine(backupDirectory, $"{fileName}.pre-migration-{timestamp}{extension}");

        var sourceConnBuilder = new SqliteConnectionStringBuilder
        {
            DataSource = sourcePath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        };
        var destConnBuilder = new SqliteConnectionStringBuilder
        {
            DataSource = backupPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        };

        await using var sourceConnection = new SqliteConnection(sourceConnBuilder.ToString());
        await using var destConnection = new SqliteConnection(destConnBuilder.ToString());
        await sourceConnection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await destConnection.OpenAsync(cancellationToken).ConfigureAwait(false);

        sourceConnection.BackupDatabase(destConnection);
        LogSqliteBackupCreated(backupPath);
        return backupPath;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Applying {PendingCount} pending EF Core migration(s).")]
    private partial void LogApplyingMigrations(int pendingCount);

    [LoggerMessage(Level = LogLevel.Information, Message = "Created pre-migration SQLite backup at {BackupPath}.")]
    private partial void LogSqliteBackupCreated(string backupPath);
}
