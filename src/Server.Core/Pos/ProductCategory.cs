namespace Server.Core.Pos;

public sealed class ProductCategory
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Name { get; set; } = string.Empty;
}
