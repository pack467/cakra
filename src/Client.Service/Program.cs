using Client.Service;
using Client.Service.Commands;
using Client.Service.Configuration;
using Client.Service.Connection;
using Client.Service.Ipc;
using Client.Service.Pairing;
using Client.Service.Queue;
using Client.Service.Security;
using Client.Service.Shell;
using Client.Service.State;
using Client.Service.Time;
using Client.Service.Windows;
using Microsoft.Extensions.DependencyInjection.Extensions;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddWindowsService(options =>
{
    options.ServiceName = "CakraClientService";
});

var clientOptions = builder.Configuration
    .GetSection(ClientOptions.SectionName)
    .Get<ClientOptions>() ?? new ClientOptions();

// Support installer/CLI/env shortcuts SERVER and TOKEN (e.g. SERVER=https://localhost:5443 TOKEN=ABCD2345).
var installerServer = builder.Configuration["SERVER"];
if (!string.IsNullOrWhiteSpace(installerServer) && string.IsNullOrWhiteSpace(clientOptions.ServerUrl))
{
    clientOptions.ServerUrl = installerServer;
}

var installerToken = builder.Configuration["TOKEN"];
if (!string.IsNullOrWhiteSpace(installerToken) && string.IsNullOrWhiteSpace(clientOptions.PairingToken))
{
    clientOptions.PairingToken = installerToken;
}

// Default PowerDryRun=true in Development unless explicitly configured.
if (builder.Environment.IsDevelopment()
    && builder.Configuration[$"{ClientOptions.SectionName}:{nameof(ClientOptions.PowerDryRun)}"] is null)
{
    clientOptions.PowerDryRun = true;
}

var dataDirectory = clientOptions.ResolveDataDirectory();

builder.Services.TryAddSingleton(TimeProvider.System);
builder.Services.AddSingleton(clientOptions);
builder.Services.AddSingleton<ISecretProtector, WindowsDpapiSecretProtector>();
builder.Services.AddSingleton<IFileAclSetter, WindowsFileAclSetter>();
builder.Services.AddSingleton<IMachineInfoProvider, WindowsMachineInfoProvider>();
builder.Services.AddSingleton<MachineIdentityProvider>();

builder.Services.AddSingleton(sp => new ClientConfigStore(
    dataDirectory,
    sp.GetRequiredService<ISecretProtector>(),
    sp.GetRequiredService<IFileAclSetter>()));

builder.Services.AddSingleton<IPairingClient>(sp =>
{
    var opts = sp.GetRequiredService<ClientOptions>();
    var logger = sp.GetRequiredService<ILogger<HttpPairingClient>>();
    var handler = new HttpClientHandler
    {
        ServerCertificateCustomValidationCallback = (request, cert, _, sslErrors) =>
            ServerCertificatePinning.ValidateForPairing(
                cert,
                sslErrors,
                opts.ServerCertThumbprint,
                request.RequestUri?.Host,
                opts.AllowUnpinnedLocalhostCertificate,
                logger),
    };

    var httpClient = new HttpClient(handler, disposeHandler: true)
    {
        Timeout = TimeSpan.FromSeconds(15),
    };

    return new HttpPairingClient(httpClient);
});

builder.Services.AddSingleton<PairingCoordinator>();
builder.Services.AddSingleton<SessionStateMachine>();
builder.Services.AddSingleton<IServerClock, MonotonicServerClock>();

builder.Services.AddSingleton(sp => new OfflinePolicyController(
    sp.GetRequiredService<SessionStateMachine>(),
    sp.GetRequiredService<TimeProvider>(),
    clientOptions.OfflinePolicy,
    clientOptions.OfflineGraceMinutes,
    sp.GetRequiredService<ILogger<OfflinePolicyController>>()));

builder.Services.AddSingleton<IEventQueue>(sp => new PersistentEventQueue(
    Path.Combine(dataDirectory, "queue"),
    clientOptions.MaxEventQueueSize,
    sp.GetRequiredService<ILogger<PersistentEventQueue>>()));

builder.Services.AddSingleton(_ => new CommandDeduplicationStore(
    Path.Combine(dataDirectory, "command-cache.json"),
    clientOptions.MaxCommandCacheSize));

if (clientOptions.PowerDryRun)
{
    builder.Services.AddSingleton<IPowerController, DryRunPowerController>();
}
else
{
    builder.Services.AddSingleton<IPowerController, WindowsPowerController>();
}

builder.Services.AddSingleton<NamedPipeShellIpcServer>();
builder.Services.AddSingleton<IShellIpcServer>(sp => sp.GetRequiredService<NamedPipeShellIpcServer>());
builder.Services.AddSingleton<IShellNotificationSink>(sp => sp.GetRequiredService<NamedPipeShellIpcServer>());

builder.Services.AddSingleton<ISignalRClientTransportFactory, SignalRClientTransportFactory>();
builder.Services.AddSingleton<ServerConnection>();
builder.Services.AddSingleton<ICommandAckSender>(sp => sp.GetRequiredService<ServerConnection>());
builder.Services.AddSingleton<IServerEventSender>(sp => sp.GetRequiredService<ServerConnection>());

builder.Services.AddSingleton<ICommandExecutor>(sp => new CommandExecutor(
    sp.GetRequiredService<SessionStateMachine>(),
    sp.GetRequiredService<OfflinePolicyController>(),
    sp.GetRequiredService<IServerClock>(),
    sp.GetRequiredService<CommandDeduplicationStore>(),
    sp.GetRequiredService<IEventQueue>(),
    sp.GetRequiredService<IPowerController>(),
    sp.GetRequiredService<ICommandAckSender>(),
    sp.GetRequiredService<IShellNotificationSink>(),
    sp.GetRequiredService<TimeProvider>(),
    sp.GetRequiredService<ILogger<CommandExecutor>>(),
    sp.GetRequiredService<ClientConfigStore>()));

builder.Services.AddSingleton<IShellLauncher, WindowsShellLauncher>();
builder.Services.AddSingleton<ShellWatchdog>();
builder.Services.AddHostedService<Worker>();

await builder.Build().RunAsync().ConfigureAwait(false);
