using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Server.Api.Modules.Audit;
using Server.Api.Modules.Members;
using Server.Api.Modules.Pricing;
using Server.Core.Devices;
using Server.Core.Members;
using Server.Core.Pricing;
using Server.Data;
using Server.Data.Seeding;
using Server.Pricing;
using Shared;

namespace Server.Api.Tests;

public sealed class PricingAndMembersPrimitivesTests
{
    [Fact]
    public void PricingRuleMapperMapsAllSupportedRuleKindsAndSkipsUnknown()
    {
        var hourly = PricingRuleMapper.TryMap(new PricingRuleEntry
        {
            Id = 1,
            Priority = 0,
            Kind = nameof(HourlyRate),
            ParamsJson = """{"pcClass":"Regular","perHourRupiah":5000}""",
        });
        hourly.Should().Be(new HourlyRate(1, 0, PcClass.Regular, Money.FromRupiah(5000)));

        var band = PricingRuleMapper.TryMap(new PricingRuleEntry
        {
            Id = 2,
            Priority = 10,
            Kind = nameof(TimeBand),
            ParamsJson = """{"name":"Malam","pcClass":"VIP","perHourRupiah":6000,"days":["Friday","Saturday"],"startsAt":"22:00","endsAt":"06:00"}""",
        }).Should().BeOfType<TimeBand>().Subject;
        band.Name.Should().Be("Malam");
        band.PcClass.Should().Be(PcClass.VIP);
        band.PerHour.Should().Be(Money.FromRupiah(6000));
        band.Window.Days.Should().BeEquivalentTo([DayOfWeek.Friday, DayOfWeek.Saturday]);

        var unit = PricingRuleMapper.TryMap(new PricingRuleEntry
        {
            Id = 3,
            Priority = 5,
            Kind = nameof(BillingUnit),
            ParamsJson = """{"minutes":5,"mode":"Nearest"}""",
        });
        unit.Should().Be(new BillingUnit(3, 5, 5, RoundingMode.Nearest));

        var minCharge = PricingRuleMapper.TryMap(new PricingRuleEntry
        {
            Id = 4,
            Priority = 1,
            Kind = nameof(MinimumCharge),
            ParamsJson = """{"amountRupiah":2000}""",
        });
        minCharge.Should().Be(new MinimumCharge(4, 1, Money.FromRupiah(2000)));

        var memberDiscount = PricingRuleMapper.TryMap(new PricingRuleEntry
        {
            Id = 5,
            Priority = 1,
            Kind = nameof(MemberDiscount),
            ParamsJson = """{"level":"Gold","percent":15}""",
        });
        memberDiscount.Should().Be(new MemberDiscount(5, 1, "Gold", 15));

        var pkg = PricingRuleMapper.TryMap(new PricingRuleEntry
        {
            Id = 6,
            Priority = 2,
            Kind = nameof(Package),
            ParamsJson = """{"name":"Paket 3 Jam","durationMinutes":180,"priceRupiah":12000}""",
        }).Should().BeOfType<Package>().Subject;
        pkg.Duration.Should().Be(TimeSpan.FromHours(3));
        pkg.Price.Should().Be(Money.FromRupiah(12000));

        var nightPkg = PricingRuleMapper.TryMap(new PricingRuleEntry
        {
            Id = 7,
            Priority = 2,
            Kind = nameof(NightPackage),
            ParamsJson = """{"name":"Begadang","durationMinutes":360,"priceRupiah":18000,"startsAt":"23:00","endsAt":"06:00"}""",
        }).Should().BeOfType<NightPackage>().Subject;
        nightPkg.ValidHours.Should().NotBeNull();

        var coupon = PricingRuleMapper.TryMap(new PricingRuleEntry
        {
            Id = 8,
            Priority = 1,
            Kind = nameof(CouponRule),
            ParamsJson = """{"code":"HEMAT10","percent":10,"quota":50}""",
        }).Should().BeOfType<CouponRule>().Subject;
        coupon.Code.Should().Be("HEMAT10");

        var bonus = PricingRuleMapper.TryMap(new PricingRuleEntry
        {
            Id = 9,
            Priority = 1,
            Kind = nameof(TopUpBonus),
            ParamsJson = """{"minimumRupiah":50000,"bonusRupiah":5000}""",
        });
        bonus.Should().Be(new TopUpBonus(9, 1, Money.FromRupiah(50000), Money.FromRupiah(5000)));

        PricingRuleMapper.TryMap(new PricingRuleEntry
        {
            Id = 10,
            Priority = 0,
            Kind = "FutureRuleKind",
            ParamsJson = """{"foo":"bar"}""",
        }).Should().BeNull();
    }

    [Fact]
    public async Task PricingContextLoaderValidatesAvailableClassesAndRejectsConsoleWithoutTariff()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteBillingDbContext>().UseSqlite(conn).Options;
        await using var db = new SqliteBillingDbContext(options);
        await db.Database.MigrateAsync();
        await BillingDataSeeder.SeedAsync(db);

