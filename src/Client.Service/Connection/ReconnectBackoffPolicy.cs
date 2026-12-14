using Microsoft.AspNetCore.SignalR.Client;

namespace Client.Service.Connection;

/// <summary>
/// SignalR reconnect backoff policy: 0s, 2s, 5s, 10s, 30s, then 30s indefinitely.
/// </summary>
public sealed class ReconnectBackoffPolicy : IRetryPolicy
{
    private static readonly TimeSpan[] Schedule =
    [
        TimeSpan.Zero,
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(10),
        TimeSpan.FromSeconds(30),
    ];

    public static TimeSpan GetDelay(long previousRetryCount)
    {
        if (previousRetryCount <= 0)
        {
            return Schedule[0];
        }

        var idx = previousRetryCount >= Schedule.Length
            ? Schedule.Length - 1
            : (int)previousRetryCount;
        return Schedule[idx];
    }

    public TimeSpan? NextRetryDelay(RetryContext retryContext)
    {
        ArgumentNullException.ThrowIfNull(retryContext);
        return GetDelay(retryContext.PreviousRetryCount);
    }
}
