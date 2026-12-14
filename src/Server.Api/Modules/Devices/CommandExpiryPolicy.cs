using Shared.Protocol;

namespace Server.Api.Modules.Devices;

public static class CommandExpiryPolicy
{
    public static readonly TimeSpan MessageExpiry = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan DefaultExpiry = TimeSpan.FromHours(24);

    public static TimeSpan GetExpiryWindow(string commandType) =>
        string.Equals(commandType, nameof(Message), StringComparison.Ordinal)
            ? MessageExpiry
            : DefaultExpiry;

    public static bool IsExpired(string commandType, DateTimeOffset issuedAtUtc, DateTimeOffset nowUtc)
    {
        var window = GetExpiryWindow(commandType);
        return nowUtc - issuedAtUtc >= window;
    }
}
