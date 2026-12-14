using Server.Pricing;

namespace Server.Core.Devices;

public sealed class DeviceGroup
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Name { get; set; } = string.Empty;

    public PcClass PcClass { get; set; } = PcClass.Regular;

    public Guid? PricingProfileId { get; set; }

    public Guid? PolicyId { get; set; }

    public ICollection<Device> Devices { get; } = new List<Device>();
}
