using System.Text.Json.Serialization;
using Server.Core.Devices;
using Server.Pricing;
using Shared;

namespace Server.Api.Modules.Devices;

public sealed record CreatePairingTokenRequest(
    int MaxUses = 1,
    int ExpiresInHours = 24,
    string? Label = null,
    Guid? DefaultGroupId = null);

public sealed record PairingTokenResponse(
    Guid Id,
    string? Label,
    int MaxUses,
    int UsedCount,
    Guid? DefaultGroupId,
    string? DefaultGroupName,
    string? CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? UsedAt,
    DateTimeOffset? RevokedAt,
    string Status)
{
    public static PairingTokenResponse FromEntity(
        PairingToken token,
        DateTimeOffset nowUtc,
        string? defaultGroupName)
    {
        ArgumentNullException.ThrowIfNull(token);

        var status = token.RevokedAt.HasValue
            ? "Revoked"
            : token.UsedCount >= token.MaxUses
                ? "Exhausted"
                : token.ExpiresAt <= nowUtc
                    ? "Expired"
                    : "Active";

        return new PairingTokenResponse(
            Id: token.Id,
            Label: token.Label,
            MaxUses: token.MaxUses,
            UsedCount: token.UsedCount,
            DefaultGroupId: token.DefaultGroupId,
            DefaultGroupName: defaultGroupName,
            CreatedBy: token.CreatedBy,
            CreatedAt: token.CreatedAt,
            ExpiresAt: token.ExpiresAt,
            UsedAt: token.UsedAt,
            RevokedAt: token.RevokedAt,
            Status: status);
    }
}

public sealed record CreatedPairingTokenResponse(
    PairingTokenResponse Token,
    string PlaintextToken);

public sealed record PairDeviceRequest(
    string Token,
    string Mac,
    string Hostname,
    string ClientVersion,
    string MachineFingerprint);

public sealed record PairDeviceResponse(
    Guid DeviceId,
    string DeviceSecret,
    string? ServerCertThumbprint,
    bool IsRePaired,
    bool CloneDetected);

public sealed record DeviceIdentityResponse(
    Guid DeviceId,
    string Name,
    string Mac,
    Guid? GroupId,
    string? GroupName,
    [property: JsonConverter(typeof(JsonStringEnumConverter<PcClass>))] PcClass? PcClass,
    [property: JsonConverter(typeof(JsonStringEnumConverter<DeviceStatus>))] DeviceStatus Status);

public sealed record DeviceGroupResponse(
    Guid Id,
    string Name,
    [property: JsonConverter(typeof(JsonStringEnumConverter<PcClass>))] PcClass PcClass,
    Guid? PricingProfileId,
    string? PricingProfileName,
    Guid? PolicyId,
    string? PolicyName,
    int DeviceCount);

public sealed record CreateDeviceGroupRequest(
    string Name,
    [property: JsonConverter(typeof(JsonStringEnumConverter<PcClass>))] PcClass PcClass,
    Guid? PricingProfileId = null,
    Guid? PolicyId = null);

public sealed record UpdateDeviceGroupRequest(
    string Name,
    [property: JsonConverter(typeof(JsonStringEnumConverter<PcClass>))] PcClass PcClass,
    Guid? PricingProfileId = null,
    Guid? PolicyId = null);

public sealed record DeviceResponse(
    Guid Id,
    string Name,
    string? Hostname,
    string Mac,
    string? Ip,
    Guid? GroupId,
    string? GroupName,
    [property: JsonConverter(typeof(JsonStringEnumConverter<PcClass>))] PcClass? PcClass,
    [property: JsonConverter(typeof(JsonStringEnumConverter<DeviceStatus>))] DeviceStatus Status,
    string? ClientVersion,
    DateTimeOffset? LastSeenAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset? RevokedAt,
    bool IsPaired,
    bool IsRevoked)
{
    public static DeviceResponse FromEntity(Device device, DeviceGroup? group)
    {
        ArgumentNullException.ThrowIfNull(device);

        var isRevoked = device.RevokedAt.HasValue;
        var isPaired = !string.IsNullOrWhiteSpace(device.TokenHash) && !isRevoked;

        return new DeviceResponse(
            Id: device.Id,
            Name: device.Name,
            Hostname: device.Hostname,
            Mac: device.Mac,
            Ip: device.Ip,
            GroupId: device.GroupId,
            GroupName: group?.Name,
            PcClass: group?.PcClass,
            Status: device.Status,
            ClientVersion: device.ClientVersion,
            LastSeenAt: device.LastSeenAt,
            CreatedAt: device.CreatedAt,
            RevokedAt: device.RevokedAt,
            IsPaired: isPaired,
            IsRevoked: isRevoked);
    }
}

public sealed record UpdateDeviceRequest(
    string Name,
    Guid? GroupId);

public sealed record DeviceCommandRequest(
    Guid? CommandId = null);

public sealed record DeviceMessageCommandRequest(
    string Text,
    Guid? CommandId = null);

public sealed record DevicePowerCommandRequest(
    int DelaySeconds = 10,
    Guid? CommandId = null);
