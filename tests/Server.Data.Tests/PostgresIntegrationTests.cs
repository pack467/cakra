using System.Diagnostics;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Server.Core.Audit;
using Server.Core.Auth;
using Server.Core.Devices;
using Server.Core.Members;
using Server.Core.Pos;
using Server.Core.Sessions;
using Server.Core.Shifts;
using Server.Data.Seeding;
using Shared;
using Testcontainers.PostgreSql;

namespace Server.Data.Tests;

internal sealed class DockerFactAttribute : FactAttribute
{
    private static readonly Lazy<bool> LinuxDockerAvailable = new(CheckLinuxDockerDaemon);

    public DockerFactAttribute()
    {
        if (!LinuxDockerAvailable.Value)
        {
            Skip = "Linux Docker daemon is not available (OSType != linux); PostgreSQL Testcontainers integration tests are skipped automatically.";
        }
    }

    internal static bool IsLinuxDockerDaemonOutput(int exitCode, string? standardOutput) =>
        exitCode == 0 && string.Equals(standardOutput?.Trim(), "linux", StringComparison.OrdinalIgnoreCase);

    private static bool CheckLinuxDockerDaemon()
    {
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "docker",
                    Arguments = "info --format \"{{.OSType}}\"",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                },
            };

            if (!process.Start())
            {
                return false;
            }

            var outputTask = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(3000))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }

                return false;
            }

            var output = outputTask.GetAwaiter().GetResult();
            return IsLinuxDockerDaemonOutput(process.ExitCode, output);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }
}

public sealed class PostgresModelTests
{
    [Fact]
    public void PostgresModelHasMigrationsSnakeCaseTablesNoBalanceColumnAndSqlSum()
    {
        var options = new DbContextOptionsBuilder<PostgresBillingDbContext>()
            .UseNpgsql("Host=localhost;Database=billing_design;Username=postgres;Password=postgres")
            .Options;

        using var db = new PostgresBillingDbContext(options);

        db.Database.GetMigrations().Should().NotBeEmpty();

        var entityTypes = db.Model.GetEntityTypes().ToList();
        entityTypes.Should().HaveCount(21);

        foreach (var entityType in entityTypes)
        {
            var tableName = entityType.GetTableName();
            tableName.Should().NotBeNullOrWhiteSpace();
            tableName.Should().Be(tableName!.ToLowerInvariant());

            foreach (var property in entityType.GetProperties())
            {
                var columnName = property.GetColumnName();
                columnName.Should().Be(columnName.ToLowerInvariant());
                columnName.Should().NotContainEquivalentOf("balance");
            }
        }

        var walletId = Guid.CreateVersion7();
        var sql = db.Database
            .SqlQuery<long>($"SELECT COALESCE(SUM(amount), 0) AS \"Value\" FROM ledger_entries WHERE wallet_id = {walletId}")
            .ToQueryString();
        sql.Should().ContainEquivalentOf("SUM(amount)");
        sql.Should().Contain("ledger_entries");

        var userEntity = db.Model.FindEntityType(typeof(User));
        userEntity.Should().NotBeNull();
        var userColumns = userEntity!.GetProperties().Select(p => p.GetColumnName()).ToList();
        userColumns.Should().Contain(["security_stamp", "two_factor_enabled", "pending_totp_secret_enc", "last_totp_time_step", "created_at"]);

        var deviceColumns = db.Model.FindEntityType(typeof(Device))!.GetProperties().Select(p => p.GetColumnName()).ToList();
        deviceColumns.Should().Contain(["hostname", "machine_fingerprint", "created_at", "revoked_at"]);

        var tokenColumns = db.Model.FindEntityType(typeof(PairingToken))!.GetProperties().Select(p => p.GetColumnName()).ToList();
        tokenColumns.Should().Contain(["max_uses", "used_count", "label", "default_group_id", "created_at", "created_by", "revoked_at"]);

        var commandColumns = db.Model.FindEntityType(typeof(DeviceCommand))!.GetProperties().Select(p => p.GetColumnName()).ToList();
        commandColumns.Should().Contain(["attempts", "error"]);
    }

    [Fact]
    public void PostgresIntegrationTestsCarryPostgresCategoryTraitForCiFiltering()
    {
        var traits = typeof(PostgresIntegrationTests)
            .GetCustomAttributesData()
            .Where(a => a.AttributeType == typeof(TraitAttribute))
            .Select(a => (
                Key: a.ConstructorArguments[0].Value as string,
                Value: a.ConstructorArguments[1].Value as string))
            .ToList();

        traits.Should().Contain(("Category", "Postgres"));
    }

