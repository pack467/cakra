using Shared;

namespace Server.Core.Pos;

public sealed class Sale
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid? ShiftId { get; set; }

    public Guid OperatorId { get; set; }

    public Money Total { get; set; } = Money.Zero;

    public string PaidBy { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    public ICollection<SaleItem> Items { get; } = new List<SaleItem>();
}
