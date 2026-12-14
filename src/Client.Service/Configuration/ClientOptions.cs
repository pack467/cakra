using System.Text.Json.Serialization;

namespace Client.Service.Configuration;

[JsonConverter(typeof(JsonStringEnumConverter<OfflinePolicyMode>))]
public enum OfflinePolicyMode
{
    GraceThenLock = 0,
    LockImmediately = 1,
    ContinueAndReconcile = 2,
}

public sealed class ClientOptions
{
    public const string SectionName = "Client";

    public static string DefaultDataDirectory =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Billing");

    public string DataDirectory { get; set; } = DefaultDataDirectory;

    /// <summary>
    /// Optional installer/CLI/env override for server URL (also accepts bare host/IP via SERVER).
    /// </summary>
    public string? ServerUrl { get; set; }

    /// <summary>
    /// Optional installer/CLI/env one-time pairing token (also accepts TOKEN). Never logged.
    /// </summary>
    public string? PairingToken { get; set; }

    /// <summary>
    /// Optional pre-pinned SHA-256 server certificate thumbprint for initial pairing.
    /// </summary>
    public string? ServerCertThumbprint { get; set; }

    /// <summary>
    /// Development-only escape hatch allowing an unpinned certificate ONLY on localhost/loopback.
    /// Fail-closed (false) by default.
    /// </summary>
    public bool AllowUnpinnedLocalhostCertificate { get; set; }

    /// <summary>
    /// When true, IPowerController logs shutdown/restart requests without calling Windows OS APIs.
    /// Defaults to true in Development when wired by Program.cs.
    /// </summary>
    public bool PowerDryRun { get; set; }

    public string ClientVersion { get; set; } = "1.0.0";

    public OfflinePolicyMode OfflinePolicy { get; set; } = OfflinePolicyMode.GraceThenLock;

    public int OfflineGraceMinutes { get; set; } = 10;

    public string PipeName { get; set; } = "Billing.Shell";

    public string KioskGroupName { get; set; } = "BillingKiosk";

    public string? ShellExecutablePath { get; set; }

    public int MaxEventQueueSize { get; set; } = 10_000;

    public int MaxCommandCacheSize { get; set; } = 200;

    public string ResolveDataDirectory() =>
        string.IsNullOrWhiteSpace(DataDirectory) ? DefaultDataDirectory : DataDirectory.Trim();
}
