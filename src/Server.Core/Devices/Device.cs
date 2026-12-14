using Shared;

namespace Server.Core.Devices;

public sealed class Device
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Name { get; set; } = string.Empty;

    public string? Hostname { get; set; }

    public Guid? GroupId { get; set; }

    public string Mac { get; set; } = string.Empty;

    public string? MachineFingerprint { get; set; }

    public string? Ip { get; set; }

    public string? TokenHash { get; set; }

    public DeviceStatus Status { get; set; } = DeviceStatus.Offline;

    public DateTimeOffset? LastSeenAt { get; set; }

    public string? ClientVersion { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    public DeviceGroup? Group { get; set; }
}
