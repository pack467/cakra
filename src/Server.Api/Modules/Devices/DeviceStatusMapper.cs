using Shared;

namespace Server.Api.Modules.Devices;

public static class DeviceStatusMapper
{
    public static DeviceStatus FromClientState(ClientSessionState clientState) =>
        clientState switch
        {
            ClientSessionState.Active or ClientSessionState.Paused => DeviceStatus.InUse,
            ClientSessionState.Expiring => DeviceStatus.Expiring,
            ClientSessionState.Maintenance => DeviceStatus.Maintenance,
            ClientSessionState.Offline => DeviceStatus.Offline,
            _ => DeviceStatus.Locked,
        };
}
