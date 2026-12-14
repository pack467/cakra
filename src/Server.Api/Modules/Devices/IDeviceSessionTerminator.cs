namespace Server.Api.Modules.Devices;

public interface IDeviceSessionTerminator
{
    Task DisconnectDeviceAsync(Guid deviceId, string reason, CancellationToken cancellationToken = default);
}
