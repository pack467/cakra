using Shared;

namespace Server.Core.Auth;

public sealed class User
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Username { get; set; } = string.Empty;

    public string PasswordHash { get; set; } = string.Empty;

    public UserRole Role { get; set; } = UserRole.Operator;

    public string? TotpSecretEnc { get; set; }

    public bool IsActive { get; set; } = true;

    public int FailedAttempts { get; set; }

    public DateTimeOffset? LockedUntil { get; set; }
}
