using Microsoft.Extensions.Logging;
using Shared;

namespace Client.Service.State;

public sealed class SessionStateChangedEventArgs(
    ClientSessionState previousState,
    ClientSessionState newState,
    string reason) : EventArgs
{
    public ClientSessionState PreviousState { get; } = previousState;

    public ClientSessionState NewState { get; } = newState;

    public string Reason { get; } = reason;
}

/// <summary>
/// Explicit, thread-safe client session state machine using <see cref="ClientSessionState"/>.
/// Illegal transitions are logged and ignored without throwing.
/// </summary>
public sealed partial class SessionStateMachine
{
    private readonly Lock sync = new();
    private readonly ILogger<SessionStateMachine> logger;
    private ClientSessionState currentState = ClientSessionState.Booting;
    private ClientSessionState? stateBeforeOffline;

    public SessionStateMachine(ILogger<SessionStateMachine> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        this.logger = logger;
    }

    public event EventHandler<SessionStateChangedEventArgs>? StateChanged;

    public ClientSessionState CurrentState
    {
        get
        {
            lock (sync)
            {
                return currentState;
            }
        }
    }

    public ClientSessionState? StateBeforeOffline
    {
        get
        {
            lock (sync)
            {
                return stateBeforeOffline;
            }
        }
    }

    public bool TryTransition(ClientSessionState target, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        ClientSessionState previous;
        lock (sync)
        {
            previous = currentState;
            if (!CanTransition(previous, target, stateBeforeOffline))
            {
                LogIllegalTransition(logger, previous, target, reason);
                return false;
            }

            if (target == ClientSessionState.Offline)
            {
                stateBeforeOffline = previous;
            }
            else if (previous == ClientSessionState.Offline)
            {
                stateBeforeOffline = null;
            }

            currentState = target;
        }

        LogStateChanged(logger, previous, target, reason);
        StateChanged?.Invoke(this, new SessionStateChangedEventArgs(previous, target, reason));
        return true;
    }

    public bool RestoreFromOffline(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        ClientSessionState? restoreTarget;
        lock (sync)
        {
            restoreTarget = currentState == ClientSessionState.Offline
                ? stateBeforeOffline
                : null;
        }

        if (restoreTarget is null)
        {
            LogRestoreIgnored(logger, CurrentState, reason);
            return false;
        }

        return TryTransition(restoreTarget.Value, reason);
    }

    public bool LockSession(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        var state = CurrentState;
        if (state == ClientSessionState.Locked)
        {
            return true;
        }

        if (state is ClientSessionState.Booting or ClientSessionState.Closing)
        {
            return TryTransition(ClientSessionState.Locked, reason);
        }

        TryTransition(ClientSessionState.Closing, reason);
        return TryTransition(ClientSessionState.Locked, reason);
    }

    private static bool CanTransition(
        ClientSessionState current,
        ClientSessionState target,
        ClientSessionState? beforeOffline)
    {
        if (target == ClientSessionState.Offline)
        {
            return current != ClientSessionState.Offline;
        }

        if (target == ClientSessionState.Maintenance)
        {
            return current != ClientSessionState.Maintenance;
        }

        if (target == ClientSessionState.Closing)
        {
            return current != ClientSessionState.Closing;
        }

        if (current == ClientSessionState.Offline)
        {
            return beforeOffline == target;
        }

        return (current, target) switch
        {
            (ClientSessionState.Booting, ClientSessionState.Locked) => true,
            (ClientSessionState.Locked, ClientSessionState.Authenticating) => true,
            (ClientSessionState.Authenticating, ClientSessionState.Active) => true,
            (ClientSessionState.Active, ClientSessionState.Paused) => true,
            (ClientSessionState.Paused, ClientSessionState.Active) => true,
            (ClientSessionState.Active, ClientSessionState.Expiring) => true,
            (ClientSessionState.Expiring, ClientSessionState.Active) => true,
            (ClientSessionState.Closing, ClientSessionState.Locked) => true,
            _ => false,
        };
    }

    [LoggerMessage(EventId = 9020, Level = LogLevel.Information, Message = "Session state changed: {PreviousState} -> {NewState} ({Reason}).")]
    private static partial void LogStateChanged(ILogger logger, ClientSessionState previousState, ClientSessionState newState, string reason);

    [LoggerMessage(EventId = 9021, Level = LogLevel.Warning, Message = "Ignored illegal session state transition: {CurrentState} -> {TargetState} ({Reason}).")]
    private static partial void LogIllegalTransition(ILogger logger, ClientSessionState currentState, ClientSessionState targetState, string reason);

    [LoggerMessage(EventId = 9022, Level = LogLevel.Debug, Message = "Ignored RestoreFromOffline while in state {CurrentState} ({Reason}).")]
    private static partial void LogRestoreIgnored(ILogger logger, ClientSessionState currentState, string reason);
}
