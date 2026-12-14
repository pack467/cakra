namespace Server.Core.Pricing;

public sealed class PricingRuleEntry
{
    public long Id { get; set; }

    public Guid ProfileId { get; set; }

    public string Kind { get; set; } = string.Empty;

    public string ParamsJson { get; set; } = "{}";

    public int Priority { get; set; }

    public PricingProfile? Profile { get; set; }
}
