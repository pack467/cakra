using Microsoft.EntityFrameworkCore;
using Server.Core.Audit;
using Server.Core.Auth;
using Server.Core.Common;
using Server.Core.Devices;
using Server.Core.Members;
using Server.Core.Policies;
using Server.Core.Pos;
using Server.Core.Pricing;
using Server.Core.Sessions;
using Server.Core.Settings;
using Server.Core.Shifts;
using Server.Data.Converters;
using Shared;

namespace Server.Data;

public abstract class BillingDbContext : DbContext
{
    protected BillingDbContext(DbContextOptions options)
        : base(options)
    {
    }

    // Auth & Roles
    public DbSet<User> Users => Set<User>();

    // Settings
    public DbSet<Setting> Settings => Set<Setting>();

    // Devices
    public DbSet<Device> Devices => Set<Device>();

    public DbSet<DeviceGroup> DeviceGroups => Set<DeviceGroup>();

    public DbSet<PairingToken> PairingTokens => Set<PairingToken>();

    public DbSet<DeviceCommand> Commands => Set<DeviceCommand>();

    // Sessions
    public DbSet<Session> Sessions => Set<Session>();

    public DbSet<SessionSegment> SessionSegments => Set<SessionSegment>();

    // Pricing
    public DbSet<PricingProfile> PricingProfiles => Set<PricingProfile>();

    public DbSet<PricingRuleEntry> PricingRules => Set<PricingRuleEntry>();

    public DbSet<Coupon> Coupons => Set<Coupon>();

    // Members & Wallet
    public DbSet<MemberLevel> MemberLevels => Set<MemberLevel>();

    public DbSet<Member> Members => Set<Member>();

    public DbSet<Wallet> Wallets => Set<Wallet>();

    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();

    // POS & Inventory
    public DbSet<ProductCategory> ProductCategories => Set<ProductCategory>();

    public DbSet<Product> Products => Set<Product>();

    public DbSet<Sale> Sales => Set<Sale>();

    public DbSet<SaleItem> SaleItems => Set<SaleItem>();

    // Shifts & Cash
    public DbSet<Shift> Shifts => Set<Shift>();

    // Policies
    public DbSet<Policy> Policies => Set<Policy>();

    // Audit
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    public async Task<Money> GetWalletBalanceAsync(Guid walletId, CancellationToken cancellationToken = default)
    {
        var totalRupiah = await Database
            .SqlQuery<long>($"SELECT COALESCE(SUM(amount), 0) AS \"Value\" FROM ledger_entries WHERE wallet_id = {walletId}")
            .SingleAsync(cancellationToken)
            .ConfigureAwait(false);

        return Money.FromRupiah(totalRupiah);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnforceAppendOnlyAndVersioning();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        EnforceAppendOnlyAndVersioning();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);

        configurationBuilder.Properties<Money>().HaveConversion<MoneyToLongConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(BillingDbContext).Assembly);
    }

    private void EnforceAppendOnlyAndVersioning()
    {
        ChangeTracker.DetectChanges();

        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.Entity is LedgerEntry or AuditLog &&
                entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new AppendOnlyViolationException(
                    $"Entity '{entry.Entity.GetType().Name}' is append-only and cannot be {entry.State}.");
            }

            if (entry.Entity is IVersionedEntity versioned && entry.State == EntityState.Modified)
            {
                var versionProperty = entry.Property(nameof(IVersionedEntity.Version));
                var originalVersion = versionProperty.OriginalValue is int current ? current : 0;
                versioned.Version = checked(originalVersion + 1);
            }
        }
    }
}
