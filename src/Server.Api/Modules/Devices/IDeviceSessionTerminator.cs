namespace Server.Api.Modules.Devices;

public interface IDeviceSessionTerminator
{
    Task DisconnectDeviceAsync(Guid deviceId, string reason, CancellationToken cancellationToken = default);
}

public sealed class NoOpDeviceSessionTerminator : IDeviceSessionTerminator
{
    public Task DisconnectDeviceAsync(Guid deviceId, string reason, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}
