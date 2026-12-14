using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Server.Api.Modules.Auth;
using Shared;

namespace Server.Api.Modules.Devices;

public sealed record DeviceStatusChangedEvent(
    Guid DeviceId,
    string DeviceName,
    [property: JsonConverter(typeof(JsonStringEnumConverter<DeviceStatus>))] DeviceStatus Status,
    DateTimeOffset? LastSeenAtUtc,
    DateTimeOffset OccurredAtUtc);

public sealed record SessionChangedEvent(
    Guid SessionId,
    Guid DeviceId,
    [property: JsonConverter(typeof(JsonStringEnumConverter<SessionStatus>))] SessionStatus Status,
    DateTimeOffset OccurredAtUtc);

public sealed record AlertRaisedEvent(
    Guid? DeviceId,
    string Severity,
    string Kind,
    string Detail,
    DateTimeOffset OccurredAtUtc);

public interface IDashboardCallbacks
{
    Task DeviceStatusChanged(DeviceStatusChangedEvent payload);

    Task SessionChanged(SessionChangedEvent payload);

    Task AlertRaised(AlertRaisedEvent payload);
}

public interface IDashboardNotifier
{
    Task NotifyDeviceStatusChangedAsync(DeviceStatusChangedEvent payload, CancellationToken cancellationToken = default);

    Task NotifySessionChangedAsync(SessionChangedEvent payload, CancellationToken cancellationToken = default);

    Task NotifyAlertRaisedAsync(AlertRaisedEvent payload, CancellationToken cancellationToken = default);
}

[Authorize(Policy = AuthConstants.CanOperatePolicy)]
public sealed class DashboardHub : Hub<IDashboardCallbacks>
{
    public override async Task OnConnectedAsync()
    {
        await Groups
            .AddToGroupAsync(Context.ConnectionId, DeviceConstants.DashboardOperatorsGroup, Context.ConnectionAborted)
            .ConfigureAwait(false);
        await base.OnConnectedAsync().ConfigureAwait(false);
    }
}

public sealed class DashboardNotifier : IDashboardNotifier
{
    private readonly IHubContext<DashboardHub, IDashboardCallbacks> hubContext;

    public DashboardNotifier(IHubContext<DashboardHub, IDashboardCallbacks> hubContext)
    {
        ArgumentNullException.ThrowIfNull(hubContext);
        this.hubContext = hubContext;
    }

    public Task NotifyDeviceStatusChangedAsync(
        DeviceStatusChangedEvent payload,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payload);
        return hubContext.Clients
            .Group(DeviceConstants.DashboardOperatorsGroup)
            .DeviceStatusChanged(payload);
    }

    public Task NotifySessionChangedAsync(
        SessionChangedEvent payload,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payload);
        return hubContext.Clients
            .Group(DeviceConstants.DashboardOperatorsGroup)
            .SessionChanged(payload);
    }

    public Task NotifyAlertRaisedAsync(
        AlertRaisedEvent payload,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payload);
        return hubContext.Clients
            .Group(DeviceConstants.DashboardOperatorsGroup)
            .AlertRaised(payload);
    }
}
