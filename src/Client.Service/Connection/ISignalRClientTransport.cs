using Client.Service.Configuration;
using Client.Service.Pairing;
using Client.Service.Security;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Logging;
using Shared.Protocol;
using LockCommand = Shared.Protocol.Lock;

namespace Client.Service.Connection;

public interface ISignalRClientTransport : IAsyncDisposable
{
    bool IsConnected { get; }

    event Func<Exception?, Task>? Reconnecting;

    event Func<string?, Task>? Reconnected;

    event Func<Exception?, Task>? Closed;

    void OnCommand(Func<ServerCommand, Task> handler);

    Task StartAsync(CancellationToken cancellationToken);

    Task StopAsync(CancellationToken cancellationToken);

    Task InvokeHelloAsync(Hello message, CancellationToken cancellationToken);

    Task<HeartbeatReply> InvokeHeartbeatAsync(Heartbeat message, CancellationToken cancellationToken);

    Task InvokeCommandAckAsync(CommandAck ack, CancellationToken cancellationToken);

    Task InvokeTamperEventAsync(TamperEvent message, CancellationToken cancellationToken);

    Task InvokeLoginRequestAsync(LoginRequest message, CancellationToken cancellationToken);

    Task InvokeLogoutRequestAsync(LogoutRequest message, CancellationToken cancellationToken);

    Task InvokeChatMessageAsync(ChatMessage message, CancellationToken cancellationToken);

    Task InvokePrintEventAsync(PrintEvent message, CancellationToken cancellationToken);
}

public interface ISignalRClientTransportFactory
{
    ISignalRClientTransport Create(PairedDeviceCredentials credentials, ClientOptions options);
}

public sealed class SignalRClientTransportFactory : ISignalRClientTransportFactory
{
    private readonly ILogger<SignalRClientTransport> logger;

    public SignalRClientTransportFactory(ILogger<SignalRClientTransport> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        this.logger = logger;
    }

    public ISignalRClientTransport Create(PairedDeviceCredentials credentials, ClientOptions options)
    {
        ArgumentNullException.ThrowIfNull(credentials);
        ArgumentNullException.ThrowIfNull(options);

        var serverUri = new Uri(credentials.ServerUrl);
        var hubUri = new Uri(serverUri, ProtocolConstants.HubRoute);
        var authHeader = $"Device {credentials.DeviceId:D}:{credentials.DeviceSecret}";
        var pinnedThumbprint = credentials.ServerCertThumbprint;
        var allowUnpinnedLocalhost = options.AllowUnpinnedLocalhostCertificate;
        var targetHost = serverUri.Host;

        var connection = new HubConnectionBuilder()
            .WithUrl(hubUri, httpOptions =>
            {
                httpOptions.Headers["Authorization"] = authHeader;
                httpOptions.HttpMessageHandlerFactory = inner =>
                {
                    if (inner is HttpClientHandler clientHandler)
                    {
                        clientHandler.ServerCertificateCustomValidationCallback = (_, cert, _, sslErrors) =>
                            ServerCertificatePinning.ValidateServerCertificate(
                                cert,
                                sslErrors,
                                pinnedThumbprint,
                                targetHost,
                                allowUnpinnedLocalhost,
                                logger);
                    }

                    return inner;
                };

                httpOptions.WebSocketConfiguration = wsOptions =>
                {
                    wsOptions.RemoteCertificateValidationCallback = (_, cert, _, sslErrors) =>
                        ServerCertificatePinning.ValidateServerCertificate(
                            cert,
                            sslErrors,
                            pinnedThumbprint,
                            targetHost,
                            allowUnpinnedLocalhost,
                            logger);
                };
            })
            .WithAutomaticReconnect(new ReconnectBackoffPolicy())
            .Build();

        return new SignalRClientTransport(connection);
    }
}

public sealed class SignalRClientTransport : ISignalRClientTransport
{
    private readonly HubConnection connection;
    private readonly List<IDisposable> callbackRegistrations = [];

