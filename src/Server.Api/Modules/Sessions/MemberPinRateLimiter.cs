using System.Collections.Concurrent;

namespace Server.Api.Modules.Sessions;

public sealed class MemberPinRateLimiter
{
    public const int MaxAttemptsPerWindow = 5;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly TimeProvider timeProvider;
    private readonly ConcurrentDictionary<Guid, Queue<DateTimeOffset>> attemptsByDevice = new();

    public MemberPinRateLimiter(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        this.timeProvider = timeProvider;
    }

    public bool IsRateLimited(Guid deviceId)
    {
        if (!attemptsByDevice.TryGetValue(deviceId, out var queue))
        {
            return false;
        }

        var cutoff = timeProvider.GetUtcNow() - Window;
        lock (queue)
        {
            Prune(queue, cutoff);
            return queue.Count >= MaxAttemptsPerWindow;
        }
    }

    public int RecordFailure(Guid deviceId)
    {
        var now = timeProvider.GetUtcNow();
        var cutoff = now - Window;
        var queue = attemptsByDevice.GetOrAdd(deviceId, static _ => new Queue<DateTimeOffset>());

        lock (queue)
        {
            Prune(queue, cutoff);
            queue.Enqueue(now);
            return queue.Count;
        }
    }

    public void Reset(Guid deviceId)
    {
        if (attemptsByDevice.TryGetValue(deviceId, out var queue))
        {
            lock (queue)
            {
                queue.Clear();
            }
        }
    }

    private static void Prune(Queue<DateTimeOffset> queue, DateTimeOffset cutoff)
    {
        while (queue.Count > 0 && queue.Peek() <= cutoff)
        {
            queue.Dequeue();
        }
    }
}
