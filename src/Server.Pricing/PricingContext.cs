namespace Server.Pricing;

public enum PcClass
{
    Regular,
    VIP,
    Console,
}

public enum RoundingMode
{
    Up,
    Nearest,
}

/// <summary>A recurring window whose eligible weekdays are the days on which the window starts.</summary>
public sealed record LocalTimeWindow(IReadOnlyCollection<DayOfWeek> Days, TimeOnly StartsAt, TimeOnly EndsAt);

public sealed record PackageActivation(Package Package, DateTimeOffset ActivatedAt, bool AlreadyPaid = false);

public sealed record CouponUse(string Code, int Uses = 0);

public sealed record PricingContext(PcClass PcClass, IReadOnlyList<PricingRule> Rules)
{
    private static readonly TimeZoneInfo Wib = TimeZoneInfo.FindSystemTimeZoneById("SE Asia Standard Time");

    public string? MemberLevel { get; init; }

    public PackageActivation? ActivePackage { get; init; }

    public CouponUse? Coupon { get; init; }

    public TimeZoneInfo TimeZone { get; init; } = Wib;
}
