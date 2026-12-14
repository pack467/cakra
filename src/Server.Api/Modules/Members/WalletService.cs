using Microsoft.EntityFrameworkCore;
using Server.Api.Modules.Audit;
using Server.Core.Members;
using Server.Data;
using Server.Data.Seeding;
using Shared;

namespace Server.Api.Modules.Members;

public sealed class WalletService : IWalletService
{
    private readonly BillingDbContext db;
    private readonly MemberPinHashingService pinHasher;
    private readonly IAuditLogger auditLogger;
    private readonly TimeProvider timeProvider;

    public WalletService(
        BillingDbContext db,
        MemberPinHashingService pinHasher,
        IAuditLogger auditLogger,
        TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(pinHasher);
        ArgumentNullException.ThrowIfNull(auditLogger);
        ArgumentNullException.ThrowIfNull(timeProvider);

        this.db = db;
        this.pinHasher = pinHasher;
        this.auditLogger = auditLogger;
        this.timeProvider = timeProvider;
    }

    public async Task<IReadOnlyList<MemberSummary>> ListMembersAsync(CancellationToken cancellationToken = default)
    {
        var members = await db.Members
            .AsNoTracking()
            .Include(m => m.Level)
            .Include(m => m.Wallet)
            .OrderBy(m => m.Username)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var result = new List<MemberSummary>(members.Count);
        foreach (var member in members)
        {
            var balance = member.Wallet is null
                ? Money.Zero
                : await db.GetWalletBalanceAsync(member.Wallet.Id, cancellationToken).ConfigureAwait(false);

            result.Add(new MemberSummary(
                member.Id,
                member.Username,
                member.Name,
                member.Phone,
                member.LevelId,
                member.Level?.Name,
                member.Level?.DiscountPercent ?? 0,
                member.IsActive,
                balance,
                member.CreatedAt));
        }

        return result;
    }

    public async Task<MemberSummary> CreateMemberAsync(
        CreateMemberRequest request,
        string actor,
        Guid? operatorId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var normalizedUsername = NormalizeUsername(request.Username);
        var exists = await db.Members
            .AsNoTracking()
            .AnyAsync(m => m.Username == normalizedUsername, cancellationToken)
            .ConfigureAwait(false);
        if (exists)
        {
            throw new MemberConflictException($"Member username '{normalizedUsername}' is already registered.");
        }

        MemberLevel? level = null;
        if (request.LevelId.HasValue)
        {
            level = await db.MemberLevels
                .AsNoTracking()
                .SingleOrDefaultAsync(l => l.Id == request.LevelId.Value, cancellationToken)
                .ConfigureAwait(false);
            if (level is null)
            {
                throw new MemberNotFoundException($"Member level '{request.LevelId.Value}' not found.");
            }
        }
        else
        {
            level = await db.MemberLevels
                .AsNoTracking()
                .FirstOrDefaultAsync(l => l.Id == BillingDataSeeder.DefaultMemberLevelId, cancellationToken)
                .ConfigureAwait(false);
        }

        var nowUtc = timeProvider.GetUtcNow();
        var member = new Member
        {
            Username = normalizedUsername,
            Name = request.Name.Trim(),
            Phone = string.IsNullOrWhiteSpace(request.Phone) ? null : request.Phone.Trim(),
            LevelId = level?.Id,
            CreatedAt = nowUtc,
            IsActive = true,
        };
        member.PinHash = pinHasher.HashPin(member, request.Pin);

        var wallet = new Wallet
        {
            MemberId = member.Id,
            Currency = "IDR",
        };

        db.Members.Add(member);
        db.Wallets.Add(wallet);

        auditLogger.Stage(
            actor,
            "members.created",
            member.Id.ToString("D"),
            new
            {
                username = member.Username,
                name = member.Name,
                levelId = member.LevelId,
                operatorId,
            });

        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex)
        {
            throw new MemberConflictException($"Member username '{normalizedUsername}' is already registered.", ex);
        }

