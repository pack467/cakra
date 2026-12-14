using Server.Core.Common;
using Shared;

namespace Server.Core.Shifts;

public sealed class Shift : IVersionedEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid OperatorId { get; set; }

    public DateTimeOffset OpenedAt { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }

    public Money OpeningCash { get; set; } = Money.Zero;

    public Money? ClosingCash { get; set; }

    public Money? ExpectedCash { get; set; }

    public int Version { get; set; }
}
