namespace Server.Core.Pricing;

public sealed class PricingProfile
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Name { get; set; } = string.Empty;

    public ICollection<PricingRuleEntry> Rules { get; } = new List<PricingRuleEntry>();
}
