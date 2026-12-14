using Shared;

namespace Server.Core.Pos;

public sealed class SaleItem
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid SaleId { get; set; }

    public Guid ProductId { get; set; }

    public int Qty { get; set; }

    public Money Price { get; set; } = Money.Zero;

    public Sale? Sale { get; set; }

    public Product? Product { get; set; }
}
