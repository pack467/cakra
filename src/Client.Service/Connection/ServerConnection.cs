using Client.Service.Commands;
using Client.Service.Configuration;
using Client.Service.Pairing;
using Client.Service.Queue;
using Client.Service.State;
using Client.Service.Time;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using Shared;
using Shared.Protocol;

namespace Client.Service.Connection;

public interface IServerEventSender
{
    Task SendTamperEventAsync(TamperEvent tamperEvent, CancellationToken cancellationToken = default);

    Task<bool> SendLoginRequestAsync(LoginRequest request, CancellationToken cancellationToken = default);

    Task SendLogoutRequestAsync(LogoutRequest request, CancellationToken cancellationToken = default);

    Task SendChatMessageAsync(ChatMessage message, CancellationToken cancellationToken = default);
}

public sealed partial class ServerConnection : ICommandAckSender, IServerEventSender, IDisposable
{
    private readonly ClientOptions options;
    private readonly ISignalRClientTransportFactory transportFactory;
    private readonly SessionStateMachine stateMachine;
    private readonly OfflinePolicyController offlinePolicy;
    private readonly IServerClock serverClock;
    private readonly IEventQueue eventQueue;
    private readonly IShellNotificationSink shellNotifier;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<ServerConnection> logger;

    private ISignalRClientTransport? activeTransport;
    private PairedDeviceCredentials? activeCredentials;
    private volatile bool isWaitingForStartRetry;

    public ServerConnection(
        ClientOptions options,
        ISignalRClientTransportFactory transportFactory,
        SessionStateMachine stateMachine,
        OfflinePolicyController offlinePolicy,
        IServerClock serverClock,
        IEventQueue eventQueue,
        IShellNotificationSink shellNotifier,
        TimeProvider timeProvider,
        ILogger<ServerConnection> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(transportFactory);
        ArgumentNullException.ThrowIfNull(stateMachine);
        ArgumentNullException.ThrowIfNull(offlinePolicy);
        ArgumentNullException.ThrowIfNull(serverClock);
        ArgumentNullException.ThrowIfNull(eventQueue);
        ArgumentNullException.ThrowIfNull(shellNotifier);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        this.options = options;
        this.transportFactory = transportFactory;
        this.stateMachine = stateMachine;
        this.offlinePolicy = offlinePolicy;
        this.serverClock = serverClock;
        this.eventQueue = eventQueue;
        this.shellNotifier = shellNotifier;
        this.timeProvider = timeProvider;
        this.logger = logger;
    }

    public bool IsWaitingForStartRetry => isWaitingForStartRetry;

    public bool IsConnected => activeTransport?.IsConnected == true;

    public async Task RunAsync(
        PairedDeviceCredentials credentials,
        ICommandExecutor commandExecutor,
        CancellationToken stoppingToken)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        ArgumentNullException.ThrowIfNull(commandExecutor);

        activeCredentials = credentials;
        await using var transport = transportFactory.Create(credentials, options);
        activeTransport = transport;

        transport.OnCommand(cmd => ExecuteIncomingCommandSafeAsync(commandExecutor, cmd, stoppingToken));
        transport.Reconnecting += ex =>
        {
            LogReconnecting(logger, ex?.Message ?? "Connection lost");
            offlinePolicy.OnDisconnected();
            return Task.CompletedTask;
        };
        transport.Reconnected += async connectionId =>
        {
            LogReconnected(logger, connectionId ?? "unknown");
            await HandleConnectedAsync(transport, credentials, stoppingToken).ConfigureAwait(false);
        };
        var closedUnexpectedly = false;
        transport.Closed += ex =>
        {
            if (!stoppingToken.IsCancellationRequested)
            {
                LogConnectionClosed(logger, ex?.Message ?? "Closed by server");
                offlinePolicy.OnDisconnected();
                closedUnexpectedly = true;
            }

            return Task.CompletedTask;
        };

