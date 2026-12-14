using System.Data;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Server.Core.Audit;
using Server.Core.Auth;
using Server.Core.Devices;
using Server.Core.Members;
using Server.Core.Pos;
using Server.Core.Pricing;
using Server.Core.Sessions;
using Server.Core.Shifts;
using Server.Data.Seeding;
using Server.Pricing;
using Shared;

namespace Server.Data.Tests;

public sealed class SqliteIntegrationTests : IAsyncLifetime
{
    private readonly string tempDir;
    private readonly string dbPath;
    private readonly string connectionString;

    public SqliteIntegrationTests()
    {
        tempDir = Path.Combine(Path.GetTempPath(), "billing-data-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        dbPath = Path.Combine(tempDir, "billing-test.db");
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
    public async Task MigrationsApplyCleanlyFromEmptyDatabaseWithAllSnakeCaseTablesAndNoBalanceColumn()
    {
        using var provider = BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();

        await db.Database.MigrateAsync();

        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync();
        }

        var tables = new List<string>();
        await using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%';";
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                tables.Add(reader.GetString(0));
            }
        }

        var expectedTables = new[]
        {
            "users",
            "settings",
            "devices",
            "device_groups",
            "pairing_tokens",
            "commands",
            "sessions",
            "session_segments",
            "pricing_profiles",
            "pricing_rules",
            "coupons",
            "member_levels",
            "members",
            "wallets",
            "ledger_entries",
            "product_categories",
            "products",
            "sales",
            "sale_items",
            "shifts",
            "policies",
            "audit_log",
        };

        tables.Should().Contain(expectedTables);

