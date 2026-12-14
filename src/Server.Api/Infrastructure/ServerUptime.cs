namespace Server.Api.Infrastructure;

public sealed class ServerUptime
{
    private readonly TimeProvider timeProvider;

    public ServerUptime(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        this.timeProvider = timeProvider;
        StartedAtUtc = timeProvider.GetUtcNow();
    }

    public DateTimeOffset StartedAtUtc { get; }

    public long GetUptimeSeconds()
    {
        var elapsed = timeProvider.GetUtcNow() - StartedAtUtc;
        return Math.Max(0L, (long)elapsed.TotalSeconds);
    }
}
