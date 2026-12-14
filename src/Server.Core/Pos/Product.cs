using Server.Core.Common;
using Shared;

namespace Server.Core.Pos;

public sealed class Product : IVersionedEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Name { get; set; } = string.Empty;

    public Money Price { get; set; } = Money.Zero;

    public int Stock { get; set; }

    public Guid? CategoryId { get; set; }

    public int Version { get; set; }

    public ProductCategory? Category { get; set; }
}
