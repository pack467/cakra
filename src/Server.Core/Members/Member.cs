namespace Server.Core.Members;

public sealed class Member
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Username { get; set; } = string.Empty;

    public string PinHash { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? Phone { get; set; }

    public Guid? LevelId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public bool IsActive { get; set; } = true;

    public MemberLevel? Level { get; set; }

    public Wallet? Wallet { get; set; }
}
