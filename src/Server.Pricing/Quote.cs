using Shared;

namespace Server.Pricing;

public sealed record Quote(Money Total, IReadOnlyList<QuoteLine> Lines, IReadOnlyList<PricingRule> AppliedRules);

public sealed record QuoteLine(
    DateTimeOffset? Start,
    DateTimeOffset? End,
    Money? PerHour,
    Money Subtotal,
    Money Discount,
    PricingRule Rule);

public sealed record RemainingTime(TimeSpan Duration, bool IsUnlimited = false);