        var consoleGroup = new DeviceGroup
        {
            Name = "Console PS5",
            PcClass = PcClass.Console,
            PricingProfileId = BillingDataSeeder.DefaultPricingProfileId,
        };
        var regularDevice = new Device
        {
            Name = "PC-REG-1",
            GroupId = BillingDataSeeder.DefaultDeviceGroupId,
            Mac = "AA:BB:CC:DD:EE:11",
            CreatedAt = new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero),
        };
        var consoleDevice = new Device
        {
            Name = "PS5-01",
            GroupId = consoleGroup.Id,
            Mac = "AA:BB:CC:DD:EE:22",
            CreatedAt = new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero),
        };
        db.DeviceGroups.Add(consoleGroup);
        db.Devices.AddRange(regularDevice, consoleDevice);
        await db.SaveChangesAsync();

        var engine = new PricingEngine();
        var loader = new PricingContextLoader(db, engine);
        var now = new DateTimeOffset(2026, 12, 15, 3, 0, 0, TimeSpan.Zero);

        var regInfo = await loader.LoadForDeviceAsync(regularDevice.Id, "VIP", 10);
        regInfo.Should().NotBeNull();
        loader.EnsureTariffAvailable(regInfo!.Context, regInfo.PcClass, regInfo.PricingProfileId, now);
        // 1 hour at Rp 5000 with 10% member level discount = Rp 4500.
        engine.Estimate(regInfo.Context!, now, now.AddHours(1)).Total.Should().Be(Money.FromRupiah(4500));

        var consoleInfo = await loader.LoadForDeviceAsync(consoleDevice.Id);
        consoleInfo.Should().NotBeNull();
        var act = () => loader.EnsureTariffAvailable(consoleInfo!.Context, consoleInfo.PcClass, consoleInfo.PricingProfileId, now);
        act.Should().Throw<PricingTariffUnavailableException>()
            .Which.PcClass.Should().Be(PcClass.Console);
    }

    [Fact]
    public async Task WalletServiceHashesPinsComputesSumBalanceAndCapsOverchargeWithoutNegativeBalance()
    {
        await using var conn = new SqliteConnection("Data Source=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteBillingDbContext>().UseSqlite(conn).Options;
        await using var db = new SqliteBillingDbContext(options);
        await db.Database.MigrateAsync();
        await BillingDataSeeder.SeedAsync(db);

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 4, 0, 0, TimeSpan.Zero));
        var pinHasher = new MemberPinHashingService();
        var audit = new AuditLogger(db, clock);
        var walletService = new WalletService(db, pinHasher, audit, clock);

        var created = await walletService.CreateMemberAsync(
            new CreateMemberRequest("Andi_01", "1234", "Andi Pratama", "08123456"),
            "owner",
            operatorId: null);
        created.Username.Should().Be("andi_01");
        created.Balance.Should().Be(Money.Zero);

        // Verify PIN hashing never stores plaintext and validates correctly.
        var dbMember = await db.Members.SingleAsync(m => m.Id == created.Id);
        dbMember.PinHash.Should().NotBe("1234");
        (await walletService.VerifyPinAsync("ANDI_01", "1234")).Succeeded.Should().BeTrue();
        (await walletService.VerifyPinAsync("andi_01", "9999")).Succeeded.Should().BeFalse();
        (await walletService.VerifyPinAsync("nonexistent", "1234")).Succeeded.Should().BeFalse();

        // Top-up + charge + cap to available balance so wallet never goes negative.
        var topUp = await walletService.TopUpAsync(created.Id, Money.FromRupiah(10_000), "operator1", null, "cash");
        topUp.NewBalance.Should().Be(Money.FromRupiah(10_000));

        var charge1 = await walletService.ChargeSessionAsync(created.Id, Guid.CreateVersion7(), Money.FromRupiah(6_000), "system", null);
        charge1.ChargedAmount.Should().Be(Money.FromRupiah(6_000));
        charge1.RemainingBalance.Should().Be(Money.FromRupiah(4_000));
        charge1.WasCapped.Should().BeFalse();

        var charge2 = await walletService.ChargeSessionAsync(created.Id, Guid.CreateVersion7(), Money.FromRupiah(5_000), "system", null);
        charge2.ChargedAmount.Should().Be(Money.FromRupiah(4_000));
        charge2.RemainingBalance.Should().Be(Money.Zero);
        charge2.WasCapped.Should().BeTrue();

        var finalBal = await walletService.GetBalanceAsync(created.Id);
        finalBal!.Balance.Should().Be(Money.Zero);

        var audits = await db.AuditLogs.AsNoTracking().Select(a => a.Action).ToListAsync();
        audits.Should().Contain(["members.created", "members.wallet_topup", "members.session_charged", "members.session_charge_capped"]);
    }
}