        try
        {
            await ConnectWithRetryAsync(transport, credentials, stoppingToken).ConfigureAwait(false);
            await HandleConnectedAsync(transport, credentials, stoppingToken).ConfigureAwait(false);

            using var heartbeatTimer = new PeriodicTimer(
                TimeSpan.FromSeconds(ProtocolConstants.HeartbeatIntervalSeconds),
                timeProvider);

            while (await heartbeatTimer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                if (closedUnexpectedly && !transport.IsConnected)
                {
                    closedUnexpectedly = false;
                    await ConnectWithRetryAsync(transport, credentials, stoppingToken).ConfigureAwait(false);
                    await HandleConnectedAsync(transport, credentials, stoppingToken).ConfigureAwait(false);
                    continue;
                }

                if (!transport.IsConnected)
                {
                    continue;
                }

                await SendHeartbeatOnceAsync(transport, credentials, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal graceful shutdown.
        }
        finally
        {
            activeTransport = null;
            try
            {
                await transport.StopAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                LogStopTransportError(logger, ex);
            }
        }
    }

    public async Task<bool> TrySendAckAsync(CommandAck ack, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ack);
        var transport = activeTransport;
        if (transport is null || !transport.IsConnected)
        {
            return false;
        }

        try
        {
            await transport.InvokeCommandAckAsync(ack, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (HubException ex)
        {
            LogHubRejectedMessage(logger, nameof(IClientHub.CommandAck), ex.Message);
            return true; // Server rejected protocol payload; do not loop forever.
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogSendTransientFailure(logger, nameof(IClientHub.CommandAck), ex);
            return false;
        }
    }

    public async Task SendTamperEventAsync(TamperEvent tamperEvent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tamperEvent);
        var transport = activeTransport;
        if (transport is not null && transport.IsConnected)
        {
            try
            {
                await transport.InvokeTamperEventAsync(tamperEvent, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (HubException ex)
            {
                LogHubRejectedMessage(logger, nameof(IClientHub.TamperEvent), ex.Message);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogSendTransientFailure(logger, nameof(IClientHub.TamperEvent), ex);
            }
        }

        await eventQueue
            .EnqueueAsync(
                QueuedEvent.Create(QueuedEventKind.TamperEvent, tamperEvent, serverClock.MonotonicUptimeMs),
                CancellationToken.None)
            .ConfigureAwait(false);
    }

    public async Task<bool> SendLoginRequestAsync(LoginRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var enteredAuthenticating = stateMachine.CurrentState == ClientSessionState.Locked
            && stateMachine.TryTransition(ClientSessionState.Authenticating, "client_login_request");

        var transport = activeTransport;
        if (transport is null || !transport.IsConnected)
        {
            if (enteredAuthenticating)
            {
                stateMachine.LockSession("login_offline");
            }

            await shellNotifier
                .NotifyMessageAsync(
                    "Server tidak terhubung. Login member memerlukan koneksi server.",
                    serverClock.ServerNowUtc,
                    cancellationToken)
                .ConfigureAwait(false);
            return false;
        }

        try
        {
            await transport.InvokeLoginRequestAsync(request, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (HubException ex)
        {
            LogHubRejectedMessage(logger, nameof(IClientHub.LoginRequest), ex.Message);
            if (enteredAuthenticating)
            {
                stateMachine.LockSession("login_rejected");
            }

            await shellNotifier
                .NotifyMessageAsync(ExtractHubErrorMessage(ex.Message), serverClock.ServerNowUtc, cancellationToken)
                .ConfigureAwait(false);
            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogSendTransientFailure(logger, nameof(IClientHub.LoginRequest), ex);
            if (enteredAuthenticating)
            {
                stateMachine.LockSession("login_failed");
            }

            await shellNotifier
                .NotifyMessageAsync(
                    "Gagal menghubungi server untuk login. Coba lagi sebentar.",
                    serverClock.ServerNowUtc,
                    cancellationToken)
                .ConfigureAwait(false);
            return false;
        }
    }

    public async Task SendLogoutRequestAsync(LogoutRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var transport = activeTransport;
        if (transport is not null && transport.IsConnected)
        {
            try
            {
                await transport.InvokeLogoutRequestAsync(request, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (HubException ex)
            {
                LogHubRejectedMessage(logger, nameof(IClientHub.LogoutRequest), ex.Message);
                await shellNotifier
                    .NotifyMessageAsync(ExtractHubErrorMessage(ex.Message), serverClock.ServerNowUtc, cancellationToken)
                    .ConfigureAwait(false);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogSendTransientFailure(logger, nameof(IClientHub.LogoutRequest), ex);
            }
        }

        await eventQueue
            .EnqueueAsync(
                QueuedEvent.Create(QueuedEventKind.LogoutRequest, request, serverClock.MonotonicUptimeMs),
                CancellationToken.None)
            .ConfigureAwait(false);
    }

    private static string ExtractHubErrorMessage(string rawMessage)
    {
        if (string.IsNullOrWhiteSpace(rawMessage))
        {
            return "Permintaan ditolak oleh server.";
        }

        const string marker = "HubException:";
        var idx = rawMessage.LastIndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (idx >= 0 && idx + marker.Length < rawMessage.Length)
        {
            return rawMessage[(idx + marker.Length)..].Trim();
        }

        return rawMessage.Trim();
    }

    public async Task SendChatMessageAsync(ChatMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        var transport = activeTransport;
        if (transport is not null && transport.IsConnected)
        {
            try
            {
                await transport.InvokeChatMessageAsync(message, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (HubException ex)
            {
                LogHubRejectedMessage(logger, nameof(IClientHub.ChatMessage), ex.Message);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogSendTransientFailure(logger, nameof(IClientHub.ChatMessage), ex);
            }
        }

        await eventQueue
            .EnqueueAsync(
                QueuedEvent.Create(QueuedEventKind.ChatMessage, message, serverClock.MonotonicUptimeMs),
                CancellationToken.None)
            .ConfigureAwait(false);
    }

    public void Dispose()
    {
        activeTransport = null;
        activeCredentials = null;
    }

    private async Task ConnectWithRetryAsync(
        ISignalRClientTransport transport,
        PairedDeviceCredentials credentials,
        CancellationToken cancellationToken)
    {
        long attempt = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await transport.StartAsync(cancellationToken).ConfigureAwait(false);
                LogConnected(logger, credentials.ServerUrl, credentials.DeviceId);
                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                var delay = ReconnectBackoffPolicy.GetDelay(attempt++);
                LogInitialConnectFailed(logger, credentials.ServerUrl, delay.TotalSeconds, ex);

                if (delay > TimeSpan.Zero)
                {
                    await WaitDelayAsync(delay, cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }

    private async Task HandleConnectedAsync(
        ISignalRClientTransport transport,
        PairedDeviceCredentials credentials,
        CancellationToken cancellationToken)
    {
        try
        {
            var hello = new Hello(
                DeviceId: credentials.DeviceId,
                ClientVersion: options.ClientVersion,
                Hostname: credentials.Identity.Hostname,
                MacAddress: credentials.Identity.MacAddress);

            await transport.InvokeHelloAsync(hello, cancellationToken).ConfigureAwait(false);
            LogHelloSent(logger, credentials.DeviceId, ProtocolConstants.ProtocolVersion);
        }
        catch (HubException ex)
        {
            LogHubRejectedMessage(logger, nameof(IClientHub.Hello), ex.Message);
            return;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogSendTransientFailure(logger, nameof(IClientHub.Hello), ex);
            return;
        }

        offlinePolicy.OnReconnected();

        await eventQueue.FlushAsync(
            (evt, ct) => DispatchQueuedEventAsync(transport, evt, ct),
            cancellationToken).ConfigureAwait(false);

        await SendHeartbeatOnceAsync(transport, credentials, cancellationToken).ConfigureAwait(false);
    }

    private async Task SendHeartbeatOnceAsync(
        ISignalRClientTransport transport,
        PairedDeviceCredentials credentials,
        CancellationToken cancellationToken)
    {
        try
        {
            var startTs = serverClock.GetMonotonicTimestamp();
            var heartbeat = new Heartbeat(
                credentials.DeviceId,
                stateMachine.CurrentState,
                serverClock.MonotonicUptimeMs);

            var reply = await transport.InvokeHeartbeatAsync(heartbeat, cancellationToken).ConfigureAwait(false);
            var recvTs = serverClock.GetMonotonicTimestamp();

            serverClock.Sync(reply.ServerTimeUtc, startTs, recvTs);

            if (reply.Session is { } session)
            {
                await shellNotifier.NotifyTimerUpdateAsync(
                    session.RemainingSeconds,
                    session.BalanceRupiah,
                    session.MemberName,
                    cancellationToken).ConfigureAwait(false);
            }
        }
        catch (HubException ex)
        {
            LogHubRejectedMessage(logger, nameof(IClientHub.Heartbeat), ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogSendTransientFailure(logger, nameof(IClientHub.Heartbeat), ex);
        }
    }

    private async Task<bool> DispatchQueuedEventAsync(
        ISignalRClientTransport transport,
        QueuedEvent evt,
        CancellationToken cancellationToken)
    {
        if (!transport.IsConnected)
        {
            return false;
        }

        try
        {
            switch (evt.Kind)
            {
                case QueuedEventKind.CommandAck:
                    if (evt.DeserializePayload<CommandAck>() is { } ack)
                    {
                        await transport.InvokeCommandAckAsync(ack, cancellationToken).ConfigureAwait(false);
                    }

                    return true;

                case QueuedEventKind.TamperEvent:
                    if (evt.DeserializePayload<TamperEvent>() is { } tamper)
                    {
                        await transport.InvokeTamperEventAsync(tamper, cancellationToken).ConfigureAwait(false);
                    }

                    return true;

                case QueuedEventKind.LogoutRequest:
                    if (evt.DeserializePayload<LogoutRequest>() is { } logout)
                    {
                        await transport.InvokeLogoutRequestAsync(logout, cancellationToken).ConfigureAwait(false);
                    }

                    return true;

                case QueuedEventKind.ChatMessage:
                    if (evt.DeserializePayload<ChatMessage>() is { } chat)
                    {
                        await transport.InvokeChatMessageAsync(chat, cancellationToken).ConfigureAwait(false);
                    }

                    return true;

                case QueuedEventKind.PrintEvent:
                    if (evt.DeserializePayload<PrintEvent>() is { } print)
                    {
                        await transport.InvokePrintEventAsync(print, cancellationToken).ConfigureAwait(false);
                    }

                    return true;

                default:
                    return true;
            }
        }
        catch (HubException ex)
        {
            LogHubRejectedMessage(logger, evt.Kind.ToString(), ex.Message);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogSendTransientFailure(logger, evt.Kind.ToString(), ex);
            return false;
        }
    }

    private async Task ExecuteIncomingCommandSafeAsync(
        ICommandExecutor commandExecutor,
        ServerCommand command,
        CancellationToken cancellationToken)
    {
        try
        {
            await commandExecutor.ExecuteAsync(command, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogIncomingCommandError(logger, command.CommandId, command.GetType().Name, ex);
        }
    }

    private async Task WaitDelayAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var reg = cancellationToken.Register(static state => ((TaskCompletionSource)state!).TrySetCanceled(), tcs);
        await using var timer = timeProvider.CreateTimer(
            static state => ((TaskCompletionSource)state!).TrySetResult(),
            tcs,
            dueTime: delay,
            period: Timeout.InfiniteTimeSpan);

        isWaitingForStartRetry = true;
        try
        {
            await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            isWaitingForStartRetry = false;
        }
    }

    [LoggerMessage(EventId = 9060, Level = LogLevel.Information, Message = "Connected to SignalR hub at {ServerUrl} as DeviceId={DeviceId}.")]
    private static partial void LogConnected(ILogger logger, string serverUrl, Guid deviceId);

    [LoggerMessage(EventId = 9061, Level = LogLevel.Warning, Message = "Initial SignalR connection to {ServerUrl} failed; retrying in {DelaySeconds:F0}s.")]
    private static partial void LogInitialConnectFailed(ILogger logger, string serverUrl, double delaySeconds, Exception exception);

    [LoggerMessage(EventId = 9062, Level = LogLevel.Warning, Message = "SignalR connection lost ({Reason}); entering automatic reconnect.")]
    private static partial void LogReconnecting(ILogger logger, string reason);

    [LoggerMessage(EventId = 9063, Level = LogLevel.Information, Message = "SignalR reconnected (ConnectionId={ConnectionId}).")]
    private static partial void LogReconnected(ILogger logger, string connectionId);

    [LoggerMessage(EventId = 9064, Level = LogLevel.Warning, Message = "SignalR connection closed ({Reason}).")]
    private static partial void LogConnectionClosed(ILogger logger, string reason);

    [LoggerMessage(EventId = 9065, Level = LogLevel.Information, Message = "Sent Hello for DeviceId={DeviceId} (ProtocolVersion={ProtocolVersion}).")]
    private static partial void LogHelloSent(ILogger logger, Guid deviceId, int protocolVersion);

    [LoggerMessage(EventId = 9066, Level = LogLevel.Warning, Message = "Server hub rejected {Method}: {Message}")]
    private static partial void LogHubRejectedMessage(ILogger logger, string method, string message);

    [LoggerMessage(EventId = 9067, Level = LogLevel.Warning, Message = "Transient failure invoking hub method {Method}.")]
    private static partial void LogSendTransientFailure(ILogger logger, string method, Exception exception);

    [LoggerMessage(EventId = 9068, Level = LogLevel.Error, Message = "Unhandled error executing incoming command {CommandId} ({CommandType}).")]
    private static partial void LogIncomingCommandError(ILogger logger, Guid commandId, string commandType, Exception exception);

    [LoggerMessage(EventId = 9069, Level = LogLevel.Debug, Message = "Error stopping SignalR transport during shutdown.")]
    private static partial void LogStopTransportError(ILogger logger, Exception exception);
}
