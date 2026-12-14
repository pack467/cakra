using Shared;

namespace Server.Pricing;

public abstract record PricingRule(long Id, int Priority);

public sealed record HourlyRate(long Id, int Priority, PcClass PcClass, Money PerHour)
    : PricingRule(Id, Priority);

public sealed record TimeBand(long Id, int Priority, string Name, LocalTimeWindow Window, PcClass PcClass, Money PerHour)
    : PricingRule(Id, Priority);

public sealed record BillingUnit(long Id, int Priority, int Minutes, RoundingMode Mode = RoundingMode.Up)
    : PricingRule(Id, Priority);

public sealed record MinimumCharge(long Id, int Priority, Money Amount)
    : PricingRule(Id, Priority);

public record Package(
    long Id,
    int Priority,
    string Name,
    TimeSpan Duration,
    Money Price,
    LocalTimeWindow? ValidHours = null,
    DateTimeOffset? ExpiresAt = null)
    : PricingRule(Id, Priority);

public sealed record NightPackage : Package
{
    public NightPackage(
        long Id,
        int Priority,
        string Name,
        TimeSpan Duration,
        Money Price,
        LocalTimeWindow ValidHours,
        DateTimeOffset? ExpiresAt = null)
        : base(Id, Priority, Name, Duration, Price, ValidHours, ExpiresAt)
    {
    }
}

public sealed record MemberDiscount(long Id, int Priority, string Level, int Percent)
    : PricingRule(Id, Priority);

public sealed record CouponRule(
    long Id,
    int Priority,
    string Code,
    int? Percent = null,
    Money? FixedDiscount = null,
    int? Quota = null,
    DateTimeOffset? ValidFrom = null,
    DateTimeOffset? ExpiresAt = null)
    : PricingRule(Id, Priority);

public sealed record TopUpBonus(long Id, int Priority, Money Minimum, Money Bonus)
    : PricingRule(Id, Priority);
