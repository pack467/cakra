using Microsoft.AspNetCore.Identity;
using Server.Core.Members;

namespace Server.Api.Modules.Members;

public sealed class MemberPinHashingService
{
    private readonly PasswordHasher<Member> hasher = new();
    private readonly Member dummyMember = new() { Username = "__dummy__" };
    private readonly string dummyPinHash;

    public MemberPinHashingService()
    {
        dummyPinHash = hasher.HashPassword(dummyMember, "000000");
    }

    public string HashPin(Member member, string pin)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentException.ThrowIfNullOrWhiteSpace(pin);
        return hasher.HashPassword(member, pin);
    }

    public bool VerifyPin(Member member, string providedPin)
    {
        ArgumentNullException.ThrowIfNull(member);
        if (string.IsNullOrEmpty(providedPin) || string.IsNullOrWhiteSpace(member.PinHash))
        {
            VerifyDummy(providedPin ?? string.Empty);
            return false;
        }

        var result = hasher.VerifyHashedPassword(member, member.PinHash, providedPin);
        return result is PasswordVerificationResult.Success or PasswordVerificationResult.SuccessRehashNeeded;
    }

    public void VerifyDummy(string providedPin)
    {
        _ = hasher.VerifyHashedPassword(dummyMember, dummyPinHash, providedPin ?? string.Empty);
    }
}