        return new MemberSummary(
            member.Id,
            member.Username,
            member.Name,
            member.Phone,
            member.LevelId,
            level?.Name,
            level?.DiscountPercent ?? 0,
            member.IsActive,
            Money.Zero,
            member.CreatedAt);
    }

    public async Task<WalletBalanceResponse?> GetBalanceAsync(Guid memberId, CancellationToken cancellationToken = default)
    {
        var wallet = await db.Wallets
            .AsNoTracking()
            .SingleOrDefaultAsync(w => w.MemberId == memberId, cancellationToken)
            .ConfigureAwait(false);

        if (wallet is null)
        {
            return null;
        }

        var balance = await db.GetWalletBalanceAsync(wallet.Id, cancellationToken).ConfigureAwait(false);
        return new WalletBalanceResponse(memberId, wallet.Id, wallet.Currency, balance);
    }

    public async Task<MemberAuthInfo?> GetMemberInfoAsync(Guid memberId, CancellationToken cancellationToken = default)
    {
        var member = await db.Members
            .AsNoTracking()
            .Include(m => m.Level)
            .Include(m => m.Wallet)
            .SingleOrDefaultAsync(m => m.Id == memberId, cancellationToken)
            .ConfigureAwait(false);

        if (member?.Wallet is null)
        {
            return null;
        }

        return new MemberAuthInfo(
            member.Id,
            member.Wallet.Id,
            member.Username,
            member.Name,
            member.Level?.Name,
            member.Level?.DiscountPercent ?? 0,
            member.IsActive);
    }

    public async Task<WalletTopUpResult> TopUpAsync(
        Guid memberId,
        Money amount,
        string actor,
        Guid? operatorId,
        string? note = null,
        CancellationToken cancellationToken = default)
    {
        if (amount <= Money.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), "Top-up amount must be greater than zero.");
        }

        var wallet = await db.Wallets
            .AsNoTracking()
            .SingleOrDefaultAsync(w => w.MemberId == memberId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new MemberNotFoundException($"Member '{memberId}' or its wallet was not found.");

        var nowUtc = timeProvider.GetUtcNow();
        var entry = new LedgerEntry
        {
            WalletId = wallet.Id,
            Amount = amount,
            Kind = LedgerKind.TopUp,
            RefType = "topup",
            RefId = string.IsNullOrWhiteSpace(note) ? null : note.Trim()[..Math.Min(note.Trim().Length, 128)],
            OperatorId = operatorId,
            CreatedAt = nowUtc,
        };

        db.LedgerEntries.Add(entry);
        auditLogger.Stage(
            actor,
            "members.wallet_topup",
            memberId.ToString("D"),
            new
            {
                entryId = entry.Id,
                walletId = wallet.Id,
                amountRupiah = amount.Rupiah,
                operatorId,
                note = entry.RefId,
            });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var newBalance = await db.GetWalletBalanceAsync(wallet.Id, cancellationToken).ConfigureAwait(false);
        return new WalletTopUpResult(entry.Id, memberId, wallet.Id, amount, newBalance, nowUtc);
    }

    public async Task<WalletChargeResult> ChargeSessionAsync(
        Guid memberId,
        Guid sessionId,
        Money requestedAmount,
        string actor,
        Guid? operatorId,
        CancellationToken cancellationToken = default)
    {
        if (requestedAmount < Money.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(requestedAmount), "Charge amount cannot be negative.");
        }

        var wallet = await db.Wallets
            .AsNoTracking()
            .SingleOrDefaultAsync(w => w.MemberId == memberId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new MemberNotFoundException($"Member '{memberId}' or its wallet was not found.");

        var currentBalance = await db.GetWalletBalanceAsync(wallet.Id, cancellationToken).ConfigureAwait(false);
        if (requestedAmount == Money.Zero)
        {
            return new WalletChargeResult(null, memberId, wallet.Id, Money.Zero, Money.Zero, currentBalance, false);
        }

        var available = currentBalance > Money.Zero ? currentBalance : Money.Zero;
        var chargeAmount = requestedAmount <= available ? requestedAmount : available;
        var wasCapped = chargeAmount < requestedAmount;

        if (chargeAmount == Money.Zero)
        {
            auditLogger.Stage(
                actor,
                "members.session_charge_capped",
                memberId.ToString("D"),
                new
                {
                    sessionId,
                    requestedRupiah = requestedAmount.Rupiah,
                    chargedRupiah = 0L,
                    balanceBeforeRupiah = currentBalance.Rupiah,
                });
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return new WalletChargeResult(null, memberId, wallet.Id, requestedAmount, Money.Zero, currentBalance, wasCapped);
        }

        var nowUtc = timeProvider.GetUtcNow();
        var entry = new LedgerEntry
        {
            WalletId = wallet.Id,
            Amount = Money.Zero - chargeAmount,
            Kind = LedgerKind.SessionCharge,
            RefType = "session",
            RefId = sessionId.ToString("D"),
            OperatorId = operatorId,
            CreatedAt = nowUtc,
        };

        db.LedgerEntries.Add(entry);
        auditLogger.Stage(
            actor,
            wasCapped ? "members.session_charge_capped" : "members.session_charged",
            memberId.ToString("D"),
            new
            {
                entryId = entry.Id,
                sessionId,
                walletId = wallet.Id,
                requestedRupiah = requestedAmount.Rupiah,
                chargedRupiah = chargeAmount.Rupiah,
                wasCapped,
            });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var remainingBalance = await db.GetWalletBalanceAsync(wallet.Id, cancellationToken).ConfigureAwait(false);
        return new WalletChargeResult(entry.Id, memberId, wallet.Id, requestedAmount, chargeAmount, remainingBalance, wasCapped);
    }

    public async Task<MemberCredentialVerificationResult> VerifyPinAsync(
        string username,
        string pin,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(pin))
        {
            pinHasher.VerifyDummy(pin ?? string.Empty);
            return new MemberCredentialVerificationResult(false, null, "invalid_credentials");
        }

        var normalizedUsername = NormalizeUsername(username);
        var member = await db.Members
            .AsNoTracking()
            .Include(m => m.Level)
            .Include(m => m.Wallet)
            .SingleOrDefaultAsync(m => m.Username == normalizedUsername, cancellationToken)
            .ConfigureAwait(false);

        if (member is null || member.Wallet is null)
        {
            pinHasher.VerifyDummy(pin);
            return new MemberCredentialVerificationResult(false, null, "invalid_credentials");
        }

        var validPin = pinHasher.VerifyPin(member, pin);
        if (!validPin)
        {
            return new MemberCredentialVerificationResult(false, null, "invalid_credentials");
        }

        if (!member.IsActive)
        {
            return new MemberCredentialVerificationResult(false, null, "member_inactive");
        }

        var info = new MemberAuthInfo(
            member.Id,
            member.Wallet.Id,
            member.Username,
            member.Name,
            member.Level?.Name,
            member.Level?.DiscountPercent ?? 0,
            member.IsActive);

        return new MemberCredentialVerificationResult(true, info, null);
    }

    internal static string NormalizeUsername(string username) => username.Trim().ToLowerInvariant();
}
