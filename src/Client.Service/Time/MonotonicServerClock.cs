namespace Client.Service.Time;

public interface IServerClock
{
    bool IsSynchronized { get; }

    DateTimeOffset? ServerNowUtc { get; }

    long MonotonicUptimeMs { get; }

    TimeSpan? LastRtt { get; }

    long GetMonotonicTimestamp();

    void Sync(DateTimeOffset serverTimeUtc, long requestStartTimestamp, long responseReceivedTimestamp);

    long? ComputeRemainingSeconds(DateTimeOffset sessionEndsAtUtc);
}

/// <summary>
/// Computes authoritative server time from monotonic timestamps (<see cref="TimeProvider.GetTimestamp"/>)
/// plus the last synced server anchor. Completely immune to Windows wall-clock tampering.
/// </summary>
public sealed class MonotonicServerClock : IServerClock
{
    private static readonly TimeSpan StepSnapThreshold = TimeSpan.FromSeconds(2);
    private const double EwmaAlpha = 0.25;

    private readonly Lock sync = new();
    private readonly TimeProvider timeProvider;
    private readonly long bootTimestamp;

    private bool isSynchronized;
    private DateTimeOffset anchorServerUtc;
    private long anchorTimestamp;
    private TimeSpan? lastRtt;

    public MonotonicServerClock(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        this.timeProvider = timeProvider;
        bootTimestamp = timeProvider.GetTimestamp();
    }

    public bool IsSynchronized
    {
        get
        {
            lock (sync)
            {
                return isSynchronized;
            }
        }
    }

    public TimeSpan? LastRtt
    {
        get
        {
            lock (sync)
            {
                return lastRtt;
            }
        }
    }

    public long MonotonicUptimeMs
    {
        get
        {
            var elapsed = timeProvider.GetElapsedTime(bootTimestamp);
            return elapsed <= TimeSpan.Zero ? 0L : (long)elapsed.TotalMilliseconds;
        }
    }

    public DateTimeOffset? ServerNowUtc
    {
        get
        {
            lock (sync)
            {
                if (!isSynchronized)
                {
                    return null;
                }

                var elapsed = timeProvider.GetElapsedTime(anchorTimestamp);
                return anchorServerUtc + elapsed;
            }
        }
    }

    public long GetMonotonicTimestamp() => timeProvider.GetTimestamp();

    public void Sync(DateTimeOffset serverTimeUtc, long requestStartTimestamp, long responseReceivedTimestamp)
    {
        var rawRtt = timeProvider.GetElapsedTime(requestStartTimestamp, responseReceivedTimestamp);
        var rtt = rawRtt < TimeSpan.Zero ? TimeSpan.Zero : rawRtt;
        var estimatedAtReceipt = serverTimeUtc.ToUniversalTime() + TimeSpan.FromTicks(rtt.Ticks / 2);

        lock (sync)
        {
            lastRtt = rtt;

            if (!isSynchronized)
            {
                anchorServerUtc = estimatedAtReceipt;
                anchorTimestamp = responseReceivedTimestamp;
                isSynchronized = true;
                return;
            }

            var predictedAtReceipt = anchorServerUtc + timeProvider.GetElapsedTime(anchorTimestamp, responseReceivedTimestamp);
            var deltaTicks = (estimatedAtReceipt - predictedAtReceipt).Ticks;

            if (Math.Abs(deltaTicks) >= StepSnapThreshold.Ticks)
            {
                anchorServerUtc = estimatedAtReceipt;
            }
            else
            {
                var smoothedTicks = (long)(deltaTicks * EwmaAlpha);
                anchorServerUtc = predictedAtReceipt + TimeSpan.FromTicks(smoothedTicks);
            }

            anchorTimestamp = responseReceivedTimestamp;
        }
    }

    public long? ComputeRemainingSeconds(DateTimeOffset sessionEndsAtUtc)
    {
        var nowUtc = ServerNowUtc;
        if (!nowUtc.HasValue)
        {
            return null;
        }

        var remaining = sessionEndsAtUtc.ToUniversalTime() - nowUtc.Value;
        return remaining <= TimeSpan.Zero ? 0L : (long)remaining.TotalSeconds;
    }
}
