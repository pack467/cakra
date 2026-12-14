using System.Text.Json.Serialization;
using Server.Core.Devices;
using Shared.Protocol;

namespace Server.Api.Modules.Devices;

public sealed record DeviceCommandDeliveryResult(
    Guid CommandId,
    Guid DeviceId,
    string Type,
    [property: JsonConverter(typeof(JsonStringEnumConverter<CommandStatus>))] CommandStatus Status,
    int Attempts,
    DateTimeOffset IssuedAtUtc,
    DateTimeOffset? AckedAtUtc,
    string? Error,
    bool WasIdempotentReplay)
{
    public static DeviceCommandDeliveryResult FromEntity(DeviceCommand entity, bool wasReplay = false)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return new DeviceCommandDeliveryResult(
            CommandId: entity.Id,
            DeviceId: entity.DeviceId,
            Type: entity.Type,
            Status: entity.Status,
            Attempts: entity.Attempts,
            IssuedAtUtc: entity.IssuedAt,
            AckedAtUtc: entity.AckedAt,
            Error: entity.Error,
            WasIdempotentReplay: wasReplay);
    }
}

public interface ICommandDispatcher
{
    Task<DeviceCommandDeliveryResult> SendAsync(
        Guid deviceId,
        ServerCommand command,
        CancellationToken cancellationToken = default);

    Task HandleAckAsync(
        Guid deviceId,
        CommandAck ack,
        CancellationToken cancellationToken = default);

    Task FlushPendingCommandsAsync(
        Guid deviceId,
        CancellationToken cancellationToken = default);
}
