using Shared;

namespace Server.Api.Modules.Members;

public sealed record CreateMemberRequest(
    string Username,
    string Pin,
    string Name,
    string? Phone = null,
    Guid? LevelId = null);

public sealed record TopUpWalletRequest(
    Money Amount,
    string? Note = null);

public sealed record MemberSummary(
    Guid Id,
    string Username,
    string Name,
    string? Phone,
    Guid? LevelId,
    string? LevelName,
    int DiscountPercent,
    bool IsActive,
    Money Balance,
    DateTimeOffset CreatedAtUtc);

public sealed record WalletBalanceResponse(
    Guid MemberId,
    Guid WalletId,
    string Currency,
    Money Balance);

public sealed record WalletTopUpResult(
    Guid EntryId,
    Guid MemberId,
    Guid WalletId,
    Money Amount,
    Money NewBalance,
    DateTimeOffset CreatedAtUtc);

public sealed record WalletChargeResult(
    Guid? EntryId,
    Guid MemberId,
    Guid WalletId,
    Money RequestedAmount,
    Money ChargedAmount,
    Money RemainingBalance,
    bool WasCapped);

public sealed record MemberAuthInfo(
    Guid MemberId,
    Guid WalletId,
    string Username,
    string Name,
    string? LevelName,
    int DiscountPercent,
    bool IsActive);

public sealed record MemberCredentialVerificationResult(
    bool Succeeded,
    MemberAuthInfo? Member,
    string? FailureReason);

public sealed class MemberConflictException : InvalidOperationException
{
    public MemberConflictException()
        : base("Member conflict occurred.")
    {
    }

    public MemberConflictException(string message)
        : base(message)
    {
    }

    public MemberConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

public sealed class MemberNotFoundException : InvalidOperationException
{
    public MemberNotFoundException()
        : base("Member not found.")
    {
    }

    public MemberNotFoundException(string message)
        : base(message)
    {
    }

    public MemberNotFoundException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Ledger-backed wallet service (MVP implementation for Stage 11; extended with bonuses,
/// reversals, and full member management in Stage 15).
/// Balance is ALWAYS computed as SUM(ledger_entries.amount).
/// </summary>
public interface IWalletService
{
    Task<IReadOnlyList<MemberSummary>> ListMembersAsync(CancellationToken cancellationToken = default);

    Task<MemberSummary> CreateMemberAsync(
        CreateMemberRequest request,
        string actor,
        Guid? operatorId,
        CancellationToken cancellationToken = default);

    Task<WalletBalanceResponse?> GetBalanceAsync(Guid memberId, CancellationToken cancellationToken = default);

    Task<MemberAuthInfo?> GetMemberInfoAsync(Guid memberId, CancellationToken cancellationToken = default);

    Task<WalletTopUpResult> TopUpAsync(
        Guid memberId,
        Money amount,
        string actor,
        Guid? operatorId,
        string? note = null,
        CancellationToken cancellationToken = default);

    Task<WalletChargeResult> ChargeSessionAsync(
        Guid memberId,
        Guid sessionId,
        Money requestedAmount,
        string actor,
        Guid? operatorId,
        CancellationToken cancellationToken = default);

    Task<MemberCredentialVerificationResult> VerifyPinAsync(
        string username,
        string pin,
        CancellationToken cancellationToken = default);
}