        foreach (var table in expectedTables)
        {
            await using var pragmaCmd = connection.CreateCommand();
            pragmaCmd.CommandText = $"PRAGMA table_info(\"{table}\");";
            await using var reader = await pragmaCmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var columnName = reader.GetString(1);
                columnName.Should().NotContainEquivalentOf(
                    "balance",
                    $"table '{table}' must not store a mutable balance column");
            }
        }
    }

    [Fact]
    public async Task SqliteConnectionEnablesWalForeignKeysAndBusyTimeoutPragmas()
    {
        using var provider = BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();

        await db.Database.MigrateAsync();

        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync();
        }

        (await ReadScalarStringAsync(connection, "PRAGMA journal_mode;")).Should().BeEquivalentTo("wal");
        (await ReadScalarLongAsync(connection, "PRAGMA foreign_keys;")).Should().Be(1);
        (await ReadScalarLongAsync(connection, "PRAGMA busy_timeout;")).Should().Be(5000);

        // Verify PRAGMA foreign_keys = ON actually rejects an invalid foreign key.
        db.Devices.Add(new Device
        {
            Name = "PC-Invalid-FK",
            Mac = "FF-FF-FF-FF-FF-01",
            GroupId = Guid.CreateVersion7(),
        });
        await FluentActions.Awaiting(() => db.SaveChangesAsync()).Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task SeederCreatesExpectedDefaultsAndIsIdempotent()
    {
        using var provider = BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();

        await db.Database.MigrateAsync();
        await BillingDataSeeder.SeedAsync(db);
        await BillingDataSeeder.SeedAsync(db);

        var levels = await db.MemberLevels.AsNoTracking().ToListAsync();
        levels.Should().ContainSingle(l =>
            l.Name == BillingDataSeeder.DefaultMemberLevelName && l.DiscountPercent == 0);

        var profiles = await db.PricingProfiles.Include(p => p.Rules).AsNoTracking().ToListAsync();
        var defaultProfile = profiles.Should().ContainSingle(p => p.Name == BillingDataSeeder.DefaultPricingProfileName).Subject;
        defaultProfile.Rules.Should().HaveCount(2);
        defaultProfile.Rules.Should().Contain(r => r.Kind == nameof(HourlyRate) && r.ParamsJson.Contains("\"Regular\"") && r.ParamsJson.Contains("5000"));
        defaultProfile.Rules.Should().Contain(r => r.Kind == nameof(HourlyRate) && r.ParamsJson.Contains("\"VIP\"") && r.ParamsJson.Contains("8000"));

        var groups = await db.DeviceGroups.AsNoTracking().ToListAsync();
        groups.Should().ContainSingle(g =>
            g.Name == BillingDataSeeder.DefaultDeviceGroupName
            && g.PcClass == PcClass.Regular
            && g.PricingProfileId == defaultProfile.Id);

        // Adding another pricing rule after seeding auto-generates a distinct long ID.
        var extraRule = new PricingRuleEntry
        {
            ProfileId = defaultProfile.Id,
            Kind = nameof(HourlyRate),
            ParamsJson = """{"pcClass":"Console","perHourRupiah":12000}""",
            Priority = 0,
        };
        db.PricingRules.Add(extraRule);
        await db.SaveChangesAsync();

        extraRule.Id.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task LedgerEntriesAreAppendOnlyForBothAsyncAndSyncSaves()
    {
        using var provider = BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        await db.Database.MigrateAsync();

        var (_, wallet) = await CreateMemberAndWalletAsync(db, "member_append");
        var entry = new LedgerEntry
        {
            WalletId = wallet.Id,
            Amount = Money.FromRupiah(25_000),
            Kind = LedgerKind.TopUp,
            CreatedAt = new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.FromHours(7)),
        };
        db.LedgerEntries.Add(entry);
        await db.SaveChangesAsync();

        // Update via SaveChangesAsync throws.
        entry.Amount = Money.FromRupiah(999_999);
        var asyncUpdate = async () => await db.SaveChangesAsync();
        await asyncUpdate.Should().ThrowAsync<AppendOnlyViolationException>();

        // Update via synchronous SaveChanges throws.
        var syncUpdate = () => db.SaveChanges();
        syncUpdate.Should().Throw<AppendOnlyViolationException>();

        await db.Entry(entry).ReloadAsync();

        // Delete via SaveChangesAsync and SaveChanges throws.
        db.LedgerEntries.Remove(entry);
        var asyncDelete = async () => await db.SaveChangesAsync();
        await asyncDelete.Should().ThrowAsync<AppendOnlyViolationException>();

        var syncDelete = () => db.SaveChanges();
        syncDelete.Should().Throw<AppendOnlyViolationException>();

        // Underlying DB row remains intact.
        await using var verifyScope = provider.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<BillingDbContext>();
        var saved = await verifyDb.LedgerEntries.SingleAsync(e => e.Id == entry.Id);
        saved.Amount.Should().Be(Money.FromRupiah(25_000));
    }

    [Fact]
    public async Task AuditLogsAreAppendOnlyForBothAsyncAndSyncSaves()
    {
        using var provider = BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        await db.Database.MigrateAsync();

        var log = new AuditLog
        {
            Actor = "owner",
            Action = "pricing.updated",
            Target = "Default",
            DetailJson = """{"old":5000,"new":6000}""",
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.AuditLogs.Add(log);
        await db.SaveChangesAsync();

        log.Action = "tampered";
        var asyncUpdate = async () => await db.SaveChangesAsync();
        await asyncUpdate.Should().ThrowAsync<AppendOnlyViolationException>();

        var syncUpdate = () => db.SaveChanges();
        syncUpdate.Should().Throw<AppendOnlyViolationException>();

        await db.Entry(log).ReloadAsync();

        db.AuditLogs.Remove(log);
        var asyncDelete = async () => await db.SaveChangesAsync();
        await asyncDelete.Should().ThrowAsync<AppendOnlyViolationException>();

        var syncDelete = () => db.SaveChanges();
        syncDelete.Should().Throw<AppendOnlyViolationException>();

        await using var verifyScope = provider.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<BillingDbContext>();
        var saved = await verifyDb.AuditLogs.SingleAsync(a => a.Id == log.Id);
        saved.Action.Should().Be("pricing.updated");
    }

    [Fact]
    public async Task WalletBalanceEqualsSumOfLedgerEntriesInSql()
    {
        using var provider = BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        await db.Database.MigrateAsync();

        var (_, walletA) = await CreateMemberAndWalletAsync(db, "alice");
        var (_, walletB) = await CreateMemberAndWalletAsync(db, "bob");

        // Empty wallet returns Money.Zero.
        (await db.GetWalletBalanceAsync(walletA.Id)).Should().Be(Money.Zero);

        var now = new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);
        db.LedgerEntries.AddRange(
            new LedgerEntry { WalletId = walletA.Id, Amount = Money.FromRupiah(50_000), Kind = LedgerKind.TopUp, CreatedAt = now },
            new LedgerEntry { WalletId = walletA.Id, Amount = Money.FromRupiah(5_000), Kind = LedgerKind.Bonus, CreatedAt = now.AddMinutes(1) },
            new LedgerEntry { WalletId = walletA.Id, Amount = Money.FromRupiah(-12_500), Kind = LedgerKind.SessionCharge, CreatedAt = now.AddMinutes(2) },
            new LedgerEntry { WalletId = walletA.Id, Amount = Money.FromRupiah(-7_500), Kind = LedgerKind.Purchase, CreatedAt = now.AddMinutes(3) },
            new LedgerEntry { WalletId = walletA.Id, Amount = Money.FromRupiah(2_500), Kind = LedgerKind.Reversal, CreatedAt = now.AddMinutes(4) },
            new LedgerEntry { WalletId = walletB.Id, Amount = Money.FromRupiah(100_000), Kind = LedgerKind.TopUp, CreatedAt = now });
        await db.SaveChangesAsync();

        (await db.GetWalletBalanceAsync(walletA.Id)).Should().Be(Money.FromRupiah(37_500));
        (await db.GetWalletBalanceAsync(walletB.Id)).Should().Be(Money.FromRupiah(100_000));

        // Verify raw SQLite SUM(amount) matches GetWalletBalanceAsync.
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync();
        }

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT SUM(amount) FROM ledger_entries WHERE wallet_id = $walletId;";
        var p = cmd.CreateParameter();
        p.ParameterName = "$walletId";
        p.Value = walletA.Id.ToString().ToUpperInvariant();
        cmd.Parameters.Add(p);
        var rawSum = Convert.ToInt64(await cmd.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
        rawSum.Should().Be(37_500);
    }

    [Fact]
    public async Task MoneyIsStoredAsIntegerAndDateTimeOffsetIsNormalizedToUtc()
    {
        using var provider = BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        await db.Database.MigrateAsync();

        var device = new Device { Name = "PC-01", Mac = "AA-BB-CC-DD-EE-01", Status = DeviceStatus.Locked };
        db.Devices.Add(device);

        var startedWib = new DateTimeOffset(2026, 12, 14, 20, 30, 0, TimeSpan.FromHours(7)); // 13:30 UTC
        var earlierUtc = new DateTimeOffset(2026, 12, 14, 13, 0, 0, TimeSpan.Zero);          // 13:00 UTC
        var laterEst = new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.FromHours(-5));    // 14:00 UTC

        var session1 = new Session
        {
            DeviceId = device.Id,
            StartedAt = startedWib,
            LastSeenAt = startedWib,
            Status = SessionStatus.Closed,
            Charged = Money.FromRupiah(15_500),
        };
        var session2 = new Session
        {
            DeviceId = device.Id,
            StartedAt = earlierUtc,
            LastSeenAt = earlierUtc,
            Status = SessionStatus.Closed,
            Charged = Money.FromRupiah(5_000),
        };
        var session3 = new Session
        {
            DeviceId = device.Id,
            StartedAt = laterEst,
            LastSeenAt = laterEst,
            Status = SessionStatus.Closed,
            Charged = Money.FromRupiah(20_000),
        };
        db.Sessions.AddRange(session1, session2, session3);
        await db.SaveChangesAsync();

        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync();
        }

        await using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "SELECT typeof(charged), charged, started_at FROM sessions WHERE charged = 15500;";
            await using var reader = await cmd.ExecuteReaderAsync();
            (await reader.ReadAsync()).Should().BeTrue();
            reader.GetString(0).Should().Be("integer");
            reader.GetInt64(1).Should().Be(15_500);
            reader.GetString(2).Should().Be("2026-12-14T13:30:00.0000000Z");
        }

        await using var readScope = provider.CreateAsyncScope();
        var readDb = readScope.ServiceProvider.GetRequiredService<BillingDbContext>();
        var ordered = await readDb.Sessions.OrderBy(s => s.StartedAt).ToListAsync();

        ordered.Select(s => s.Id).Should().Equal(session2.Id, session1.Id, session3.Id);
        ordered[1].StartedAt.Offset.Should().Be(TimeSpan.Zero);
        ordered[1].StartedAt.Should().Be(startedWib.ToUniversalTime());
        ordered[1].Charged.Should().Be(Money.FromRupiah(15_500));
    }

    [Fact]
    public async Task ConcurrencyConflictIsDetectedOnSessionProductAndShift()
    {
        using var provider = BuildServiceProvider();
        Guid sessionId;
        Guid productId;
        Guid shiftId;

        await using (var setupScope = provider.CreateAsyncScope())
        {
            var db = setupScope.ServiceProvider.GetRequiredService<BillingDbContext>();
            await db.Database.MigrateAsync();

            var op = new User { Username = "kasir1", PasswordHash = "hash", Role = UserRole.Operator };
            var device = new Device { Name = "PC-02", Mac = "AA-BB-CC-DD-EE-02" };
            db.Users.Add(op);
            db.Devices.Add(device);

            var session = new Session
            {
                DeviceId = device.Id,
                StartedAt = DateTimeOffset.UtcNow,
                LastSeenAt = DateTimeOffset.UtcNow,
                Status = SessionStatus.Active,
            };
            var product = new Product { Name = "Mie Instan", Price = Money.FromRupiah(8_000), Stock = 10 };
            var shift = new Shift
            {
                OperatorId = op.Id,
                OpenedAt = DateTimeOffset.UtcNow,
                OpeningCash = Money.FromRupiah(100_000),
            };
            db.Sessions.Add(session);
            db.Products.Add(product);
            db.Shifts.Add(shift);
            await db.SaveChangesAsync();

            sessionId = session.Id;
            productId = product.Id;
            shiftId = shift.Id;
        }

        // Session concurrency
        await using (var scopeA = provider.CreateAsyncScope())
        await using (var scopeB = provider.CreateAsyncScope())
        {
            var dbA = scopeA.ServiceProvider.GetRequiredService<BillingDbContext>();
            var dbB = scopeB.ServiceProvider.GetRequiredService<BillingDbContext>();

            var sessionA = await dbA.Sessions.SingleAsync(s => s.Id == sessionId);
            var sessionB = await dbB.Sessions.SingleAsync(s => s.Id == sessionId);

            sessionA.Status = SessionStatus.Closed;
            sessionA.Charged = Money.FromRupiah(5_000);
            await dbA.SaveChangesAsync();
            sessionA.Version.Should().Be(1);

            sessionB.Status = SessionStatus.Paused;
            var conflict = async () => await dbB.SaveChangesAsync();
            await conflict.Should().ThrowAsync<DbUpdateConcurrencyException>();
        }

        // Product (stock) concurrency
        await using (var scopeA = provider.CreateAsyncScope())
        await using (var scopeB = provider.CreateAsyncScope())
        {
            var dbA = scopeA.ServiceProvider.GetRequiredService<BillingDbContext>();
            var dbB = scopeB.ServiceProvider.GetRequiredService<BillingDbContext>();

            var productA = await dbA.Products.SingleAsync(p => p.Id == productId);
            var productB = await dbB.Products.SingleAsync(p => p.Id == productId);

            productA.Stock -= 1;
            await dbA.SaveChangesAsync();
            productA.Version.Should().Be(1);

            productB.Stock -= 2;
            var conflict = async () => await dbB.SaveChangesAsync();
            await conflict.Should().ThrowAsync<DbUpdateConcurrencyException>();
        }

        // Shift concurrency
        await using (var scopeA = provider.CreateAsyncScope())
        await using (var scopeB = provider.CreateAsyncScope())
        {
            var dbA = scopeA.ServiceProvider.GetRequiredService<BillingDbContext>();
            var dbB = scopeB.ServiceProvider.GetRequiredService<BillingDbContext>();

            var shiftA = await dbA.Shifts.SingleAsync(s => s.Id == shiftId);
            var shiftB = await dbB.Shifts.SingleAsync(s => s.Id == shiftId);

            shiftA.ClosingCash = Money.FromRupiah(250_000);
            shiftA.ClosedAt = DateTimeOffset.UtcNow;
            await dbA.SaveChangesAsync();
            shiftA.Version.Should().Be(1);

            shiftB.ClosingCash = Money.FromRupiah(240_000);
            var conflict = async () => await dbB.SaveChangesAsync();
            await conflict.Should().ThrowAsync<DbUpdateConcurrencyException>();
        }
    }

    [Fact]
    public async Task UniqueIndexesRejectDuplicateMacUsernameAndCouponCode()
    {
        using var provider = BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        await db.Database.MigrateAsync();

        db.Devices.Add(new Device { Name = "PC-A", Mac = "11-22-33-44-55-66" });
        db.Members.Add(new Member { Username = "budi", PinHash = "h", Name = "Budi", CreatedAt = DateTimeOffset.UtcNow });
        db.Coupons.Add(new Coupon { Code = "HEMAT10", RuleJson = "{}" });
        await db.SaveChangesAsync();

        await using (var s2 = provider.CreateAsyncScope())
        {
            var d2 = s2.ServiceProvider.GetRequiredService<BillingDbContext>();
            d2.Devices.Add(new Device { Name = "PC-B", Mac = "11-22-33-44-55-66" });
            await FluentActions.Awaiting(() => d2.SaveChangesAsync()).Should().ThrowAsync<DbUpdateException>();
        }

        await using (var s3 = provider.CreateAsyncScope())
        {
            var d3 = s3.ServiceProvider.GetRequiredService<BillingDbContext>();
            d3.Members.Add(new Member { Username = "budi", PinHash = "h2", Name = "Budi 2", CreatedAt = DateTimeOffset.UtcNow });
            await FluentActions.Awaiting(() => d3.SaveChangesAsync()).Should().ThrowAsync<DbUpdateException>();
        }

        await using (var s4 = provider.CreateAsyncScope())
        {
            var d4 = s4.ServiceProvider.GetRequiredService<BillingDbContext>();
            d4.Coupons.Add(new Coupon { Code = "HEMAT10", RuleJson = "{}" });
            await FluentActions.Awaiting(() => d4.SaveChangesAsync()).Should().ThrowAsync<DbUpdateException>();
        }
    }

    [Fact]
    public void DatabaseProviderConfigurationSelectsProviderAndValidatesInput()
    {
        var sqliteConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Provider"] = "Sqlite",
                ["Database:ConnectionString"] = connectionString,
            })
            .Build();

        using (var sqliteProvider = new ServiceCollection().AddBillingData(sqliteConfig).BuildServiceProvider())
        using (var scope = sqliteProvider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
            db.Should().BeOfType<SqliteBillingDbContext>();
            db.Database.GetMigrations().Should().NotBeEmpty();
        }

        var postgresConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Provider"] = "PostgreSQL",
                ["Database:ConnectionString"] = "Host=localhost;Database=billing_test;Username=postgres;Password=postgres",
            })
            .Build();

        using (var pgProvider = new ServiceCollection().AddBillingData(postgresConfig).BuildServiceProvider())
        using (var scope = pgProvider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
            db.Should().BeOfType<PostgresBillingDbContext>();
            db.Database.GetMigrations().Should().NotBeEmpty();
        }

        var missingPgConn = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Database:Provider"] = "PostgreSQL" })
            .Build();
        FluentActions.Invoking(() => new ServiceCollection().AddBillingData(missingPgConn))
            .Should().Throw<InvalidOperationException>();

        var unknownProvider = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Database:Provider"] = "UnsupportedDb" })
            .Build();
        FluentActions.Invoking(() => new ServiceCollection().AddBillingData(unknownProvider))
            .Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public async Task UserAuthColumnsPersistAndRoundTripViaMigrations()
    {
        using var provider = BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        await db.Database.MigrateAsync();

        var createdAt = new DateTimeOffset(2026, 12, 14, 14, 30, 0, TimeSpan.FromHours(7));
        var user = new User
        {
            Username = "owner_schema",
            PasswordHash = "pbkdf2-hash",
            Role = UserRole.Owner,
            TotpSecretEnc = "enc-active-secret",
            PendingTotpSecretEnc = "enc-pending-secret",
            TwoFactorEnabled = true,
            LastTotpTimeStep = 59_500_000L,
            SecurityStamp = "stamp-v1",
            IsActive = true,
            CreatedAt = createdAt,
        };

        db.Users.Add(user);
        await db.SaveChangesAsync();

        await using var verifyScope = provider.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<BillingDbContext>();
        var saved = await verifyDb.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id);

        saved.SecurityStamp.Should().Be("stamp-v1");
        saved.TwoFactorEnabled.Should().BeTrue();
        saved.PendingTotpSecretEnc.Should().Be("enc-pending-secret");
        saved.LastTotpTimeStep.Should().Be(59_500_000L);
        saved.CreatedAt.Offset.Should().Be(TimeSpan.Zero);
        saved.CreatedAt.Should().Be(createdAt.ToUniversalTime());
    }

    [Fact]
    public async Task DeviceAndPairingTokenStage07ColumnsPersistAndRoundTripViaMigrations()
    {
        using var provider = BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        await db.Database.MigrateAsync();

        var now = new DateTimeOffset(2026, 12, 14, 21, 0, 0, TimeSpan.FromHours(7));
        var group = new DeviceGroup { Name = "VIP-Schema", PcClass = PcClass.VIP };
        db.DeviceGroups.Add(group);

        var token = new PairingToken
        {
            TokenHash = "sha256-pairing-token-hash",
            MaxUses = 5,
            UsedCount = 1,
            Label = "Batch PC VIP",
            DefaultGroupId = group.Id,
            CreatedAt = now,
            CreatedBy = "owner",
            ExpiresAt = now.AddHours(24),
            UsedAt = now.AddMinutes(5),
        };
        var device = new Device
        {
            Name = "VIP-01",
            Hostname = "DESKTOP-VIP01",
            Mac = "AA:BB:CC:DD:EE:11",
            MachineFingerprint = "fp-machine-001",
            GroupId = group.Id,
            TokenHash = "sha256-device-secret-hash",
            CreatedAt = now,
            RevokedAt = now.AddHours(2),
        };
        db.PairingTokens.Add(token);
        db.Devices.Add(device);
        await db.SaveChangesAsync();

        await using var verifyScope = provider.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<BillingDbContext>();

        var savedToken = await verifyDb.PairingTokens.AsNoTracking().SingleAsync(t => t.Id == token.Id);
        savedToken.MaxUses.Should().Be(5);
        savedToken.UsedCount.Should().Be(1);
        savedToken.Label.Should().Be("Batch PC VIP");
        savedToken.DefaultGroupId.Should().Be(group.Id);
        savedToken.CreatedBy.Should().Be("owner");
        savedToken.CreatedAt.Offset.Should().Be(TimeSpan.Zero);
        savedToken.CreatedAt.Should().Be(now.ToUniversalTime());

        var savedDevice = await verifyDb.Devices.AsNoTracking().SingleAsync(d => d.Id == device.Id);
        savedDevice.Hostname.Should().Be("DESKTOP-VIP01");
        savedDevice.MachineFingerprint.Should().Be("fp-machine-001");
        savedDevice.CreatedAt.Offset.Should().Be(TimeSpan.Zero);
        savedDevice.RevokedAt.Should().Be(now.AddHours(2).ToUniversalTime());

        var cmd = new DeviceCommand
        {
            DeviceId = device.Id,
            Type = "Lock",
            PayloadJson = """{"$type":"Lock"}""",
            IssuedAt = now,
            AckedAt = now.AddSeconds(2),
            Status = CommandStatus.Failed,
            Attempts = 3,
            Error = "Timeout waiting for ack",
        };
        db.Commands.Add(cmd);
        await db.SaveChangesAsync();

        await using var cmdScope = provider.CreateAsyncScope();
        var cmdDb = cmdScope.ServiceProvider.GetRequiredService<BillingDbContext>();
        var savedCmd = await cmdDb.Commands.AsNoTracking().SingleAsync(c => c.Id == cmd.Id);
        savedCmd.Attempts.Should().Be(3);
        savedCmd.Error.Should().Be("Timeout waiting for ack");
    }

    [Fact]
    public async Task SessionPartialUniqueIndexesPreventDuplicateActiveSessionsAndPersistSegments()
    {
        using var provider = BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
        await db.Database.MigrateAsync();
        await BillingDataSeeder.SeedAsync(db);

        var now = new DateTimeOffset(2026, 12, 15, 1, 0, 0, TimeSpan.Zero);
        var deviceA = new Device
        {
            Name = "PC-A",
            GroupId = BillingDataSeeder.DefaultDeviceGroupId,
            Mac = "AA:BB:CC:DD:EE:A1",
            CreatedAt = now,
        };
        var deviceB = new Device
        {
            Name = "PC-B",
            GroupId = BillingDataSeeder.DefaultDeviceGroupId,
            Mac = "AA:BB:CC:DD:EE:B2",
            CreatedAt = now,
        };
        db.Devices.AddRange(deviceA, deviceB);
        await db.SaveChangesAsync();

        var (member, _) = await CreateMemberAndWalletAsync(db, "member01");

        var session1 = new Session
        {
            DeviceId = deviceA.Id,
            MemberId = member.Id,
            Type = SessionType.Member,
            PrepaidCredit = Money.Zero,
            StartedAt = now,
            LastSeenAt = now,
            Status = SessionStatus.Active,
        };
        session1.Segments.Add(new SessionSegment
        {
            SessionId = session1.Id,
            Sequence = 1,
            DeviceId = deviceA.Id,
            PcClass = Server.Pricing.PcClass.Regular,
            PricingProfileId = BillingDataSeeder.DefaultPricingProfileId,
            StartedAt = now,
            IsBillable = true,
            Kind = SessionSegmentKind.Active,
            Charged = Money.FromRupiah(2_500),
        });
        db.Sessions.Add(session1);
        await db.SaveChangesAsync();

        // Second active session on the same device must violate ix_sessions_active_device.
        await using (var dupDeviceScope = provider.CreateAsyncScope())
        {
            var dupDb = dupDeviceScope.ServiceProvider.GetRequiredService<BillingDbContext>();
            dupDb.Sessions.Add(new Session
            {
                DeviceId = deviceA.Id,
                Type = SessionType.PrepaidGuest,
                PrepaidCredit = Money.FromRupiah(5_000),
                StartedAt = now.AddSeconds(1),
                LastSeenAt = now.AddSeconds(1),
                Status = SessionStatus.Active,
            });
            await FluentActions.Awaiting(() => dupDb.SaveChangesAsync()).Should().ThrowAsync<DbUpdateException>();
        }

        // Second active session for the same member on another device must violate ix_sessions_active_member.
        await using (var dupMemberScope = provider.CreateAsyncScope())
        {
            var dupDb = dupMemberScope.ServiceProvider.GetRequiredService<BillingDbContext>();
            dupDb.Sessions.Add(new Session
            {
                DeviceId = deviceB.Id,
                MemberId = member.Id,
                Type = SessionType.Member,
                StartedAt = now.AddSeconds(1),
                LastSeenAt = now.AddSeconds(1),
                Status = SessionStatus.Recovering,
            });
            await FluentActions.Awaiting(() => dupDb.SaveChangesAsync()).Should().ThrowAsync<DbUpdateException>();
        }

        // Closing session1 allows starting a new active session on deviceA and for the same member.
        session1.Status = SessionStatus.Closed;
        session1.EndedAt = now.AddMinutes(30);
        session1.EndReason = SessionEndReason.Logout;
        session1.Charged = Money.FromRupiah(2_500);
        await db.SaveChangesAsync();

        var session2 = new Session
        {
            DeviceId = deviceA.Id,
            MemberId = member.Id,
            Type = SessionType.Member,
            StartedAt = now.AddMinutes(31),
            LastSeenAt = now.AddMinutes(31),
            Status = SessionStatus.Active,
        };
        db.Sessions.Add(session2);
        await db.SaveChangesAsync();

        await using var verifyScope = provider.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<BillingDbContext>();
        var persisted = await verifyDb.Sessions
            .Include(s => s.Segments)
            .AsNoTracking()
            .SingleAsync(s => s.Id == session1.Id);
        persisted.EndReason.Should().Be(SessionEndReason.Logout);
        persisted.Segments.Should().ContainSingle(seg => seg.Sequence == 1 && seg.Charged == Money.FromRupiah(2_500));
    }

    private ServiceProvider BuildServiceProvider()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Provider"] = DatabaseOptions.SqliteProvider,
                ["Database:ConnectionString"] = connectionString,
            })
            .Build();

        var services = new ServiceCollection();
        services.AddBillingData(configuration);
        return services.BuildServiceProvider();
    }

    private static async Task<(Member Member, Wallet Wallet)> CreateMemberAndWalletAsync(
        BillingDbContext db,
        string username)
    {
        var member = new Member
        {
            Username = username,
            PinHash = "hashed-pin",
            Name = username,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        var wallet = new Wallet
        {
            MemberId = member.Id,
            Currency = "IDR",
        };
        db.Members.Add(member);
        db.Wallets.Add(wallet);
        await db.SaveChangesAsync();
        return (member, wallet);
    }

    private static async Task<string> ReadScalarStringAsync(System.Data.Common.DbConnection connection, string sql)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        var result = await cmd.ExecuteScalarAsync();
        return Convert.ToString(result, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static async Task<long> ReadScalarLongAsync(System.Data.Common.DbConnection connection, string sql)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        var result = await cmd.ExecuteScalarAsync();
        return Convert.ToInt64(result, System.Globalization.CultureInfo.InvariantCulture);
    }
}
