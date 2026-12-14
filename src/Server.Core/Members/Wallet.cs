namespace Server.Core.Members;

public sealed class Wallet
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid MemberId { get; set; }

    public string Currency { get; set; } = "IDR";

    public Member? Member { get; set; }

    public ICollection<LedgerEntry> Entries { get; } = new List<LedgerEntry>();
}
