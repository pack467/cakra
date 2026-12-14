using Server.Core.Common;
using Shared;

namespace Server.Core.Sessions;

public sealed class Session : IVersionedEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid DeviceId { get; set; }

    public Guid? MemberId { get; set; }

    public long? PlanId { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset? EndedAt { get; set; }

    public DateTimeOffset LastSeenAt { get; set; }

    public SessionStatus Status { get; set; } = SessionStatus.Active;

    public SessionType Type { get; set; } = SessionType.PrepaidGuest;

    public Money PrepaidCredit { get; set; } = Money.Zero;

    public Money Charged { get; set; } = Money.Zero;

    public Guid? StartedByOperatorId { get; set; }

    public Guid? EndedByOperatorId { get; set; }

    public SessionEndReason? EndReason { get; set; }

    public PostpaidBillingStatus PostpaidStatus { get; set; } = PostpaidBillingStatus.NotApplicable;

    public bool TenMinuteWarningSent { get; set; }

    public bool OneMinuteWarningSent { get; set; }

    public bool PricingAnomalyFlagged { get; set; }

    public int Version { get; set; }

    public ICollection<SessionSegment> Segments { get; } = new List<SessionSegment>();
}
