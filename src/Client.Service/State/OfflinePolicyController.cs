using System.Text.Json;
using Client.Service.Configuration;
using Microsoft.Extensions.Logging;
using Shared;

namespace Client.Service.State;

public sealed partial class OfflinePolicyController : IDisposable
{
    private readonly Lock sync = new();
    private readonly SessionStateMachine stateMachine;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<OfflinePolicyController> logger;

    private OfflinePolicyMode mode;
    private int graceMinutes;
    private ITimer? activeGraceTimer;
    private bool disposed;

    public OfflinePolicyController(
        SessionStateMachine stateMachine,
        TimeProvider timeProvider,
        OfflinePolicyMode initialMode,
        int initialGraceMinutes,
        ILogger<OfflinePolicyController> logger)
    {
        ArgumentNullException.ThrowIfNull(stateMachine);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        this.stateMachine = stateMachine;
        this.timeProvider = timeProvider;
        this.logger = logger;
        mode = initialMode;
        graceMinutes = Math.Clamp(initialGraceMinutes, 1, 1_440);
    }

    public OfflinePolicyMode Mode
    {
        get
        {
            lock (sync)
            {
                return mode;
            }
        }
    }

    public int GraceMinutes
    {
        get
        {
            lock (sync)
            {
                return graceMinutes;
            }
        }
    }

    public void ApplyPolicy(OfflinePolicyMode newMode, int newGraceMinutes)
    {
        var clampedMinutes = Math.Clamp(newGraceMinutes, 1, 1_440);
        lock (sync)
        {
            mode = newMode;
            graceMinutes = clampedMinutes;
        }

        LogPolicyUpdated(logger, newMode, clampedMinutes);
    }

    public void OnDisconnected()
    {
        var previousState = stateMachine.CurrentState;
        if (previousState == ClientSessionState.Offline)
        {
            return;
        }

        if (!stateMachine.TryTransition(ClientSessionState.Offline, "server_disconnected"))
        {
            return;
        }

        var hadActiveSession = previousState is ClientSessionState.Active
            or ClientSessionState.Paused
            or ClientSessionState.Expiring
            or ClientSessionState.Authenticating;

        if (!hadActiveSession)
        {
            return;
        }

        OfflinePolicyMode currentMode;
        int currentGraceMinutes;
        lock (sync)
        {
            if (disposed)
            {
                return;
            }

            currentMode = mode;
            currentGraceMinutes = graceMinutes;
        }

        switch (currentMode)
        {
            case OfflinePolicyMode.LockImmediately:
                LogLockImmediately(logger);
                stateMachine.LockSession("offline_policy_lock_immediately");
                break;

            case OfflinePolicyMode.GraceThenLock:
                StartGraceTimer(TimeSpan.FromMinutes(currentGraceMinutes));
                break;

            case OfflinePolicyMode.ContinueAndReconcile:
                LogContinueAndReconcile(logger);
                break;
        }
    }

    public void OnReconnected()
    {
        CancelGraceTimer();

        if (stateMachine.CurrentState == ClientSessionState.Offline)
        {
            stateMachine.RestoreFromOffline("server_reconnected");
        }
    }

    public static bool TryParsePolicyUpdate(
        JsonElement policyElement,
        out OfflinePolicyMode parsedMode,
        out int parsedGraceMinutes)
    {
        parsedMode = OfflinePolicyMode.GraceThenLock;
        parsedGraceMinutes = 10;

        if (policyElement.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        var foundAny = false;
        if (TryGetPropertyCaseInsensitive(policyElement, "offlinePolicy", out var modeProp)
            && modeProp.ValueKind == JsonValueKind.String
            && Enum.TryParse<OfflinePolicyMode>(modeProp.GetString(), ignoreCase: true, out var modeValue))
        {
            parsedMode = modeValue;
            foundAny = true;
        }

        if (TryGetPropertyCaseInsensitive(policyElement, "offlineGraceMinutes", out var graceProp)
            && graceProp.ValueKind == JsonValueKind.Number
            && graceProp.TryGetInt32(out var minutes)
            && minutes >= 1)
        {
            parsedGraceMinutes = Math.Clamp(minutes, 1, 1_440);
            foundAny = true;
        }

        return foundAny;
    }

    public void Dispose()
    {
        ITimer? timerToDispose;
        lock (sync)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            timerToDispose = activeGraceTimer;
            activeGraceTimer = null;
        }

        timerToDispose?.Dispose();
    }

    private void StartGraceTimer(TimeSpan duration)
    {
        ITimer? replaced;
        lock (sync)
        {
            if (disposed)
            {
                return;
            }

            replaced = activeGraceTimer;
            ITimer? created = null;
            created = timeProvider.CreateTimer(
                _ =>
                {
                    var shouldLock = false;
                    ITimer? toDispose = null;
                    lock (sync)
                    {
                        if (!disposed && ReferenceEquals(activeGraceTimer, created))
                        {
                            activeGraceTimer = null;
                            toDispose = created;
                            shouldLock = true;
                        }
                    }

                    toDispose?.Dispose();
                    if (shouldLock && stateMachine.CurrentState == ClientSessionState.Offline)
                    {
                        LogGraceExpiredLocking(logger, duration.TotalMinutes);
                        stateMachine.LockSession("offline_grace_expired");
                    }
                },
                state: null,
                dueTime: duration,
                period: Timeout.InfiniteTimeSpan);

            activeGraceTimer = created;
        }

        replaced?.Dispose();
        LogGraceStarted(logger, duration.TotalMinutes);
    }

    private void CancelGraceTimer()
    {
        ITimer? toDispose;
        lock (sync)
        {
            toDispose = activeGraceTimer;
            activeGraceTimer = null;
        }

        toDispose?.Dispose();
    }

    private static bool TryGetPropertyCaseInsensitive(JsonElement obj, string name, out JsonElement value)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    [LoggerMessage(EventId = 9030, Level = LogLevel.Information, Message = "Offline policy updated: Mode={Mode}, GraceMinutes={GraceMinutes}.")]
    private static partial void LogPolicyUpdated(ILogger logger, OfflinePolicyMode mode, int graceMinutes);

    [LoggerMessage(EventId = 9031, Level = LogLevel.Warning, Message = "Offline policy LockImmediately triggered: locking active session now.")]
    private static partial void LogLockImmediately(ILogger logger);

    [LoggerMessage(EventId = 9032, Level = LogLevel.Information, Message = "Offline policy GraceThenLock: starting {GraceMinutes:F0}-minute grace timer.")]
    private static partial void LogGraceStarted(ILogger logger, double graceMinutes);

    [LoggerMessage(EventId = 9033, Level = LogLevel.Warning, Message = "Offline grace period ({GraceMinutes:F0} minutes) expired: locking session.")]
    private static partial void LogGraceExpiredLocking(ILogger logger, double graceMinutes);

    [LoggerMessage(EventId = 9034, Level = LogLevel.Information, Message = "Offline policy ContinueAndReconcile: keeping active session running until server reconnects.")]
    private static partial void LogContinueAndReconcile(ILogger logger);
}
