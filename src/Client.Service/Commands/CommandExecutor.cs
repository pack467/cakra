using Client.Service.Configuration;
using Client.Service.Queue;
using Client.Service.State;
using Client.Service.Time;
using Microsoft.Extensions.Logging;
using Shared;
using Shared.Protocol;

namespace Client.Service.Commands;

public interface ICommandExecutor
{
    Task<CommandAck> ExecuteAsync(ServerCommand command, CancellationToken cancellationToken = default);
}

public sealed partial class CommandExecutor : ICommandExecutor, IDisposable
{
    public const int MinimumPowerNoticeSeconds = 10;

    private readonly System.Threading.Lock powerTimerSync = new();
    private readonly SessionStateMachine stateMachine;
    private readonly OfflinePolicyController offlinePolicy;
    private readonly IServerClock serverClock;
    private readonly CommandDeduplicationStore dedupStore;
    private readonly IEventQueue eventQueue;
    private readonly IPowerController powerController;
    private readonly ICommandAckSender ackSender;
    private readonly IShellNotificationSink shellNotifier;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<CommandExecutor> logger;
    private readonly ClientConfigStore? configStore;

    private ITimer? pendingPowerTimer;
    private bool disposed;

    public CommandExecutor(
        SessionStateMachine stateMachine,
        OfflinePolicyController offlinePolicy,
        IServerClock serverClock,
        CommandDeduplicationStore dedupStore,
        IEventQueue eventQueue,
        IPowerController powerController,
        ICommandAckSender ackSender,
        IShellNotificationSink shellNotifier,
        TimeProvider timeProvider,
        ILogger<CommandExecutor> logger,
        ClientConfigStore? configStore = null)
    {
        ArgumentNullException.ThrowIfNull(stateMachine);
        ArgumentNullException.ThrowIfNull(offlinePolicy);
        ArgumentNullException.ThrowIfNull(serverClock);
        ArgumentNullException.ThrowIfNull(dedupStore);
        ArgumentNullException.ThrowIfNull(eventQueue);
        ArgumentNullException.ThrowIfNull(powerController);
        ArgumentNullException.ThrowIfNull(ackSender);
        ArgumentNullException.ThrowIfNull(shellNotifier);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        this.stateMachine = stateMachine;
        this.offlinePolicy = offlinePolicy;
        this.serverClock = serverClock;
        this.dedupStore = dedupStore;
        this.eventQueue = eventQueue;
        this.powerController = powerController;
        this.ackSender = ackSender;
        this.shellNotifier = shellNotifier;
        this.timeProvider = timeProvider;
        this.logger = logger;
        this.configStore = configStore;
    }

    public async Task<CommandAck> ExecuteAsync(ServerCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (dedupStore.TryGet(command.CommandId, out var existingAck))
        {
            LogIdempotentReplay(logger, command.CommandId, command.GetType().Name);
            await SendOrQueueAckAsync(existingAck, cancellationToken).ConfigureAwait(false);
            return existingAck;
        }

        CommandAck ack;
        try
        {
            ack = await ExecuteCoreAsync(command, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogCommandExecutionFailed(logger, command.CommandId, command.GetType().Name, ex);
            ack = new CommandAck(command.CommandId, false, ex.Message);
        }

        await dedupStore.RecordAsync(ack, cancellationToken).ConfigureAwait(false);
        await SendOrQueueAckAsync(ack, cancellationToken).ConfigureAwait(false);
        return ack;
    }

    public void Dispose()
    {
        ITimer? toDispose;
        lock (powerTimerSync)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            toDispose = pendingPowerTimer;
            pendingPowerTimer = null;
        }

        toDispose?.Dispose();
    }

