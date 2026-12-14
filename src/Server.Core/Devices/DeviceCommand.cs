namespace Server.Core.Devices;

public enum CommandStatus
{
    Pending = 0,
    Acked = 1,
    Failed = 2,
    Expired = 3,
}

public sealed class DeviceCommand
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid DeviceId { get; set; }

    public string Type { get; set; } = string.Empty;

    public string PayloadJson { get; set; } = "{}";

    public DateTimeOffset IssuedAt { get; set; }

    public DateTimeOffset? AckedAt { get; set; }

    public CommandStatus Status { get; set; } = CommandStatus.Pending;

    public Device? Device { get; set; }
}
