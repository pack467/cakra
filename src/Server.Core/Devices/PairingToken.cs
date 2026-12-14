namespace Server.Core.Devices;

public sealed class PairingToken
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string TokenHash { get; set; } = string.Empty;

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? UsedAt { get; set; }
}
