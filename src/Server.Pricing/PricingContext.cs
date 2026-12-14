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
    private static readonly string[] WibTimeZoneIds = ["Asia/Jakarta", "SE Asia Standard Time"];
    private static readonly Lazy<TimeZoneInfo> Wib =
        new(() => ResolveDefaultTimeZone(TimeZoneInfo.FindSystemTimeZoneById));

    public string? MemberLevel { get; init; }

    public PackageActivation? ActivePackage { get; init; }

    public CouponUse? Coupon { get; init; }

    public TimeZoneInfo TimeZone { get; init; } = Wib.Value;

    public static TimeZoneInfo ResolveDefaultTimeZone(Func<string, TimeZoneInfo> findTimeZone)
    {
        ArgumentNullException.ThrowIfNull(findTimeZone);

        foreach (var id in WibTimeZoneIds)
        {
            try
            {
                return findTimeZone(id);
            }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
            }
        }

        return TimeZoneInfo.CreateCustomTimeZone(
            "UTC+07:00",
            TimeSpan.FromHours(7),
            "Western Indonesia Time",
            "Western Indonesia Time");
    }
}
