namespace Server.Api.Modules.Devices;

public readonly record struct ConnectionRegistrationResult(
    bool ReplacedPrevious,
    bool CancelledDisconnectGrace);

public sealed class ConnectionRegistry : IDisposable
{
    private readonly Lock sync = new();
    private readonly Dictionary<Guid, ActiveConnection> connections = [];
    private readonly Dictionary<Guid, ITimer> pendingGraceTimers = [];
    private readonly TimeProvider timeProvider;
    private bool disposed;

    public ConnectionRegistry(TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        this.timeProvider = timeProvider;
    }

    public ConnectionRegistrationResult Register(Guid deviceId, string connectionId, Action abortConnection)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);
        ArgumentNullException.ThrowIfNull(abortConnection);

        Action? previousAbort = null;
        ITimer? cancelledGrace = null;
        var replaced = false;

        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);

            if (pendingGraceTimers.Remove(deviceId, out var existingTimer))
            {
                cancelledGrace = existingTimer;
            }

            if (connections.TryGetValue(deviceId, out var previous)
                && !string.Equals(previous.ConnectionId, connectionId, StringComparison.Ordinal))
            {
                previousAbort = previous.Abort;
                replaced = true;
            }

            connections[deviceId] = new ActiveConnection(connectionId, abortConnection);
        }

        cancelledGrace?.Dispose();
        previousAbort?.Invoke();

        return new ConnectionRegistrationResult(replaced, cancelledGrace is not null);
    }

    public bool Unregister(Guid deviceId, string connectionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionId);

        lock (sync)
        {
            if (connections.TryGetValue(deviceId, out var current)
                && string.Equals(current.ConnectionId, connectionId, StringComparison.Ordinal))
            {
                connections.Remove(deviceId);
                return true;
            }

            return false;
        }
    }

    public bool TryGetConnectionId(Guid deviceId, out string connectionId)
    {
        lock (sync)
        {
            if (connections.TryGetValue(deviceId, out var active))
            {
                connectionId = active.ConnectionId;
                return true;
            }

            connectionId = string.Empty;
            return false;
        }
    }

    public bool IsConnected(Guid deviceId)
    {
        lock (sync)
        {
            return connections.ContainsKey(deviceId);
        }
    }

    public bool HasPendingDisconnectGrace(Guid deviceId)
    {
        lock (sync)
        {
            return pendingGraceTimers.ContainsKey(deviceId);
        }
    }

    public void ScheduleDisconnectGrace(Guid deviceId, TimeSpan gracePeriod, Func<Task> onGraceElapsed)
    {
        ArgumentNullException.ThrowIfNull(onGraceElapsed);

        ITimer? replacedTimer = null;

        lock (sync)
        {
            if (disposed || connections.ContainsKey(deviceId))
            {
                return;
            }

            if (pendingGraceTimers.Remove(deviceId, out var existing))
            {
                replacedTimer = existing;
            }

            ITimer? created = null;
            created = timeProvider.CreateTimer(
                _ =>
                {
                    var shouldRun = false;
                    ITimer? timerToDispose = null;

                    lock (sync)
                    {
                        if (!disposed
                            && !connections.ContainsKey(deviceId)
                            && pendingGraceTimers.TryGetValue(deviceId, out var tracked)
                            && ReferenceEquals(tracked, created))
                        {
                            pendingGraceTimers.Remove(deviceId);
                            timerToDispose = tracked;
                            shouldRun = true;
                        }
                    }

                    timerToDispose?.Dispose();

                    if (shouldRun)
                    {
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                await onGraceElapsed().ConfigureAwait(false);
                            }
                            catch (Exception)
                            {
                                // Grace callback logs its own failures; never crash the timer thread.
                            }
                        });
                    }
                },
                state: null,
                dueTime: gracePeriod,
                period: Timeout.InfiniteTimeSpan);

            pendingGraceTimers[deviceId] = created;
        }

        replacedTimer?.Dispose();
    }

    public bool AbortAndRemove(Guid deviceId)
    {
        Action? abort = null;
        ITimer? timer = null;

        lock (sync)
        {
            if (pendingGraceTimers.Remove(deviceId, out var existingTimer))
            {
                timer = existingTimer;
            }

            if (connections.Remove(deviceId, out var active))
            {
                abort = active.Abort;
            }
        }

        timer?.Dispose();
        abort?.Invoke();
        return abort is not null;
    }

    public void Dispose()
    {
        List<ITimer> timersToDispose;
        lock (sync)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            timersToDispose = [.. pendingGraceTimers.Values];
            pendingGraceTimers.Clear();
            connections.Clear();
        }

        foreach (var timer in timersToDispose)
        {
            timer.Dispose();
        }
    }

    private sealed record ActiveConnection(string ConnectionId, Action Abort);
}
