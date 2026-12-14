using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Server.Api.Modules.Audit;
using Server.Api.Modules.Sessions;
using Server.Data;
using Shared;
using Shared.Protocol;

namespace Server.Api.Modules.Devices;

[Authorize(Policy = DeviceConstants.DeviceAuthenticatedPolicy)]
public sealed partial class ClientHub : Hub<IClientCallbacks>, IClientHub
{
    public static readonly TimeSpan DisconnectGracePeriod = TimeSpan.FromSeconds(15);

    private readonly BillingDbContext db;
    private readonly ConnectionRegistry registry;
    private readonly IDashboardNotifier dashboardNotifier;
    private readonly ISessionHeartbeatService sessionHeartbeatService;
    private readonly IClientSessionGateway clientSessionGateway;
    private readonly ICommandDispatcher commandDispatcher;
    private readonly IAuditLogger auditLogger;
    private readonly IServiceScopeFactory scopeFactory;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<ClientHub> logger;

    public ClientHub(
        BillingDbContext db,
        ConnectionRegistry registry,
        IDashboardNotifier dashboardNotifier,
        ISessionHeartbeatService sessionHeartbeatService,
        IClientSessionGateway clientSessionGateway,
        ICommandDispatcher commandDispatcher,
        IAuditLogger auditLogger,
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider,
        ILogger<ClientHub> logger)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(dashboardNotifier);
        ArgumentNullException.ThrowIfNull(sessionHeartbeatService);
        ArgumentNullException.ThrowIfNull(clientSessionGateway);
        ArgumentNullException.ThrowIfNull(commandDispatcher);
        ArgumentNullException.ThrowIfNull(auditLogger);
        ArgumentNullException.ThrowIfNull(scopeFactory);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        this.db = db;
        this.registry = registry;
        this.dashboardNotifier = dashboardNotifier;
        this.sessionHeartbeatService = sessionHeartbeatService;
        this.clientSessionGateway = clientSessionGateway;
        this.commandDispatcher = commandDispatcher;
        this.auditLogger = auditLogger;
        this.scopeFactory = scopeFactory;
        this.timeProvider = timeProvider;
        this.logger = logger;
    }

    public override async Task OnConnectedAsync()
    {
        var deviceId = GetAuthenticatedDeviceId();
        var device = await db.Devices
            .SingleOrDefaultAsync(d => d.Id == deviceId, Context.ConnectionAborted)
            .ConfigureAwait(false);

        if (device is null || device.RevokedAt.HasValue || string.IsNullOrWhiteSpace(device.TokenHash))
        {
            Context.Abort();
            return;
        }

        var contextRef = Context;
        registry.Register(deviceId, contextRef.ConnectionId, contextRef.Abort);

        var nowUtc = timeProvider.GetUtcNow();
        var remoteIp = contextRef.GetHttpContext()?.Connection.RemoteIpAddress?.ToString();
        if (!string.IsNullOrWhiteSpace(remoteIp))
        {
            device.Ip = remoteIp;
        }

        device.LastSeenAt = nowUtc;
        if (device.Status == DeviceStatus.Offline)
        {
            device.Status = DeviceStatus.Locked;
        }

        await db.SaveChangesAsync(Context.ConnectionAborted).ConfigureAwait(false);
        await dashboardNotifier.NotifyDeviceStatusChangedAsync(
            new DeviceStatusChangedEvent(device.Id, device.Name, device.Status, device.LastSeenAt, nowUtc),
            Context.ConnectionAborted).ConfigureAwait(false);

        await base.OnConnectedAsync().ConfigureAwait(false);
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (TryGetAuthenticatedDeviceId(out var deviceId))
        {
            var removedCurrent = registry.Unregister(deviceId, Context.ConnectionId);
            if (removedCurrent)
            {
                registry.ScheduleDisconnectGrace(
                    deviceId,
                    DisconnectGracePeriod,
                    () => MarkOfflineAfterGraceAsync(deviceId));
            }
        }

        await base.OnDisconnectedAsync(exception).ConfigureAwait(false);
    }

    public async Task Hello(Hello message)
    {
        ArgumentNullException.ThrowIfNull(message);

        var deviceId = GetAuthenticatedDeviceId();
        if (message.DeviceId != deviceId)
        {
            throw new HubException("Hello DeviceId does not match authenticated device.");
        }

        if (message.ProtocolVersion != ProtocolConstants.ProtocolVersion)
        {
            throw new HubException(
                $"Unsupported protocol version {message.ProtocolVersion}. Expected {ProtocolConstants.ProtocolVersion}.");
        }

        var device = await db.Devices
            .SingleOrDefaultAsync(d => d.Id == deviceId, Context.ConnectionAborted)
            .ConfigureAwait(false)
            ?? throw new HubException("Device not found.");

        var nowUtc = timeProvider.GetUtcNow();
        if (!string.IsNullOrWhiteSpace(message.ClientVersion))
        {
            device.ClientVersion = Truncate(message.ClientVersion.Trim(), 32);
        }

        if (!string.IsNullOrWhiteSpace(message.Hostname))
        {
            device.Hostname = Truncate(message.Hostname.Trim(), 100);
        }

        device.LastSeenAt = nowUtc;
        await db.SaveChangesAsync(Context.ConnectionAborted).ConfigureAwait(false);

        await clientSessionGateway
            .HandleDeviceHelloAsync(deviceId, nowUtc, Context.ConnectionAborted)
            .ConfigureAwait(false);

        // Flush pending offline commands asynchronously so Hello returns immediately without blocking client callbacks.
        _ = Task.Run(async () =>
        {
            try
            {
                await commandDispatcher.FlushPendingCommandsAsync(deviceId, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                LogPendingCommandFlushFailed(ex, deviceId);
            }
        });
    }

    public async Task<HeartbeatReply> Heartbeat(Heartbeat message)
    {
        ArgumentNullException.ThrowIfNull(message);

        var deviceId = GetAuthenticatedDeviceId();
        if (message.DeviceId != deviceId)
        {
            throw new HubException("Heartbeat DeviceId does not match authenticated device.");
        }

        var device = await db.Devices
            .SingleOrDefaultAsync(d => d.Id == deviceId, Context.ConnectionAborted)
            .ConfigureAwait(false)
            ?? throw new HubException("Device not found.");

        var nowUtc = timeProvider.GetUtcNow();
        var previousStatus = device.Status;
        var mappedStatus = DeviceStatusMapper.FromClientState(message.ClientState);

        // Keep Tamper status visible on dashboard until operator intervention; update all other transitions live.
        if (device.Status != DeviceStatus.Tamper || mappedStatus == DeviceStatus.Maintenance)
        {
            device.Status = mappedStatus;
        }

        device.LastSeenAt = nowUtc;
        await db.SaveChangesAsync(Context.ConnectionAborted).ConfigureAwait(false);

        if (device.Status != previousStatus)
        {
            await dashboardNotifier.NotifyDeviceStatusChangedAsync(
                new DeviceStatusChangedEvent(device.Id, device.Name, device.Status, device.LastSeenAt, nowUtc),
                Context.ConnectionAborted).ConfigureAwait(false);
        }

        var sessionInfo = await sessionHeartbeatService
            .RecordHeartbeatAsync(deviceId, nowUtc, Context.ConnectionAborted)
            .ConfigureAwait(false);

        return new HeartbeatReply(nowUtc, sessionInfo);
    }

    public Task CommandAck(CommandAck message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var deviceId = GetAuthenticatedDeviceId();
        return commandDispatcher.HandleAckAsync(deviceId, message, Context.ConnectionAborted);
    }

    public async Task TamperEvent(TamperEvent message)
    {
        ArgumentNullException.ThrowIfNull(message);

        var deviceId = GetAuthenticatedDeviceId();
        var device = await db.Devices
            .SingleOrDefaultAsync(d => d.Id == deviceId, Context.ConnectionAborted)
            .ConfigureAwait(false)
            ?? throw new HubException("Device not found.");

        var nowUtc = timeProvider.GetUtcNow();
        device.Status = DeviceStatus.Tamper;
        device.LastSeenAt = nowUtc;

        auditLogger.Stage(
            device.Id.ToString("D"),
            "devices.tamper_event",
            device.Id.ToString("D"),
            new { deviceName = device.Name, kind = message.Kind, detail = message.Detail });

        await db.SaveChangesAsync(Context.ConnectionAborted).ConfigureAwait(false);

        await dashboardNotifier.NotifyDeviceStatusChangedAsync(
            new DeviceStatusChangedEvent(device.Id, device.Name, DeviceStatus.Tamper, device.LastSeenAt, nowUtc),
            Context.ConnectionAborted).ConfigureAwait(false);

        await dashboardNotifier.NotifyAlertRaisedAsync(
            new AlertRaisedEvent(device.Id, "Critical", message.Kind, message.Detail, nowUtc),
            Context.ConnectionAborted).ConfigureAwait(false);
    }

    public Task LoginRequest(LoginRequest message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var deviceId = GetAuthenticatedDeviceId();
        return clientSessionGateway.HandleLoginRequestAsync(deviceId, message, Context.ConnectionAborted);
    }

    public Task LogoutRequest(LogoutRequest message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var deviceId = GetAuthenticatedDeviceId();
        return clientSessionGateway.HandleLogoutRequestAsync(deviceId, Context.ConnectionAborted);
    }

    public async Task ChatMessage(ChatMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var deviceId = GetAuthenticatedDeviceId();
        LogClientEventReceived("ChatMessage", deviceId);

        var text = string.IsNullOrWhiteSpace(message.Text)
            ? "Operator dipanggil oleh pelanggan."
            : Truncate(message.Text.Trim(), 300);

        var deviceName = await db.Devices
            .AsNoTracking()
            .Where(d => d.Id == deviceId)
            .Select(d => d.Name)
            .SingleOrDefaultAsync(Context.ConnectionAborted)
            .ConfigureAwait(false);

        var detail = string.IsNullOrWhiteSpace(deviceName) ? text : $"{deviceName}: {text}";
        await dashboardNotifier.NotifyAlertRaisedAsync(
            new AlertRaisedEvent(deviceId, "Info", "OperatorCalled", detail, timeProvider.GetUtcNow()),
            Context.ConnectionAborted).ConfigureAwait(false);
    }

    public Task Telemetry(Telemetry message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var deviceId = GetAuthenticatedDeviceId();
        LogClientEventReceived("Telemetry", deviceId);
        return Task.CompletedTask;
    }

    public Task PrintEvent(PrintEvent message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var deviceId = GetAuthenticatedDeviceId();
        LogClientEventReceived("PrintEvent", deviceId);
        return Task.CompletedTask;
    }

    private async Task MarkOfflineAfterGraceAsync(Guid deviceId)
    {
        if (registry.IsConnected(deviceId))
        {
            return;
        }

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var scopedDb = scope.ServiceProvider.GetRequiredService<BillingDbContext>();
            var device = await scopedDb.Devices
                .SingleOrDefaultAsync(d => d.Id == deviceId)
                .ConfigureAwait(false);

            if (device is null || device.Status == DeviceStatus.Offline || registry.IsConnected(deviceId))
            {
                return;
            }

            var nowUtc = timeProvider.GetUtcNow();
            device.Status = DeviceStatus.Offline;
            await scopedDb.SaveChangesAsync().ConfigureAwait(false);

            await dashboardNotifier.NotifyDeviceStatusChangedAsync(
                new DeviceStatusChangedEvent(device.Id, device.Name, DeviceStatus.Offline, device.LastSeenAt, nowUtc))
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            LogGraceOfflineTransitionFailed(ex, deviceId);
        }
    }

    private Guid GetAuthenticatedDeviceId()
    {
        if (TryGetAuthenticatedDeviceId(out var deviceId))
        {
            return deviceId;
        }

        throw new HubException("Authenticated device claim is missing.");
    }

    private bool TryGetAuthenticatedDeviceId(out Guid deviceId)
    {
        var raw = Context.User?.FindFirst(DeviceConstants.DeviceIdClaim)?.Value;
        return Guid.TryParse(raw, out deviceId) && deviceId != Guid.Empty;
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    [LoggerMessage(Level = LogLevel.Debug, Message = "Received deferred client hub event {EventName} from device {DeviceId}.")]
    private partial void LogClientEventReceived(string eventName, Guid deviceId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to flush pending commands after Hello for device {DeviceId}.")]
    private partial void LogPendingCommandFlushFailed(Exception exception, Guid deviceId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to mark device {DeviceId} offline after disconnect grace period.")]
    private partial void LogGraceOfflineTransitionFailed(Exception exception, Guid deviceId);
}
