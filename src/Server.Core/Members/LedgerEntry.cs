using Shared;

namespace Server.Core.Members;

public sealed class LedgerEntry
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid WalletId { get; set; }

    public Money Amount { get; set; }

    public LedgerKind Kind { get; set; }

    public string? RefType { get; set; }

    public string? RefId { get; set; }

    public Guid? ShiftId { get; set; }

    public Guid? OperatorId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Wallet? Wallet { get; set; }
}