    public SignalRClientTransport(HubConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        this.connection = connection;

        connection.Reconnecting += ex => Reconnecting?.Invoke(ex) ?? Task.CompletedTask;
        connection.Reconnected += id => Reconnected?.Invoke(id) ?? Task.CompletedTask;
        connection.Closed += ex => Closed?.Invoke(ex) ?? Task.CompletedTask;
    }

    public bool IsConnected => connection.State == HubConnectionState.Connected;

    public event Func<Exception?, Task>? Reconnecting;

    public event Func<string?, Task>? Reconnected;

    public event Func<Exception?, Task>? Closed;

    public void OnCommand(Func<ServerCommand, Task> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);

        callbackRegistrations.Add(connection.On<SessionStart>(nameof(IClientCallbacks.SessionStart), cmd => handler(cmd)));
        callbackRegistrations.Add(connection.On<SessionExtended>(nameof(IClientCallbacks.SessionExtended), cmd => handler(cmd)));
        callbackRegistrations.Add(connection.On<SessionEnd>(nameof(IClientCallbacks.SessionEnd), cmd => handler(cmd)));
        callbackRegistrations.Add(connection.On<LockCommand>(nameof(IClientCallbacks.Lock), cmd => handler(cmd)));
        callbackRegistrations.Add(connection.On<Unlock>(nameof(IClientCallbacks.Unlock), cmd => handler(cmd)));
        callbackRegistrations.Add(connection.On<Message>(nameof(IClientCallbacks.Message), cmd => handler(cmd)));
        callbackRegistrations.Add(connection.On<Shutdown>(nameof(IClientCallbacks.Shutdown), cmd => handler(cmd)));
        callbackRegistrations.Add(connection.On<Restart>(nameof(IClientCallbacks.Restart), cmd => handler(cmd)));
        callbackRegistrations.Add(connection.On<PolicyUpdate>(nameof(IClientCallbacks.PolicyUpdate), cmd => handler(cmd)));
        callbackRegistrations.Add(connection.On<UpdateAvailable>(nameof(IClientCallbacks.UpdateAvailable), cmd => handler(cmd)));
        callbackRegistrations.Add(connection.On<RemoteSessionRequest>(nameof(IClientCallbacks.RemoteSessionRequest), cmd => handler(cmd)));
    }

    public Task StartAsync(CancellationToken cancellationToken) =>
        connection.StartAsync(cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) =>
        connection.StopAsync(cancellationToken);

    public Task InvokeHelloAsync(Hello message, CancellationToken cancellationToken) =>
        connection.InvokeAsync(nameof(IClientHub.Hello), message, cancellationToken);

    public Task<HeartbeatReply> InvokeHeartbeatAsync(Heartbeat message, CancellationToken cancellationToken) =>
        connection.InvokeAsync<HeartbeatReply>(nameof(IClientHub.Heartbeat), message, cancellationToken);

    public Task InvokeCommandAckAsync(CommandAck ack, CancellationToken cancellationToken) =>
        connection.InvokeAsync(nameof(IClientHub.CommandAck), ack, cancellationToken);

    public Task InvokeTamperEventAsync(TamperEvent message, CancellationToken cancellationToken) =>
        connection.InvokeAsync(nameof(IClientHub.TamperEvent), message, cancellationToken);

    public Task InvokeLoginRequestAsync(LoginRequest message, CancellationToken cancellationToken) =>
        connection.InvokeAsync(nameof(IClientHub.LoginRequest), message, cancellationToken);

    public Task InvokeLogoutRequestAsync(LogoutRequest message, CancellationToken cancellationToken) =>
        connection.InvokeAsync(nameof(IClientHub.LogoutRequest), message, cancellationToken);

    public Task InvokeChatMessageAsync(ChatMessage message, CancellationToken cancellationToken) =>
        connection.InvokeAsync(nameof(IClientHub.ChatMessage), message, cancellationToken);

    public Task InvokePrintEventAsync(PrintEvent message, CancellationToken cancellationToken) =>
        connection.InvokeAsync(nameof(IClientHub.PrintEvent), message, cancellationToken);

    public async ValueTask DisposeAsync()
    {
        foreach (var reg in callbackRegistrations)
        {
            reg.Dispose();
        }

        callbackRegistrations.Clear();
        await connection.DisposeAsync().ConfigureAwait(false);
    }
}
