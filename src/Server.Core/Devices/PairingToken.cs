namespace Server.Core.Devices;

public sealed class PairingToken
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string TokenHash { get; set; } = string.Empty;

    public int MaxUses { get; set; } = 1;

    public int UsedCount { get; set; }

    public string? Label { get; set; }

    public Guid? DefaultGroupId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string? CreatedBy { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? UsedAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    public DeviceGroup? DefaultGroup { get; set; }
}