    private async Task<CommandAck> ExecuteCoreAsync(ServerCommand command, CancellationToken cancellationToken)
    {
        switch (command)
        {
            case Shared.Protocol.Lock:
                stateMachine.LockSession("server_command_lock");
                await shellNotifier.NotifyTimerUpdateAsync(0, null, null, cancellationToken).ConfigureAwait(false);
                LogCommandExecuted(logger, command.CommandId, nameof(Shared.Protocol.Lock));
                return new CommandAck(command.CommandId, true);

            case Unlock:
                TransitionToActive("server_command_unlock");
                LogCommandExecuted(logger, command.CommandId, nameof(Unlock));
                return new CommandAck(command.CommandId, true);

            case Message msg:
                await shellNotifier.NotifyMessageAsync(msg.Text, serverClock.ServerNowUtc, cancellationToken).ConfigureAwait(false);
                LogCommandExecuted(logger, command.CommandId, nameof(Message));
                return new CommandAck(command.CommandId, true);

            case Shutdown shutdown:
                return await HandlePowerCommandAsync(shutdown, isRestart: false, shutdown.DelaySeconds, cancellationToken)
                    .ConfigureAwait(false);

            case Restart restart:
                return await HandlePowerCommandAsync(restart, isRestart: true, restart.DelaySeconds, cancellationToken)
                    .ConfigureAwait(false);

            case SessionStart start:
                TransitionToActive("server_command_session_start");
                await shellNotifier.NotifyTimerUpdateAsync(
                    start.Session.RemainingSeconds,
                    start.Session.BalanceRupiah,
                    start.Session.MemberName,
                    cancellationToken).ConfigureAwait(false);
                LogCommandExecuted(logger, command.CommandId, nameof(SessionStart));
                return new CommandAck(command.CommandId, true);

            case SessionExtended extended:
                if (stateMachine.CurrentState == ClientSessionState.Expiring)
                {
                    stateMachine.TryTransition(ClientSessionState.Active, "server_command_session_extended");
                }

                await shellNotifier.NotifyTimerUpdateAsync(
                    extended.Session.RemainingSeconds,
                    extended.Session.BalanceRupiah,
                    extended.Session.MemberName,
                    cancellationToken).ConfigureAwait(false);
                LogCommandExecuted(logger, command.CommandId, nameof(SessionExtended));
                return new CommandAck(command.CommandId, true);

            case SessionEnd:
                stateMachine.LockSession("server_command_session_end");
                await shellNotifier.NotifyTimerUpdateAsync(0, null, null, cancellationToken).ConfigureAwait(false);
                LogCommandExecuted(logger, command.CommandId, nameof(SessionEnd));
                return new CommandAck(command.CommandId, true);

            case PolicyUpdate policyUpdate:
                if (OfflinePolicyController.TryParsePolicyUpdate(policyUpdate.Policy, out var mode, out var graceMinutes))
                {
                    offlinePolicy.ApplyPolicy(mode, graceMinutes);
                    if (configStore is not null)
                    {
                        var cfg = await configStore.LoadConfigAsync(cancellationToken).ConfigureAwait(false);
                        cfg.OfflinePolicy = mode;
                        cfg.OfflineGraceMinutes = graceMinutes;
                        await configStore.SaveConfigAsync(cfg, cancellationToken).ConfigureAwait(false);
                    }
                }

                LogCommandExecuted(logger, command.CommandId, nameof(PolicyUpdate));
                return new CommandAck(command.CommandId, true);

            case UpdateAvailable:
            case RemoteSessionRequest:
                LogUnsupportedCommand(logger, command.CommandId, command.GetType().Name);
                return new CommandAck(
                    command.CommandId,
                    false,
                    $"Command '{command.GetType().Name}' is not supported yet.");

            default:
                LogUnsupportedCommand(logger, command.CommandId, command.GetType().Name);
                return new CommandAck(
                    command.CommandId,
                    false,
                    $"Unknown command '{command.GetType().Name}'.");
        }
    }

    private async Task<CommandAck> HandlePowerCommandAsync(
        ServerCommand command,
        bool isRestart,
        int requestedDelaySeconds,
        CancellationToken cancellationToken)
    {
        if (!PowerCommandValidator.TryValidate(command, out var rejectionAck))
        {
            return rejectionAck!;
        }

        var effectiveDelay = Math.Max(MinimumPowerNoticeSeconds, requestedDelaySeconds);
        var actionLabel = isRestart ? "restart" : "mati";
        var notice = $"PC akan {actionLabel} dalam {effectiveDelay} detik atas perintah operator.";
        await shellNotifier.NotifyMessageAsync(notice, serverClock.ServerNowUtc, cancellationToken).ConfigureAwait(false);

        SchedulePowerAction(isRestart, TimeSpan.FromSeconds(effectiveDelay), command.CommandId);
        LogPowerScheduled(logger, command.CommandId, isRestart ? "Restart" : "Shutdown", effectiveDelay);
        return new CommandAck(command.CommandId, true);
    }

