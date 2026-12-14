using Server.Pricing;
using Shared;

namespace Server.Core.Sessions;

public sealed class SessionSegment
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid SessionId { get; set; }

    public int Sequence { get; set; }

    public Guid DeviceId { get; set; }

    public PcClass PcClass { get; set; } = PcClass.Regular;

    public Guid? PricingProfileId { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset? EndedAt { get; set; }

    public bool IsBillable { get; set; } = true;

    public SessionSegmentKind Kind { get; set; } = SessionSegmentKind.Active;

    public Money Charged { get; set; } = Money.Zero;

    public string? Notes { get; set; }

    public Session? Session { get; set; }
}
