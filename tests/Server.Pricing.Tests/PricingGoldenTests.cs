using Shared;

namespace Server.Pricing.Tests;

public class PricingGoldenTests
{
    private static readonly PricingEngine Engine = new();
    private static readonly DateTimeOffset Noon = AtWib(14, 12);
    private static readonly DayOfWeek[] EveryDay = Enum.GetValues<DayOfWeek>();
    private static readonly DayOfWeek[] Weekdays =
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];

    [Theory]
    [InlineData(PcClass.Regular, 0, 0L)]
    [InlineData(PcClass.Regular, 1, 100L)]
    [InlineData(PcClass.Regular, 59, 100L)]
    [InlineData(PcClass.Regular, 60, 100L)]
    [InlineData(PcClass.Regular, 61, 200L)]
    [InlineData(PcClass.Regular, 3_599, 6_000L)]
    [InlineData(PcClass.Regular, 3_600, 6_000L)]
    [InlineData(PcClass.Regular, 3_601, 6_100L)]
    [InlineData(PcClass.Regular, 90_060, 150_100L)]
    [InlineData(PcClass.VIP, 1_800, 4_500L)]
    [InlineData(PcClass.Console, 2_700, 9_000L)]
    public void DefaultMinuteRate(PcClass pcClass, int seconds, long expected)
    {
        var context = new PricingContext(pcClass,
        [
            new HourlyRate(1, 0, PcClass.Regular, Rupiah(6_000)),
            new HourlyRate(2, 0, PcClass.VIP, Rupiah(9_000)),
            new HourlyRate(3, 0, PcClass.Console, Rupiah(12_000)),
        ]);

        AssertQuote(context, Noon, Noon.AddSeconds(seconds), expected);
    }

    [Theory]
    [InlineData(5, RoundingMode.Up, 1, 500L)]
    [InlineData(5, RoundingMode.Up, 300, 500L)]
    [InlineData(5, RoundingMode.Up, 301, 1_000L)]
    [InlineData(5, RoundingMode.Nearest, 149, 0L)]
    [InlineData(5, RoundingMode.Nearest, 150, 500L)]
    [InlineData(5, RoundingMode.Nearest, 449, 500L)]
    [InlineData(5, RoundingMode.Nearest, 450, 1_000L)]
    [InlineData(15, RoundingMode.Up, 901, 3_000L)]
    [InlineData(15, RoundingMode.Nearest, 449, 0L)]
    [InlineData(15, RoundingMode.Nearest, 450, 1_500L)]
    [InlineData(30, RoundingMode.Up, 1_801, 6_000L)]
    [InlineData(45, RoundingMode.Up, 2_700, 4_500L)]
    public void BillingUnitsRoundElapsedTime(int unitMinutes, RoundingMode mode, int seconds, long expected)
    {
        var context = Flat(6_000, new BillingUnit(2, 0, unitMinutes, mode));

        AssertQuote(context, Noon, Noon.AddSeconds(seconds), expected);
    }

    [Theory]
    [InlineData(14, 21, 30, 60, 4_500L)]
    [InlineData(14, 22, 0, 60, 3_000L)]
    [InlineData(14, 5, 30, 60, 4_500L)]
    [InlineData(14, 6, 0, 60, 6_000L)]
    [InlineData(14, 13, 30, 60, 5_250L)]
    [InlineData(14, 14, 0, 120, 9_000L)]
    [InlineData(14, 15, 30, 60, 5_250L)]
    [InlineData(14, 16, 0, 60, 6_000L)]
    [InlineData(14, 0, 0, 1_440, 117_000L)]
    [InlineData(14, 0, 0, 1_500, 120_000L)]
    [InlineData(18, 22, 30, 90, 3_900L)]
    [InlineData(18, 23, 0, 120, 4_800L)]
    [InlineData(18, 23, 30, 120, 5_100L)]
    [InlineData(19, 0, 30, 60, 2_700L)]
    [InlineData(19, 5, 30, 60, 4_000L)]
    [InlineData(19, 14, 0, 120, 10_000L)]
    [InlineData(19, 23, 30, 60, 3_000L)]
    [InlineData(20, 23, 30, 480, 28_500L)]
    public void SelectsRatesAcrossLocalDates(int day, int hour, int minute, int durationMinutes, long expected)
    {
        var start = AtWib(day, hour, minute).ToUniversalTime();

        AssertQuote(StandardSchedule(), start, start.AddMinutes(durationMinutes), expected);
    }

    [Theory]
    [InlineData(1, 84L)]
    [InlineData(30, 2_501L)]
    [InlineData(59, 4_918L)]
    [InlineData(60, 5_001L)]
    public void FractionalRupiahRoundsUpOnce(int minutes, long expected)
    {
        AssertQuote(Flat(5_001), Noon, Noon.AddMinutes(minutes), expected);
    }

    [Fact]
    public void FractionalRupiahIsCarriedBetweenAdjacentRateLines()
    {
        var start = AtWib(14, 13, 59);
        var happyHour = new TimeBand(2, 1, "Happy hour", Window(EveryDay, 14, 16), PcClass.Regular, Rupiah(5_002));

        var quote = AssertQuote(Flat(5_001, happyHour), start, start.AddMinutes(2), 167);

        Assert.Collection(quote.Lines,
            line => AssertMeteredLine(line, start, start.AddMinutes(1), 5_001, 84),
            line => AssertMeteredLine(line, start.AddMinutes(1), start.AddMinutes(2), 5_002, 83));
    }

    [Fact]
    public void RoundedMinuteUsesRatesOnBothSidesOfATimeBandTransition()
    {
        var start = AtWib(14, 22).AddSeconds(-1);

        var quote = AssertQuote(StandardSchedule(), start, start.AddSeconds(1), 51);

        Assert.Collection(quote.Lines,
            line => AssertMeteredLine(line, start, start.AddSeconds(1), 6_000, 2),
            line => AssertMeteredLine(line, start.AddSeconds(1), start.AddMinutes(1), 3_000, 49));
    }

    [Fact]
    public void PriorityAndThenLowestIdBreakTiesAcrossMatchingRules()
    {
        var cheapestId = new TimeBand(2, 10, "Priority tie", Window(EveryDay, 12, 13), PcClass.Regular, Rupiah(3_000));
        var context = new PricingContext(PcClass.Regular,
        [
            new HourlyRate(10, 0, PcClass.Regular, Rupiah(6_000)),
            new HourlyRate(9, 10, PcClass.Regular, Rupiah(7_000)),
            new TimeBand(8, 10, "Same priority", Window(EveryDay, 12, 13), PcClass.Regular, Rupiah(4_000)),
            cheapestId,
            new TimeBand(1, 9, "Lower priority", Window(EveryDay, 12, 13), PcClass.Regular, Rupiah(1_000)),
            new TimeBand(3, 50, "Other class", Window(EveryDay, 12, 13), PcClass.VIP, Rupiah(10_000)),
        ]);

        var quote = AssertQuote(context, Noon, Noon.AddHours(1), 3_000);

        Assert.Same(cheapestId, Assert.Single(quote.Lines).Rule);
        Assert.Contains(cheapestId, quote.AppliedRules);
    }

    [Theory]
    [InlineData(0, 0, 90, null, false, 0L)]
    [InlineData(0, 15, 90, null, false, 9_500L)]
    [InlineData(0, 90, 90, null, false, 9_500L)]
    [InlineData(0, 120, 90, null, false, 12_500L)]
    [InlineData(30, 30, 45, null, false, 3_000L)]
    [InlineData(30, 90, 45, null, false, 14_000L)]
    [InlineData(-120, 60, 90, null, false, 6_000L)]
    [InlineData(-30, 60, 90, null, false, 9_500L)]
    [InlineData(-30, 60, 90, -5, false, 6_000L)]
    [InlineData(-30, 60, 90, 30, false, 12_500L)]
    [InlineData(0, 60, 90, 0, false, 6_000L)]
    [InlineData(0, 90, 90, null, true, 0L)]
    [InlineData(0, 120, 90, null, true, 3_000L)]
    public void ActivePackageLifecycle(
        int activationOffset, int minutes, int packageMinutes, int? expiresOffset, bool alreadyPaid, long expected)
    {
        var package = new Package(2, 0, "90 menit", TimeSpan.FromMinutes(packageMinutes), Rupiah(9_500),
            ExpiresAt: expiresOffset.HasValue ? Noon.AddMinutes(expiresOffset.Value) : null);
        var context = Flat(6_000) with
        {
            ActivePackage = new PackageActivation(package, Noon.AddMinutes(activationOffset), alreadyPaid),
        };

        AssertQuote(context, Noon, Noon.AddMinutes(minutes), expected);
    }

    [Theory]
    [InlineData(18, 21, 6_000L)]
    [InlineData(18, 22, 2_500L)]
    [InlineData(19, 0, 2_500L)]
    [InlineData(19, 6, 6_000L)]
    [InlineData(20, 0, 6_000L)]
    public void NightPackageUsesTheDayThatStartedItsWindow(int day, int hour, long expected)
    {
        var start = AtWib(day, hour);
        var package = new NightPackage(2, 0, "Paket Jumat malam", TimeSpan.FromHours(1), Rupiah(2_500),
            Window([DayOfWeek.Friday], 22, 6));
        var context = Flat(6_000) with { ActivePackage = new PackageActivation(package, start) };

        AssertQuote(context, start, start.AddHours(1), expected);
    }

    [Fact]
    public void RoundedHourlyDurationSkipsThePackageAndKeepsChronologicalLines()
    {
        var packageStart = Noon.AddMinutes(2);
        var package = new Package(3, 0, "10 menit", TimeSpan.FromMinutes(10), Rupiah(1_000));
        var context = Flat(6_000, new BillingUnit(2, 0, 5)) with
        {
            ActivePackage = new PackageActivation(package, packageStart),
        };

        var quote = AssertQuote(context, Noon, Noon.AddMinutes(13), 1_500);

        Assert.Collection(quote.Lines,
            line => AssertMeteredLine(line, Noon, packageStart, 6_000, 200),
            line =>
            {
                Assert.Same(package, line.Rule);
                Assert.Equal(1_000, line.Subtotal.Rupiah);
                Assert.Equal(packageStart.ToUniversalTime(), line.Start);
                Assert.Equal(Noon.AddMinutes(12).ToUniversalTime(), line.End);
            },
            line => AssertMeteredLine(line, Noon.AddMinutes(12), Noon.AddMinutes(15), 6_000, 300));
    }

    [Theory]
    [InlineData("MEMBER", "PERCENT", 10_000, 10, 20, 0, 7_200L)]
    [InlineData("MEMBER", "PERCENT", 10_001, 10, 20, 0, 7_200L)]
    [InlineData("OTHER", "PERCENT", 10_000, 10, 20, 0, 8_000L)]
    [InlineData("MEMBER", "UNKNOWN", 10_000, 10, 20, 0, 9_000L)]
    [InlineData("MEMBER", "FIXED", 10_000, 10, 500, 0, 8_500L)]
    [InlineData("MEMBER", "FIXED", 10_000, 10, 9_500, 0, 0L)]
    [InlineData("MEMBER", "PERCENT", 9_501, 33, 33, 0, 4_264L)]
    [InlineData("MEMBER", "PERCENT", 9_501, 33, 33, 4_300, 4_300L)]
    [InlineData("MEMBER", "PERCENT", 1, 1, 0, 0, 0L)]
    [InlineData("MEMBER", "PERCENT", 10_000, 100, 0, 1_500, 1_500L)]
    [InlineData("OTHER", "PERCENT", 10_000, 10, 100, 0, 0L)]
    public void MemberThenCouponThenMinimum(
        string member, string code, int hourly, int memberPercent, int couponDiscount, int minimum, long expected)
    {
        var coupon = code == "FIXED"
            ? new CouponRule(3, 0, "FIXED", FixedDiscount: Rupiah(couponDiscount))
            : new CouponRule(3, 0, "PERCENT", Percent: couponDiscount);
        var context = Flat(hourly, new MemberDiscount(2, 0, "MEMBER", memberPercent), coupon,
            new MinimumCharge(4, 0, Rupiah(minimum))) with { MemberLevel = member, Coupon = new CouponUse(code) };

        AssertQuote(context, Noon, Noon.AddHours(1), expected);
    }

    [Theory]
    [InlineData(null, null, null, 100, 7_500L)]
    [InlineData(-1, 1, 2, 1, 7_500L)]
    [InlineData(0, 1, 2, 0, 7_500L)]
    [InlineData(1, 5, 100, 0, 10_000L)]
    [InlineData(null, 0, 100, 0, 10_000L)]
    [InlineData(null, -1, 100, 0, 10_000L)]
    [InlineData(null, null, 1, 1, 10_000L)]
    [InlineData(null, null, 0, 0, 10_000L)]
    public void CouponEligibilityIsEvaluatedAtSessionStart(
        int? validFrom, int? expiry, int? quota, int uses, long expected)
    {
        var coupon = new CouponRule(2, 0, "VALID", Percent: 25, Quota: quota,
            ValidFrom: validFrom.HasValue ? Noon.AddMinutes(validFrom.Value) : null,
            ExpiresAt: expiry.HasValue ? Noon.AddMinutes(expiry.Value) : null);
        var context = Flat(10_000, coupon) with { Coupon = new CouponUse("VALID", uses) };

        AssertQuote(context, Noon, Noon.AddHours(1), expected);
    }

    [Theory]
    [InlineData(0, 0L)]
    [InlineData(1, 500L)]
    [InlineData(60, 500L)]
    [InlineData(300, 500L)]
    [InlineData(301, 600L)]
    public void MinimumChargeOnlyAppliesToNonEmptyIntervals(int seconds, long expected)
    {
        var context = Flat(6_000, new MinimumCharge(2, 0, Rupiah(500)));

        AssertQuote(context, Noon, Noon.AddSeconds(seconds), expected);
    }

    [Theory]
    [InlineData(60, 2_000, 0L)]
    [InlineData(180, 2_000, 0L)]
    [InlineData(190, 2_000, 2_000L)]
    [InlineData(240, 2_000, 6_000L)]
    [InlineData(240, 8_000, 8_000L)]
    public void MinimumChargeOnlyAppliesToDurationOutsideAPrepaidPackage(
        int sessionMinutes, long minimumRupiah, long expectedRupiah)
    {
        var package = new Package(3, 0, "Paket 3 jam", TimeSpan.FromHours(3), Rupiah(12_000));
        var minimum = new MinimumCharge(2, 0, Rupiah(minimumRupiah));
        var context = Flat(6_000, minimum) with
        {
            ActivePackage = new PackageActivation(package, Noon, AlreadyPaid: true),
        };

        var quote = AssertQuote(context, Noon, Noon.AddMinutes(sessionMinutes), expectedRupiah);
        if (sessionMinutes <= 180)
        {
            Assert.DoesNotContain(minimum, quote.AppliedRules);
        }
    }

    [Fact]
    public void DiscountsApplyAfterPackageCostAndHourlyOverageAreCombined()
    {
        var package = new Package(2, 0, "Paket", TimeSpan.FromHours(1), Rupiah(7_500));
        var context = Flat(6_000, new MemberDiscount(3, 0, "Gold", 10),
            new CouponRule(4, 0, "HEMAT", FixedDiscount: Rupiah(1_000))) with
        {
            ActivePackage = new PackageActivation(package, Noon),
            MemberLevel = "Gold",
            Coupon = new CouponUse("HEMAT"),
        };

        AssertQuote(context, Noon, Noon.AddMinutes(90), 8_450);
    }

    [Fact]
    public void TopUpBonusDoesNotChangeAnEstimateForAPlayingSession()
    {
        var bonus = new TopUpBonus(2, 100, Rupiah(1_000), Rupiah(500));

        var quote = AssertQuote(Flat(6_000, bonus), Noon, Noon.AddHours(1), 6_000);

        Assert.DoesNotContain(bonus, quote.AppliedRules);
    }

    [Theory]
    [InlineData(3, 8, 6, 30, 15000L)]
    [InlineData(11, 1, 5, 30, 21000L)]
    public void TimeBandFollowsSkippedAndRepeatedLocalClockTimes(int month, int day, int hour, int minute, long expected)
    {
        var start = new DateTimeOffset(2026, month, day, hour, minute, 0, TimeSpan.Zero);
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Eastern Standard Time");
        var window = new LocalTimeWindow([DayOfWeek.Sunday], new TimeOnly(1, 30), new TimeOnly(2, 30));
        var band = new TimeBand(2, 1, "DST", window, PcClass.Regular, Rupiah(12_000));

        AssertQuote(Flat(6_000, band) with { TimeZone = zone }, start, start.AddHours(2), expected);
    }

    [Fact]
    public void LocalBandCanUseATimeZoneWithANonHourOffset()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("Offset 05:45", TimeSpan.FromMinutes(345), "Offset 05:45", "Offset 05:45");
        var band = new TimeBand(2, 1, "Malam", Window(EveryDay, 22, 6), PcClass.Regular, Rupiah(3_000));
        var start = new DateTimeOffset(2026, 12, 14, 16, 14, 0, TimeSpan.Zero);

        AssertQuote(Flat(6_000, band) with { TimeZone = zone }, start, start.AddMinutes(2), 150);
    }

    private static PricingContext StandardSchedule() => Flat(6_000,
        new TimeBand(20, 10, "Malam", Window(EveryDay, 22, 6), PcClass.Regular, Rupiah(3_000)),
        new TimeBand(21, 5, "Akhir pekan", Window([DayOfWeek.Saturday, DayOfWeek.Sunday], 0, 0),
            PcClass.Regular, Rupiah(5_000)),
        new TimeBand(22, 15, "Happy hour", Window(Weekdays, 14, 16), PcClass.Regular, Rupiah(4_500)),
        new TimeBand(23, 20, "Jumat malam", Window([DayOfWeek.Friday], 23, 1), PcClass.Regular, Rupiah(2_400)));

    private static PricingContext Flat(long hourly, params PricingRule[] otherRules) =>
        new(PcClass.Regular, [new HourlyRate(1, 0, PcClass.Regular, Rupiah(hourly)), .. otherRules]);

    private static LocalTimeWindow Window(IReadOnlyCollection<DayOfWeek> days, int startHour, int endHour) =>
        new(days, new TimeOnly(startHour, 0), new TimeOnly(endHour, 0));

    private static DateTimeOffset AtWib(int day, int hour, int minute = 0) =>
        new(2026, 12, day, hour, minute, 0, TimeSpan.FromHours(7));

    private static Money Rupiah(long value) => Money.FromRupiah(value);

    private static Quote AssertQuote(PricingContext context, DateTimeOffset start, DateTimeOffset end, long expected)
    {
        var quote = Engine.Estimate(context, start, end);

        Assert.Equal(expected, quote.Total.Rupiah);
        Assert.Equal(quote.Total.Rupiah, quote.Lines.Sum(line => line.Subtotal.Rupiah - line.Discount.Rupiah));
        Assert.All(quote.Lines, line =>
        {
            Assert.True(line.Subtotal.Rupiah >= 0);
            Assert.True(line.Discount.Rupiah >= 0);
            Assert.True(line.Start is null || line.Start.Value.Offset == TimeSpan.Zero);
            Assert.True(line.End is null || line.End.Value.Offset == TimeSpan.Zero);
        });

        return quote;
    }

    private static void AssertMeteredLine(QuoteLine line, DateTimeOffset start, DateTimeOffset end, long rate, long amount)
    {
        Assert.Equal(start.ToUniversalTime(), line.Start);
        Assert.Equal(end.ToUniversalTime(), line.End);
        Assert.Equal(rate, line.PerHour?.Rupiah);
        Assert.Equal(amount, line.Subtotal.Rupiah);
        Assert.Equal(0, line.Discount.Rupiah);
    }
}