    private void SchedulePowerAction(bool isRestart, TimeSpan delay, Guid commandId)
    {
        ITimer? replaced;
        lock (powerTimerSync)
        {
            if (disposed)
            {
                return;
            }

            replaced = pendingPowerTimer;
            ITimer? created = null;
            created = timeProvider.CreateTimer(
                _ =>
                {
                    ITimer? toDispose = null;
                    lock (powerTimerSync)
                    {
                        if (ReferenceEquals(pendingPowerTimer, created))
                        {
                            pendingPowerTimer = null;
                            toDispose = created;
                        }
                    }

                    toDispose?.Dispose();
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            var reason = $"Cakra command {commandId:D}";
                            if (isRestart)
                            {
                                await powerController.RestartAsync(reason, CancellationToken.None).ConfigureAwait(false);
                            }
                            else
                            {
                                await powerController.ShutdownAsync(reason, CancellationToken.None).ConfigureAwait(false);
                            }
                        }
                        catch (Exception ex)
                        {
                            LogPowerExecutionError(logger, commandId, ex);
                        }
                    });
                },
                state: null,
                dueTime: delay,
                period: Timeout.InfiniteTimeSpan);

            pendingPowerTimer = created;
        }

        replaced?.Dispose();
    }

    private void TransitionToActive(string reason)
    {
        var current = stateMachine.CurrentState;
        if (current == ClientSessionState.Active)
        {
            return;
        }

        if (current == ClientSessionState.Booting)
        {
            stateMachine.TryTransition(ClientSessionState.Locked, reason);
            current = stateMachine.CurrentState;
        }

        if (current == ClientSessionState.Locked)
        {
            stateMachine.TryTransition(ClientSessionState.Authenticating, reason);
            stateMachine.TryTransition(ClientSessionState.Active, reason);
            return;
        }

        if (current is ClientSessionState.Authenticating or ClientSessionState.Paused or ClientSessionState.Expiring)
        {
            stateMachine.TryTransition(ClientSessionState.Active, reason);
        }
    }

    private async Task SendOrQueueAckAsync(CommandAck ack, CancellationToken cancellationToken)
    {
        var delivered = false;
        try
        {
            delivered = await ackSender.TrySendAckAsync(ack, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogAckSendFailed(logger, ack.CommandId, ex);
        }

        if (!delivered)
        {
            var queued = QueuedEvent.Create(QueuedEventKind.CommandAck, ack, serverClock.MonotonicUptimeMs);
            await eventQueue.EnqueueAsync(queued, CancellationToken.None).ConfigureAwait(false);
            LogAckQueuedOffline(logger, ack.CommandId);
        }
    }

    [LoggerMessage(EventId = 9051, Level = LogLevel.Information, Message = "Executed server command {CommandId} ({CommandType}).")]
    private static partial void LogCommandExecuted(ILogger logger, Guid commandId, string commandType);

    [LoggerMessage(EventId = 9052, Level = LogLevel.Information, Message = "Idempotent replay for command {CommandId} ({CommandType}): skipping execution and resending cached ACK.")]
    private static partial void LogIdempotentReplay(ILogger logger, Guid commandId, string commandType);

    [LoggerMessage(EventId = 9053, Level = LogLevel.Information, Message = "Scheduled {Action} for command {CommandId} in {DelaySeconds}s.")]
    private static partial void LogPowerScheduled(ILogger logger, Guid commandId, string action, int delaySeconds);

    [LoggerMessage(EventId = 9054, Level = LogLevel.Information, Message = "Command {CommandId} ({CommandType}) is not supported yet; returning negative ACK.")]
    private static partial void LogUnsupportedCommand(ILogger logger, Guid commandId, string commandType);

    [LoggerMessage(EventId = 9055, Level = LogLevel.Error, Message = "Error executing command {CommandId} ({CommandType}).")]
    private static partial void LogCommandExecutionFailed(ILogger logger, Guid commandId, string commandType, Exception exception);

    [LoggerMessage(EventId = 9056, Level = LogLevel.Error, Message = "Error executing scheduled power action for command {CommandId}.")]
    private static partial void LogPowerExecutionError(ILogger logger, Guid commandId, Exception exception);

    [LoggerMessage(EventId = 9057, Level = LogLevel.Warning, Message = "Failed sending CommandAck {CommandId} immediately; queuing for retry.")]
    private static partial void LogAckSendFailed(ILogger logger, Guid commandId, Exception exception);

    [LoggerMessage(EventId = 9058, Level = LogLevel.Information, Message = "Queued CommandAck {CommandId} into persistent EventQueue while offline.")]
    private static partial void LogAckQueuedOffline(ILogger logger, Guid commandId);
}
