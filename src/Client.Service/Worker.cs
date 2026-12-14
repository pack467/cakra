using System.Threading.Channels;
using Client.Service.Commands;
using Client.Service.Configuration;
using Client.Service.Connection;
using Client.Service.Ipc;
using Client.Service.Pairing;
using Client.Service.Shell;
using Client.Service.State;
using Microsoft.Extensions.Logging;
using Shared;
using Shared.Protocol;

namespace Client.Service;

internal sealed partial class Worker : BackgroundService
{
    private readonly ClientConfigStore configStore;
    private readonly PairingCoordinator pairingCoordinator;
    private readonly SessionStateMachine stateMachine;
    private readonly OfflinePolicyController offlinePolicy;
    private readonly ServerConnection serverConnection;
    private readonly ICommandExecutor commandExecutor;
    private readonly IShellIpcServer shellIpc;
    private readonly ShellWatchdog shellWatchdog;
    private readonly ILogger<Worker> logger;
    private readonly Channel<SessionStateChangedEventArgs> stateChangeChannel =
        Channel.CreateUnbounded<SessionStateChangedEventArgs>(new UnboundedChannelOptions
        {
            SingleReader = true,
            AllowSynchronousContinuations = false,
        });

    public Worker(
        ClientConfigStore configStore,
        PairingCoordinator pairingCoordinator,
        SessionStateMachine stateMachine,
        OfflinePolicyController offlinePolicy,
        ServerConnection serverConnection,
        ICommandExecutor commandExecutor,
        IShellIpcServer shellIpc,
        ShellWatchdog shellWatchdog,
        ILogger<Worker> logger)
    {
        ArgumentNullException.ThrowIfNull(configStore);
        ArgumentNullException.ThrowIfNull(pairingCoordinator);
        ArgumentNullException.ThrowIfNull(stateMachine);
        ArgumentNullException.ThrowIfNull(offlinePolicy);
        ArgumentNullException.ThrowIfNull(serverConnection);
        ArgumentNullException.ThrowIfNull(commandExecutor);
        ArgumentNullException.ThrowIfNull(shellIpc);
        ArgumentNullException.ThrowIfNull(shellWatchdog);
        ArgumentNullException.ThrowIfNull(logger);

        this.configStore = configStore;
        this.pairingCoordinator = pairingCoordinator;
        this.stateMachine = stateMachine;
        this.offlinePolicy = offlinePolicy;
        this.serverConnection = serverConnection;
        this.commandExecutor = commandExecutor;
        this.shellIpc = shellIpc;
        this.shellWatchdog = shellWatchdog;
        this.logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LogServiceStarting(logger, configStore.DataDirectory);

        stateMachine.StateChanged += OnStateChanged;
        shellIpc.ClientConnected += OnShellClientConnectedAsync;
        shellIpc.LoginRequested += OnShellLoginRequestedAsync;
        shellIpc.LogoutRequested += OnShellLogoutRequestedAsync;
        shellIpc.CallOperatorRequested += OnShellCallOperatorRequestedAsync;

        try
        {
            stateMachine.TryTransition(ClientSessionState.Locked, "service_boot_complete");

            var statePumpTask = PumpStateChangesAsync(stoppingToken);
            var ipcTask = shellIpc.RunAsync(stoppingToken);
            var watchdogTask = shellWatchdog.RunAsync(stoppingToken);

            var credentials = await pairingCoordinator.EnsurePairedAsync(stoppingToken).ConfigureAwait(false);

            var persistedConfig = await configStore.LoadConfigAsync(stoppingToken).ConfigureAwait(false);
            offlinePolicy.ApplyPolicy(persistedConfig.OfflinePolicy, persistedConfig.OfflineGraceMinutes);

            var connectionTask = serverConnection.RunAsync(credentials, commandExecutor, stoppingToken);

            await Task.WhenAll(statePumpTask, ipcTask, watchdogTask, connectionTask).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            LogServiceStopping(logger);
        }
        finally
        {
            stateMachine.StateChanged -= OnStateChanged;
            shellIpc.ClientConnected -= OnShellClientConnectedAsync;
            shellIpc.LoginRequested -= OnShellLoginRequestedAsync;
            shellIpc.LogoutRequested -= OnShellLogoutRequestedAsync;
            shellIpc.CallOperatorRequested -= OnShellCallOperatorRequestedAsync;
        }
    }

    private void OnStateChanged(object? sender, SessionStateChangedEventArgs e) =>
        _ = stateChangeChannel.Writer.TryWrite(e);

    private async Task PumpStateChangesAsync(CancellationToken stoppingToken)
    {
        await foreach (var change in stateChangeChannel.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
        {
            try
            {
                await shellIpc
                    .SendStateChangedAsync(change.NewState, change.PreviousState, change.Reason, stoppingToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogStatePushFailed(logger, change.NewState, ex);
            }
        }
    }

    private Task OnShellClientConnectedAsync(CancellationToken cancellationToken) =>
        shellIpc.SendStateChangedAsync(
            stateMachine.CurrentState,
            previousState: null,
            reason: "shell_connected",
            cancellationToken);

    private async Task OnShellLoginRequestedAsync(LoginRequestIpcPayload payload, CancellationToken cancellationToken) =>
        _ = await serverConnection
            .SendLoginRequestAsync(new LoginRequest(payload.Username, payload.Pin), cancellationToken)
            .ConfigureAwait(false);

    private Task OnShellLogoutRequestedAsync(CancellationToken cancellationToken) =>
        serverConnection.SendLogoutRequestAsync(new LogoutRequest(), cancellationToken);

    private Task OnShellCallOperatorRequestedAsync(CallOperatorIpcPayload payload, CancellationToken cancellationToken)
    {
        var text = string.IsNullOrWhiteSpace(payload.Message)
            ? "Operator dipanggil oleh pelanggan."
            : payload.Message.Trim();
        return serverConnection.SendChatMessageAsync(new ChatMessage(text), cancellationToken);
    }

    [LoggerMessage(EventId = 9100, Level = LogLevel.Information, Message = "Cakra Client.Service starting (DataDirectory={DataDirectory}).")]
    private static partial void LogServiceStarting(ILogger logger, string dataDirectory);

    [LoggerMessage(EventId = 9101, Level = LogLevel.Information, Message = "Cakra Client.Service stopping gracefully.")]
    private static partial void LogServiceStopping(ILogger logger);

    [LoggerMessage(EventId = 9102, Level = LogLevel.Debug, Message = "Failed forwarding StateChanged({State}) to Shell IPC.")]
    private static partial void LogStatePushFailed(ILogger logger, ClientSessionState state, Exception exception);
}
