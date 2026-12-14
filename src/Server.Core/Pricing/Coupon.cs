namespace Server.Core.Pricing;

public sealed class Coupon
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Code { get; set; } = string.Empty;

    public string RuleJson { get; set; } = "{}";

    public int? Quota { get; set; }

    public DateTimeOffset? ExpiresAt { get; set; }
}
