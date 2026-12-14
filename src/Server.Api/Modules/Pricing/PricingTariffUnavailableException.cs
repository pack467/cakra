using Server.Pricing;

namespace Server.Api.Modules.Pricing;

public sealed class PricingTariffUnavailableException : InvalidOperationException
{
    public PricingTariffUnavailableException(string message, PcClass pcClass, Guid? pricingProfileId = null, Exception? innerException = null)
        : base(message, innerException)
    {
        PcClass = pcClass;
        PricingProfileId = pricingProfileId;
    }

    public PricingTariffUnavailableException()
        : base("Pricing tariff is unavailable for this PC class.")
    {
    }

    public PricingTariffUnavailableException(string message)
        : base(message)
    {
    }

    public PricingTariffUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public PcClass PcClass { get; }

    public Guid? PricingProfileId { get; }
}
