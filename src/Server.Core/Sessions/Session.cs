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

    public Money Charged { get; set; } = Money.Zero;

    public int Version { get; set; }
}
