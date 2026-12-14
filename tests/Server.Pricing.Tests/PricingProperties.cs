using FsCheck.Xunit;
using Shared;

namespace Server.Pricing.Tests;

public class PricingProperties
{
    private static readonly PricingEngine Engine = new();
    private static readonly DateTimeOffset FridayEvening = new(2026, 12, 18, 21, 0, 0, TimeSpan.FromHours(7));

    [Property(MaxTest = 125)]
    public bool LongerUsageCannotReduceTheQuote(int tariff, int firstDuration, int extension, int variation)
    {
        var (context, start) = Scenario(tariff, variation);
        var earlier = start.AddSeconds(Spread(firstDuration, 7_201));
        var later = earlier.AddSeconds(Spread(extension, 21_601));

        return Engine.Estimate(context, start, earlier).Total <= Engine.Estimate(context, start, later).Total;
    }

    [Property(MaxTest = 125)]
    public bool QuotesStayNonnegativeAndTheirLinesBalance(int tariff, int duration, int variation)
    {
        var (context, start) = Scenario(tariff, variation);
        var quote = Engine.Estimate(context, start, start.AddSeconds(Spread(duration, 86_401)));

        return quote.Total >= Money.Zero
            && quote.Lines.Sum(line => line.Subtotal.Rupiah - line.Discount.Rupiah) == quote.Total.Rupiah;
    }

    [Property(MaxTest = 125)]
    public bool SplittingAnUpRoundedFlatRateNeverReducesTheCombinedCost(int tariff, int firstLength, int secondLength, int unit)
    {
        // Independent rounding can add billable time. Keep the rate fixed and omit discounts for this property.
        var context = new PricingContext(PcClass.Regular,
        [
            new HourlyRate(1, 0, PcClass.Regular, Money.FromRupiah(Spread(tariff, 200_000))),
            new BillingUnit(2, 0, 1 + Spread(unit, 45)),
        ]);
        var middle = FridayEvening.AddSeconds(Spread(firstLength, 14_401));
        var end = middle.AddSeconds(Spread(secondLength, 14_401));

        var separately = Engine.Estimate(context, FridayEvening, middle).Total + Engine.Estimate(context, middle, end).Total;

        return separately >= Engine.Estimate(context, FridayEvening, end).Total;
    }

    [Property(MaxTest = 125)]
    public bool RemainingTimeIsAffordableAndMaximal(int tariff, int funds, int variation)
    {
        var (context, start) = Scenario(tariff, variation);
        var balance = Money.FromRupiah(Spread(funds, 20_001));
        var remaining = Engine.RemainingFor(context, balance, start);
        var end = start.Add(remaining.Duration);

        return remaining.Duration >= TimeSpan.Zero
            && Engine.Estimate(context, start, end).Total <= balance
            && (remaining.IsUnlimited || Engine.Estimate(context, start, end.AddTicks(1)).Total > balance);
    }

    private static (PricingContext Context, DateTimeOffset Start) Scenario(int tariff, int variation)
    {
        var start = FridayEvening.AddMinutes(Spread(variation, 240));
        var hourly = 2_500 + Spread(tariff, 15_000);
        var useNearest = (variation & 1) != 0;
        var alreadyPaid = (variation & 2) != 0;
        var pack = new Package(5, 0, "Paket", TimeSpan.FromMinutes(45), Money.FromRupiah(2_500));

        var context = new PricingContext(PcClass.Regular,
        [
            new HourlyRate(1, 0, PcClass.Regular, Money.FromRupiah(hourly)),
            new TimeBand(2, 10, "Malam",
                new LocalTimeWindow(Enum.GetValues<DayOfWeek>(), new TimeOnly(22, 0), new TimeOnly(6, 0)),
                PcClass.Regular, Money.FromRupiah(hourly / 2)),
            new BillingUnit(3, 0, 1 + Spread(variation, 20), useNearest ? RoundingMode.Nearest : RoundingMode.Up),
            new MinimumCharge(4, 0, Money.FromRupiah(Spread(variation, 500))),
            new MemberDiscount(6, 0, "Gold", Spread(variation, 35)),
            new CouponRule(7, 0, "MALAM", Percent: Spread(variation, 25), Quota: 1),
        ])
        {
            ActivePackage = new PackageActivation(pack, start.AddMinutes(10), alreadyPaid),
            MemberLevel = "Gold",
            Coupon = new CouponUse("MALAM", Spread(tariff, 2)),
        };

        return (context, start);
    }

    private static int Spread(int value, uint upperExclusive) =>
        (int)(unchecked((uint)value * 2_654_435_761u) % upperExclusive);
}
