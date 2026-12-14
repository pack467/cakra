using Server.Core.Auth;

namespace Server.Api.Modules.Auth;

public static class LoginLockoutPolicy
{
    public const int MaxFailedAttempts = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    public static bool IsLockedOut(User user, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.LockedUntil.HasValue && user.LockedUntil.Value > nowUtc;
    }

    public static bool RecordFailedAttempt(User user, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(user);

        if (user.LockedUntil.HasValue && user.LockedUntil.Value <= nowUtc)
        {
            user.FailedAttempts = 0;
            user.LockedUntil = null;
        }

        user.FailedAttempts++;

        if (user.FailedAttempts >= MaxFailedAttempts)
        {
            user.LockedUntil = nowUtc.Add(LockoutDuration);
            return true;
        }

        return false;
    }

    public static void ResetOnSuccess(User user)
    {
        ArgumentNullException.ThrowIfNull(user);
        user.FailedAttempts = 0;
        user.LockedUntil = null;
    }

    public static int GetRemainingLockoutSeconds(User user, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(user);

        if (!user.LockedUntil.HasValue || user.LockedUntil.Value <= nowUtc)
        {
            return 0;
        }

        var remaining = user.LockedUntil.Value - nowUtc;
        return (int)Math.Ceiling(remaining.TotalSeconds);
    }
}
