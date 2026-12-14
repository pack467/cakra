using System.Text.Json;
using Shared.Protocol;

namespace Server.Core.Devices;

public enum CommandStatus
{
    Pending = 0,
    Acked = 1,
    Failed = 2,
    Expired = 3,
}

/// <summary>
/// Server-side delay bounds for <see cref="Shutdown"/> and <see cref="Restart"/> commands:
/// 0 seconds (immediate) up to 3,600 seconds (1 hour).
/// </summary>
public static class PowerCommandPolicy
{
    public const int MinDelaySeconds = 0;
    public const int MaxDelaySeconds = 3_600;

    public static void EnsureValid(ServerCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        var delay = command switch
        {
            Shutdown shutdown => shutdown.DelaySeconds,
            Restart restart => restart.DelaySeconds,
            _ => (int?)null,
        };

        if (delay is < MinDelaySeconds or > MaxDelaySeconds)
        {
            throw new ArgumentOutOfRangeException(
                nameof(command),
                delay.Value,
                $"{command.GetType().Name} DelaySeconds must be between {MinDelaySeconds} and {MaxDelaySeconds}.");
        }
    }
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

    public int Attempts { get; set; }

    public string? Error { get; set; }

    public Device? Device { get; set; }

    public static DeviceCommand FromServerCommand(Guid deviceId, ServerCommand command)
    {
        PowerCommandPolicy.EnsureValid(command);

        return new DeviceCommand
        {
            Id = command.CommandId,
            DeviceId = deviceId,
            Type = command.GetType().Name,
            PayloadJson = JsonSerializer.Serialize<ServerCommand>(command, JsonSerializerOptions.Web),
            IssuedAt = command.IssuedAt.ToUniversalTime(),
            Status = CommandStatus.Pending,
        };
    }
}