    [Theory]
    [InlineData(0, "linux\n", true)]
    [InlineData(0, "LINUX\r\n", true)]
    [InlineData(0, "windows\r\n", false)]
    [InlineData(1, "linux\n", false)]
    [InlineData(0, "", false)]
    [InlineData(0, null, false)]
    public void DockerGuardAcceptsOnlyLinuxOsType(int exitCode, string? output, bool expected)
    {
        DockerFactAttribute.IsLinuxDockerDaemonOutput(exitCode, output).Should().Be(expected);
    }
}

[Trait("Category", "Postgres")]
public sealed class PostgresIntegrationTests
{
    [DockerFact]
    public async Task MigrationsSeedingAppendOnlyLedgerSumAndConcurrencyWorkOnPostgreSql()
    {
        await using var container = new PostgreSqlBuilder("postgres:17-alpine").Build();
        await container.StartAsync();

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Provider"] = DatabaseOptions.PostgresProvider,
                ["Database:ConnectionString"] = container.GetConnectionString(),
            })
            .Build();

        using var provider = new ServiceCollection().AddBillingData(configuration).BuildServiceProvider();

        Guid walletId;
        Guid productId;
        Guid sessionId;
        Guid shiftId;
        Guid ledgerId;
        Guid auditId;

        await using (var setupScope = provider.CreateAsyncScope())
        {
            var db = setupScope.ServiceProvider.GetRequiredService<BillingDbContext>();
            await db.Database.MigrateAsync();
            await BillingDataSeeder.SeedAsync(db);
            await BillingDataSeeder.SeedAsync(db);

            var defaultProfile = await db.PricingProfiles.Include(p => p.Rules).SingleAsync();
            defaultProfile.Rules.Should().HaveCount(2);
            (await db.DeviceGroups.CountAsync()).Should().Be(1);

            // Inserting a new rule after seeding advances the PostgreSQL bigint identity cleanly.
            var extraRule = new Server.Core.Pricing.PricingRuleEntry
            {
                ProfileId = defaultProfile.Id,
                Kind = "HourlyRate",
                ParamsJson = """{"pcClass":"Console","perHourRupiah":12000}""",
                Priority = 0,
            };
            db.PricingRules.Add(extraRule);

            var op = new User { Username = "pg_operator", PasswordHash = "hash", Role = UserRole.Operator };
            var device = new Device { Name = "PG-PC-01", Mac = "AA-00-00-00-00-01" };
            var member = new Member
            {
                Username = "pg_member",
                PinHash = "hash",
                Name = "PG Member",
                CreatedAt = new DateTimeOffset(2026, 12, 14, 20, 0, 0, TimeSpan.FromHours(7)),
            };
            var wallet = new Wallet { MemberId = member.Id, Currency = "IDR" };
            var product = new Product { Name = "Kopi", Price = Money.FromRupiah(6_000), Stock = 5 };
            var shift = new Shift
            {
                OperatorId = op.Id,
                OpenedAt = new DateTimeOffset(2026, 12, 14, 19, 0, 0, TimeSpan.FromHours(7)),
                OpeningCash = Money.FromRupiah(150_000),
            };
            var session = new Session
            {
                DeviceId = device.Id,
                MemberId = member.Id,
                StartedAt = new DateTimeOffset(2026, 12, 14, 20, 0, 0, TimeSpan.FromHours(7)),
                LastSeenAt = new DateTimeOffset(2026, 12, 14, 20, 10, 0, TimeSpan.FromHours(7)),
                Status = SessionStatus.Active,
            };

            db.Users.Add(op);
            db.Devices.Add(device);
            db.Members.Add(member);
            db.Wallets.Add(wallet);
            db.Products.Add(product);
            db.Shifts.Add(shift);
            db.Sessions.Add(session);
            await db.SaveChangesAsync();

            extraRule.Id.Should().BeGreaterThan(2);

            var topUp = new LedgerEntry
            {
                WalletId = wallet.Id,
                Amount = Money.FromRupiah(30_000),
                Kind = LedgerKind.TopUp,
                ShiftId = shift.Id,
                OperatorId = op.Id,
                CreatedAt = new DateTimeOffset(2026, 12, 14, 20, 5, 0, TimeSpan.FromHours(7)),
            };
            var charge = new LedgerEntry
            {
                WalletId = wallet.Id,
                Amount = Money.FromRupiah(-8_000),
                Kind = LedgerKind.SessionCharge,
                ShiftId = shift.Id,
                OperatorId = op.Id,
                CreatedAt = new DateTimeOffset(2026, 12, 14, 21, 5, 0, TimeSpan.FromHours(7)),
            };
            var audit = new AuditLog
            {
                Actor = "system",
                Action = "pg.test",
                Target = "wallet",
                DetailJson = "{}",
                CreatedAt = DateTimeOffset.UtcNow,
            };
            db.LedgerEntries.AddRange(topUp, charge);
            db.AuditLogs.Add(audit);
            await db.SaveChangesAsync();

            walletId = wallet.Id;
            productId = product.Id;
            sessionId = session.Id;
            shiftId = shift.Id;
            ledgerId = topUp.Id;
            auditId = audit.Id;
        }

        // Balance = SUM(amount), UTC normalization, and append-only enforcement on ledger & audit
        await using (var balanceScope = provider.CreateAsyncScope())
        {
            var db = balanceScope.ServiceProvider.GetRequiredService<BillingDbContext>();
            (await db.GetWalletBalanceAsync(walletId)).Should().Be(Money.FromRupiah(22_000));

            var savedSession = await db.Sessions.AsNoTracking().SingleAsync(s => s.Id == sessionId);
            savedSession.StartedAt.Offset.Should().Be(TimeSpan.Zero);

            var entry = await db.LedgerEntries.SingleAsync(e => e.Id == ledgerId);
            entry.Amount = Money.FromRupiah(1);
            await FluentActions.Awaiting(() => db.SaveChangesAsync()).Should().ThrowAsync<AppendOnlyViolationException>();

            await db.Entry(entry).ReloadAsync();
            db.LedgerEntries.Remove(entry);
            await FluentActions.Awaiting(() => db.SaveChangesAsync()).Should().ThrowAsync<AppendOnlyViolationException>();
            db.Entry(entry).State = EntityState.Unchanged;

            var audit = await db.AuditLogs.SingleAsync(a => a.Id == auditId);
            audit.Action = "tampered";
            await FluentActions.Awaiting(() => db.SaveChangesAsync()).Should().ThrowAsync<AppendOnlyViolationException>();

            await db.Entry(audit).ReloadAsync();
            db.AuditLogs.Remove(audit);
            await FluentActions.Awaiting(() => db.SaveChangesAsync()).Should().ThrowAsync<AppendOnlyViolationException>();
        }

        // Concurrency conflicts on Product, Session, and Shift
        await using (var scopeA = provider.CreateAsyncScope())
        await using (var scopeB = provider.CreateAsyncScope())
        {
            var dbA = scopeA.ServiceProvider.GetRequiredService<BillingDbContext>();
            var dbB = scopeB.ServiceProvider.GetRequiredService<BillingDbContext>();

            var productA = await dbA.Products.SingleAsync(p => p.Id == productId);
            var productB = await dbB.Products.SingleAsync(p => p.Id == productId);
            productA.Stock -= 1;
            await dbA.SaveChangesAsync();
            productB.Stock -= 1;
            await FluentActions.Awaiting(() => dbB.SaveChangesAsync()).Should().ThrowAsync<DbUpdateConcurrencyException>();
            dbB.Entry(productB).State = EntityState.Detached;

            var sessionA = await dbA.Sessions.SingleAsync(s => s.Id == sessionId);
            var sessionB = await dbB.Sessions.SingleAsync(s => s.Id == sessionId);
            sessionA.Status = SessionStatus.Closed;
            await dbA.SaveChangesAsync();
            sessionB.Status = SessionStatus.Paused;
            await FluentActions.Awaiting(() => dbB.SaveChangesAsync()).Should().ThrowAsync<DbUpdateConcurrencyException>();
            dbB.Entry(sessionB).State = EntityState.Detached;

            var shiftA = await dbA.Shifts.SingleAsync(s => s.Id == shiftId);
            var shiftB = await dbB.Shifts.SingleAsync(s => s.Id == shiftId);
            shiftA.ClosingCash = Money.FromRupiah(200_000);
            await dbA.SaveChangesAsync();
            shiftB.ClosingCash = Money.FromRupiah(190_000);
            await FluentActions.Awaiting(() => dbB.SaveChangesAsync()).Should().ThrowAsync<DbUpdateConcurrencyException>();
        }
    }
}
