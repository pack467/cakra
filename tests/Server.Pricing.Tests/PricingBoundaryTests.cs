using Shared;

namespace Server.Pricing.Tests;

public class PricingBoundaryTests
{
    private static readonly PricingEngine Engine = new();
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 12, 0, 0, TimeSpan.FromHours(7));

    [Theory]
    [InlineData(0, 0)]
    [InlineData(99, 0)]
    [InlineData(100, 1)]
    [InlineData(599, 5)]
    [InlineData(600, 6)]
    public void RemainingTimeAtFlatRate(long balance, int minutes)
    {
        var result = Engine.RemainingFor(Flat(6_000), Money.FromRupiah(balance), Now);

        Assert.Equal(TimeSpan.FromMinutes(minutes), result.Duration);
        Assert.False(result.IsUnlimited);
    }

    [Fact]
    public void RemainingTimeIncludesABillingUnitRoundedDownToZero()
    {
        var context = Flat(6_000, new BillingUnit(2, 0, 5, RoundingMode.Nearest));
        var result = Engine.RemainingFor(context, Money.Zero, Now);

        Assert.Equal(TimeSpan.FromSeconds(150) - TimeSpan.FromTicks(1), result.Duration);
        Assert.Equal(Money.Zero, Engine.Estimate(context, Now, Now.Add(result.Duration)).Total);
    }

    [Fact]
    public void RemainingTimePricesFutureBandsAndFindsTheExactAffordableBoundary()
    {
        var now = new DateTimeOffset(2026, 12, 14, 21, 58, 0, TimeSpan.FromHours(7));
        var night = new TimeBand(2, 1, "Malam", new LocalTimeWindow([DayOfWeek.Monday], new TimeOnly(22, 0), new TimeOnly(6, 0)),
            PcClass.Regular, Money.FromRupiah(3_000));
        var context = Flat(6_000, night);
        var balance = Money.FromRupiah(250);

        var result = Engine.RemainingFor(context, balance, now);

        Assert.Equal(TimeSpan.FromMinutes(3), result.Duration);
        Assert.Equal(balance, Engine.Estimate(context, now, now.Add(result.Duration)).Total);
        Assert.True(Engine.Estimate(context, now, now.Add(result.Duration).AddTicks(1)).Total > balance);
    }

    [Fact]
    public void APrepaidPackageCanBeUsedWithAnEmptyWallet()
    {
        var package = new Package(2, 0, "Prepaid", TimeSpan.FromHours(1), Money.FromRupiah(2_500));
        var context = Flat(6_000) with { ActivePackage = new PackageActivation(package, Now, AlreadyPaid: true) };

        var result = Engine.RemainingFor(context, Money.Zero, Now);

        Assert.Equal(TimeSpan.FromHours(1), result.Duration);
        Assert.False(result.IsUnlimited);
    }

    [Fact]
    public void APrepaidPackageIsNotBlockedByAMinimumChargeBelowWalletBalance()
    {
        var package = new Package(3, 0, "Paket 3 jam", TimeSpan.FromHours(3), Money.FromRupiah(12_000));
        var context = Flat(6_000, new MinimumCharge(2, 0, Money.FromRupiah(2_000))) with
        {
            ActivePackage = new PackageActivation(package, Now, AlreadyPaid: true),
        };

        var result = Engine.RemainingFor(context, Money.FromRupiah(1_000), Now);

        Assert.Equal(TimeSpan.FromHours(3), result.Duration);
        Assert.False(result.IsUnlimited);
    }

    [Fact]
    public void APositiveMinimumChargeStopsUsageBelowTheMinimumBalance()
    {
        var context = Flat(6_000, new MinimumCharge(2, 0, Money.FromRupiah(500)));

        var result = Engine.RemainingFor(context, Money.FromRupiah(499), Now);

        Assert.Equal(TimeSpan.Zero, result.Duration);
    }

    [Fact]
    public void FreeUsageHasNoAffordableTimeLimitWithinTheSupportedCalendar()
    {
        var result = Engine.RemainingFor(Flat(0), Money.Zero, Now);

        Assert.True(result.IsUnlimited);
        Assert.Equal(DateTimeOffset.MaxValue - Now, result.Duration);
    }

    [Fact]
    public void LargeRateStillCalculatesAnExactRepresentableQuote()
    {
        var context = Flat(long.MaxValue);

        var quote = Engine.Estimate(context, Now, Now.AddHours(1));
        var remaining = Engine.RemainingFor(context, Money.FromRupiah(long.MaxValue), Now);

        Assert.Equal(long.MaxValue, quote.Total.Rupiah);
        Assert.Equal(TimeSpan.FromHours(1), remaining.Duration);
        Assert.Throws<OverflowException>(() => Engine.Estimate(context, Now, Now.AddHours(2)));
    }

    [Fact]
    public void NegativeBalanceAndReverseIntervalAreRejected()
    {
        var context = Flat(6_000);

        Assert.ThrowsAny<ArgumentException>(() => Engine.RemainingFor(context, Money.FromRupiah(-1), Now));
        Assert.ThrowsAny<ArgumentException>(() => Engine.Estimate(context, Now, Now.AddTicks(-1)));
    }

    [Fact]
    public void MissingRateCannotSilentlyTurnIntoFreeUsage()
    {
        var context = new PricingContext(PcClass.VIP, [new HourlyRate(1, 0, PcClass.Regular, Money.FromRupiah(6_000))]);

        var remaining = Engine.RemainingFor(context, Money.FromRupiah(10_000), Now);

        Assert.Equal(TimeSpan.Zero, remaining.Duration);
        Assert.False(remaining.IsUnlimited);
        Assert.Throws<InvalidOperationException>(() => Engine.Estimate(context, Now, Now.AddMinutes(1)));
    }

    [Fact]
    public void RemainingTimeStopsWhenTheOnlyConfiguredBandEnds()
    {
        var window = new LocalTimeWindow([DayOfWeek.Monday], new TimeOnly(12, 0), new TimeOnly(13, 0));
        var band = new TimeBand(1, 0, "Siang", window, PcClass.Regular, Money.FromRupiah(6_000));
        var context = new PricingContext(PcClass.Regular, [band]);

        var result = Engine.RemainingFor(context, Money.FromRupiah(10_000), Now);

        Assert.Equal(TimeSpan.FromHours(1), result.Duration);
        Assert.False(result.IsUnlimited);
        Assert.Equal(6_000L, Engine.Estimate(context, Now, Now.Add(result.Duration)).Total.Rupiah);
        Assert.Throws<InvalidOperationException>(() => Engine.Estimate(context, Now, Now.Add(result.Duration).AddTicks(1)));
    }

    [Fact]
    public void InvalidWindowWeekdayIsRejected()
    {
        var window = new LocalTimeWindow([(DayOfWeek)7], new TimeOnly(12, 0), new TimeOnly(13, 0));
        var band = new TimeBand(2, 1, "Siang", window, PcClass.Regular, Money.FromRupiah(6_000));

        Assert.ThrowsAny<ArgumentException>(() => Engine.Estimate(Flat(6_000, band), Now, Now.AddMinutes(1)));
    }

    [Fact]
    public void NegativeRateAndNonpositiveBillingUnitAreRejected()
    {
        Assert.ThrowsAny<ArgumentException>(() => Engine.Estimate(Flat(-1), Now, Now.AddMinutes(1)));
        Assert.ThrowsAny<ArgumentException>(() => Engine.Estimate(Flat(6_000, new BillingUnit(2, 0, 0)), Now, Now.AddMinutes(1)));
    }

    private static PricingContext Flat(long hourly, params PricingRule[] additionalRules) =>
        new(PcClass.Regular, [new HourlyRate(1, 0, PcClass.Regular, Money.FromRupiah(hourly)), .. additionalRules]);
}
