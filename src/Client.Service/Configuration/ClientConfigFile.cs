namespace Client.Service.Configuration;

/// <summary>
/// Non-secret client configuration stored at %ProgramData%\Billing\client.json.
/// Never stores deviceSecret.
/// </summary>
public sealed class ClientConfigFile
{
    public string? ServerUrl { get; set; }

    public Guid? DeviceId { get; set; }

    public string? ServerCertThumbprint { get; set; }

    public OfflinePolicyMode OfflinePolicy { get; set; } = OfflinePolicyMode.GraceThenLock;

    public int OfflineGraceMinutes { get; set; } = 10;

    /// <summary>
    /// Optional installer-provided pairing token. Cleared immediately after successful pairing.
    /// </summary>
    public string? PairingToken { get; set; }
}
