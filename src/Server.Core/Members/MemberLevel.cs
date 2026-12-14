namespace Server.Core.Members;

public sealed class MemberLevel
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Name { get; set; } = string.Empty;

    public int DiscountPercent { get; set; }
}
