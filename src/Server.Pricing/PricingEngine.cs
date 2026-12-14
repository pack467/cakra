using System.Collections.ObjectModel;
using Shared;

namespace Server.Pricing;

public sealed class PricingEngine : IPricingEngine
{
    public static readonly TimeSpan MaxSearchHorizon = TimeSpan.FromDays(30);

    public Quote Estimate(PricingContext ctx, DateTimeOffset start, DateTimeOffset end)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(end, start);
        var calculation = new Calculation(ctx, start.ToUniversalTime());
        var endUtc = end.ToUniversalTime();
        var lines = new List<QuoteLine>();
        var total = calculation.Evaluate(endUtc, lines)
            ?? throw new InvalidOperationException($"No hourly rate is configured for part of the interval ({ctx.PcClass}).");
        var rules = calculation.AppliedRules(endUtc, lines);

        return new Quote(Money.FromRupiah(total), lines.AsReadOnly(), rules);
    }

    public RemainingTime RemainingFor(PricingContext ctx, Money balance, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(balance.Rupiah, nameof(balance));
        var start = now.ToUniversalTime();
        var calculation = new Calculation(ctx, start);
        var limit = DateTimeOffset.MaxValue.Ticks - start.Ticks;
        if (limit == 0)
        {
            return new RemainingTime(TimeSpan.Zero);
        }

        if (calculation.CoversUnlimitedHorizon(balance.Rupiah))
        {
            return new RemainingTime(TimeSpan.FromTicks(limit), IsUnlimited: true);
        }

        var searchLimit = Math.Min(MaxSearchHorizon.Ticks, limit);
        var lower = 0L;
        var upper = Math.Min(TimeSpan.TicksPerSecond, searchLimit);
        while (CanAfford(upper))
        {
            if (upper == searchLimit)
            {
                return new RemainingTime(TimeSpan.FromTicks(searchLimit), IsUnlimited: searchLimit == limit);
            }

            lower = upper;
            upper = Math.Min(upper * 2, searchLimit);
        }

        while (upper - lower > 1)
        {
            var middle = lower + (upper - lower) / 2;
            if (CanAfford(middle))
            {
                lower = middle;
            }
            else
            {
                upper = middle;
            }
        }

        return new RemainingTime(TimeSpan.FromTicks(lower));

        bool CanAfford(long ticks)
        {
            try
            {
                return calculation.Evaluate(start.AddTicks(ticks)) is { } cost && cost <= balance.Rupiah;
            }
            catch (OverflowException)
            {
                // A quote outside the range of Money cannot be purchased.
                return false;
            }
        }
    }

    private sealed class Calculation
    {
        private const long SafeUnlimitedHourlyCeiling = long.MaxValue / (365L * 24 * 10_000);

        private readonly PricingContext context;
        private readonly DateTimeOffset start;
        private readonly WeeklySchedule schedule;
        private readonly BillingUnit? billingUnit;
        private readonly MinimumCharge? minimum;
        private readonly MemberDiscount? memberDiscount;
        private readonly CouponRule? couponDiscount;
        private readonly PackageWindow? package;

        public Calculation(PricingContext context, DateTimeOffset start)
        {
            Validate(context);
            this.context = context;
            this.start = start;
            schedule = RateSchedule.GetSchedule(context);
            billingUnit = FindRule<BillingUnit>(context.Rules);
            minimum = FindRule<MinimumCharge>(context.Rules);
            memberDiscount = FindRule<MemberDiscount>(context.Rules,
                rule => string.Equals(rule.Level, context.MemberLevel, StringComparison.OrdinalIgnoreCase));
            if (context.Coupon is { } coupon)
            {
                couponDiscount = FindRule<CouponRule>(context.Rules, rule =>
                    string.Equals(rule.Code, coupon.Code, StringComparison.OrdinalIgnoreCase)
                    && (rule.Quota is null || coupon.Uses < rule.Quota)
                    && (rule.ValidFrom is null || start >= rule.ValidFrom)
                    && (rule.ExpiresAt is null || start < rule.ExpiresAt));
            }

            package = FindPackage(context);
        }

        public bool CoversUnlimitedHorizon(long balanceRupiah)
        {
            if (!schedule.HasCompleteCoverage)
            {
                return false;
            }

            var zeroEffectiveHourly = schedule.AllRatesZero
                || ((memberDiscount is { Percent: 100 } || couponDiscount is { Percent: 100 })
                    && schedule.MaxPerHourRupiah <= SafeUnlimitedHourlyCeiling);
            if (!zeroEffectiveHourly)
            {
                return false;
            }

            var fixedCost = package is { } active && active.End > start ? active.Price : 0L;
            if (memberDiscount is { } member)
            {
                fixedCost = AfterPercentDiscount(fixedCost, member.Percent);
            }

            if (couponDiscount is { } coupon)
            {
                fixedCost = coupon.Percent is { } percent
                    ? AfterPercentDiscount(fixedCost, percent)
                    : Math.Max(0, fixedCost - coupon.FixedDiscount!.Value.Rupiah);
            }

            var maxRequiredBalance = Math.Max(fixedCost, minimum?.Amount.Rupiah ?? 0L);
            return maxRequiredBalance <= balanceRupiah;
        }

        public long? Evaluate(DateTimeOffset end, List<QuoteLine>? lines = null)
        {
            if (start == end)
            {
                return 0;
            }

            var overlap = GetPackageOverlap(end);
            var packageCost = overlap?.Window.Price ?? 0;
            var outsideTicks = (end - start).Ticks - (overlap?.DurationTicks ?? 0);
            var billedTicks = RoundDuration(outsideTicks);

            // Carry fractional rupiah across every band so only the combined hourly charge rounds up.
            Int128 hourlyNumerator = 0;
            long hourlyTotal = 0;
            foreach (var (rangeStart, rangeEnd) in HourlyRanges(billedTicks))
            {
                foreach (var band in RateSchedule.Enumerate(schedule, context.TimeZone, rangeStart, rangeEnd))
                {
                    if (band.Rule is not { } rule)
                    {
                        return null;
                    }

                    hourlyNumerator += (Int128)band.PerHour.Rupiah * (band.End - band.Start).Ticks;
                    var nextTotal = checked((long)((hourlyNumerator + TimeSpan.TicksPerHour - 1) / TimeSpan.TicksPerHour));
                    lines?.Add(new QuoteLine(band.Start, band.End, band.PerHour,
                        Money.FromRupiah(nextTotal - hourlyTotal), Money.Zero, rule));
                    hourlyTotal = nextTotal;
                }
            }

            if (overlap is { } covered && lines is not null)
            {
                lines.Add(new QuoteLine(covered.Start, covered.End, null,
                    Money.FromRupiah(packageCost), Money.Zero, covered.Window.Rule));
                lines.Sort(static (first, second) => Nullable.Compare(first.Start, second.Start));
            }

            var total = checked(hourlyTotal + packageCost);
            if (memberDiscount is { } member)
            {
                var afterDiscount = AfterPercentDiscount(total, member.Percent);
                AddDiscount(lines, member, total - afterDiscount);
                total = afterDiscount;
            }

            if (couponDiscount is { } coupon)
            {
                var afterDiscount = coupon.Percent is { } percent
                    ? AfterPercentDiscount(total, percent)
                    : Math.Max(0, total - coupon.FixedDiscount!.Value.Rupiah);
                AddDiscount(lines, coupon, total - afterDiscount);
                total = afterDiscount;
            }

            if (outsideTicks > 0 && minimum is { } floor && total < floor.Amount.Rupiah)
            {
                lines?.Add(new QuoteLine(null, null, null, Money.FromRupiah(floor.Amount.Rupiah - total), Money.Zero, floor));
                total = floor.Amount.Rupiah;
            }

            return total;
        }

        public ReadOnlyCollection<PricingRule> AppliedRules(DateTimeOffset end, List<QuoteLine> lines)
        {
            List<PricingRule> rules = [];
            if (billingUnit is not null && (end - start).Ticks > (GetPackageOverlap(end)?.DurationTicks ?? 0))
            {
                rules.Add(billingUnit);
            }

            rules.AddRange(lines.Select(line => line.Rule));
            return rules.Distinct().ToList().AsReadOnly();
        }

        private long RoundDuration(long ticks)
        {
            var unitTicks = TimeSpan.TicksPerMinute * (billingUnit?.Minutes ?? 1);
            var units = Math.DivRem(ticks, unitTicks, out var remainder);
            var roundUp = billingUnit?.Mode == RoundingMode.Nearest
                ? remainder >= unitTicks / 2
                : remainder > 0;
            return (units + (roundUp ? 1 : 0)) * unitTicks;
        }

        private IEnumerable<(DateTimeOffset Start, DateTimeOffset End)> HourlyRanges(long ticks)
        {
            // A longer billable duration extends the same hourly prefix, skipping the fixed package interval.
            var cursor = start;
            if (package is { } active && cursor < active.End)
            {
                var beforePackage = Math.Clamp((active.Start - cursor).Ticks, 0, ticks);
                if (beforePackage > 0)
                {
                    yield return (cursor, cursor.AddTicks(beforePackage));
                    ticks -= beforePackage;
                }

                cursor = active.End;
            }

            var end = AddTicksClamped(cursor, ticks);
            if (end > cursor)
            {
                yield return (cursor, end);
            }
        }

        private PackageOverlap? GetPackageOverlap(DateTimeOffset end)
        {
            if (package is not { } active || start >= active.End || end <= active.Start || start == end)
            {
                return null;
            }

            return new PackageOverlap(active, Later(start, active.Start), Earlier(end, active.End));
        }

        private static PackageWindow? FindPackage(PricingContext context)
        {
            if (context.ActivePackage is not { } active)
            {
                return null;
            }

            var rule = active.Package;
            var starts = active.ActivatedAt.ToUniversalTime();
            var ends = AddTicksClamped(starts, rule.Duration.Ticks);
            if (rule.ExpiresAt is { } expiry)
            {
                ends = Earlier(ends, expiry.ToUniversalTime());
            }

            if (ends <= starts || (rule.ValidHours is { } window && !RateSchedule.Matches(window, starts, context.TimeZone)))
            {
                return null;
            }

            return new PackageWindow(rule, starts, ends, active.AlreadyPaid ? 0 : rule.Price.Rupiah);
        }

        private static T? FindRule<T>(IEnumerable<PricingRule> rules, Func<T, bool>? matches = null) where T : PricingRule =>
            rules.OfType<T>().Where(rule => matches is null || matches(rule))
                .OrderByDescending(rule => rule.Priority).ThenBy(rule => rule.Id).FirstOrDefault();

        private static long AfterPercentDiscount(long total, int percent) =>
            (long)((Int128)total * (100 - percent) / 100);

        private static void AddDiscount(List<QuoteLine>? lines, PricingRule rule, long amount) =>
            lines?.Add(new QuoteLine(null, null, null, Money.Zero, Money.FromRupiah(amount), rule));

        private static DateTimeOffset AddTicksClamped(DateTimeOffset value, long ticks) =>
            value.AddTicks(Math.Min(ticks, DateTimeOffset.MaxValue.Ticks - value.Ticks));

        private static DateTimeOffset Earlier(DateTimeOffset first, DateTimeOffset second) => first < second ? first : second;

        private static DateTimeOffset Later(DateTimeOffset first, DateTimeOffset second) => first > second ? first : second;

        private static void Validate(PricingContext context)
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(context.Rules);
            ArgumentNullException.ThrowIfNull(context.TimeZone);
            if (context.Coupon is { Uses: < 0 })
            {
                throw new ArgumentOutOfRangeException(nameof(context), "Coupon usage cannot be negative.");
            }

            foreach (var rule in context.Rules)
            {
                ValidateRule(rule);
            }

            if (context.ActivePackage is { } active)
            {
                ValidateRule(active.Package);
            }
        }

        private static void ValidateRule(PricingRule rule)
        {
            ArgumentNullException.ThrowIfNull(rule);
            var invalid = rule switch
            {
                HourlyRate hourly => hourly.PerHour.Rupiah < 0,
                TimeBand band => band.PerHour.Rupiah < 0 || InvalidWindow(band.Window),
                BillingUnit unit => unit.Minutes <= 0 || !Enum.IsDefined(unit.Mode),
                MinimumCharge minimum => minimum.Amount.Rupiah < 0,
                Package package => package.Duration <= TimeSpan.Zero || package.Price.Rupiah < 0
                    || (package.ValidHours is { } window && InvalidWindow(window)),
                MemberDiscount member => member.Percent is < 0 or > 100,
                CouponRule coupon => (coupon.Percent is null) == (coupon.FixedDiscount is null)
                    || coupon.Percent is < 0 or > 100 || coupon.FixedDiscount?.Rupiah < 0
                    || coupon.Quota < 0 || coupon.ValidFrom >= coupon.ExpiresAt,
                TopUpBonus bonus => bonus.Minimum.Rupiah < 0 || bonus.Bonus.Rupiah < 0,
                _ => false,
            };
            if (invalid)
            {
                throw new ArgumentException($"Invalid {rule.GetType().Name} rule with ID {rule.Id}.", nameof(rule));
            }
        }

        private static bool InvalidWindow(LocalTimeWindow? window) =>
            window?.Days is null || window.Days.Any(day => !Enum.IsDefined(day));

        private readonly record struct PackageWindow(Package Rule, DateTimeOffset Start, DateTimeOffset End, long Price);

        private readonly record struct PackageOverlap(PackageWindow Window, DateTimeOffset Start, DateTimeOffset End)
        {
            public long DurationTicks => (End - Start).Ticks;
        }
    }
}
