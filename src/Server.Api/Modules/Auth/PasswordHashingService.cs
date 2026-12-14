using Microsoft.AspNetCore.Identity;
using Server.Core.Auth;

namespace Server.Api.Modules.Auth;

public enum PasswordVerificationStatus
{
    Failed = 0,
    Success = 1,
    SuccessRehashNeeded = 2,
}

public interface IPasswordHashingService
{
    string HashPassword(User user, string password);

    PasswordVerificationStatus VerifyPassword(User user, string hashedPassword, string providedPassword);

    void VerifyDummyPassword(string providedPassword);
}

public sealed class PasswordHashingService : IPasswordHashingService
{
    private static readonly User DummyUser = new() { Username = "__dummy__" };
    private readonly PasswordHasher<User> innerHasher = new();
    private readonly string dummyHash;

    public PasswordHashingService()
    {
        dummyHash = innerHasher.HashPassword(DummyUser, "CakraDummyPassword!#2026");
    }

    public string HashPassword(User user, string password)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentException.ThrowIfNullOrEmpty(password);

        return innerHasher.HashPassword(user, password);
    }

    public PasswordVerificationStatus VerifyPassword(User user, string hashedPassword, string providedPassword)
    {
        ArgumentNullException.ThrowIfNull(user);

        if (string.IsNullOrEmpty(hashedPassword) || string.IsNullOrEmpty(providedPassword))
        {
            return PasswordVerificationStatus.Failed;
        }

        var result = innerHasher.VerifyHashedPassword(user, hashedPassword, providedPassword);
        return result switch
        {
            PasswordVerificationResult.Success => PasswordVerificationStatus.Success,
            PasswordVerificationResult.SuccessRehashNeeded => PasswordVerificationStatus.SuccessRehashNeeded,
            _ => PasswordVerificationStatus.Failed,
        };
    }

    public void VerifyDummyPassword(string providedPassword)
    {
        _ = innerHasher.VerifyHashedPassword(DummyUser, dummyHash, providedPassword ?? string.Empty);
    }
}
