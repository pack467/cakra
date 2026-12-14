namespace Server.Api.Configuration;

public enum OfflinePolicy
{
    GraceThenLock = 0,
    LockImmediately = 1,
    ContinueAndReconcile = 2,
}

public sealed class ServerOptions
{
    public const string SectionName = "Server";
    public const int DefaultHttpsPort = 5443;
    public const int DefaultHttpPort = 5080;
    public const int DefaultRecoveryWindowMinutes = 3;
    public const int DefaultOfflineGraceMinutes = 10;
    public const int DefaultLoginRateLimitPermitLimit = 20;
    public const int DefaultLoginRateLimitWindowSeconds = 60;
    public const int DefaultPairRateLimitPermitLimit = 15;
    public const int DefaultPairRateLimitWindowSeconds = 60;

    public string CafeName { get; set; } = "Cakra Net";

    public int HttpsPort { get; set; } = DefaultHttpsPort;

    public int HttpPort { get; set; } = DefaultHttpPort;

    public bool EnableHttpsRedirection { get; set; } = true;

    public bool ConfigureKestrelEndpoints { get; set; } = true;

    public OfflinePolicy OfflinePolicy { get; set; } = OfflinePolicy.GraceThenLock;

    public int RecoveryWindowMinutes { get; set; } = DefaultRecoveryWindowMinutes;

    public int OfflineGraceMinutes { get; set; } = DefaultOfflineGraceMinutes;

    public string? LogDirectory { get; set; }

    public string? KeysDirectory { get; set; }

    public bool UseEphemeralDataProtectionKeys { get; set; }

    public int LoginRateLimitPermitLimit { get; set; } = DefaultLoginRateLimitPermitLimit;

    public int LoginRateLimitWindowSeconds { get; set; } = DefaultLoginRateLimitWindowSeconds;

    public int PairRateLimitPermitLimit { get; set; } = DefaultPairRateLimitPermitLimit;

    public int PairRateLimitWindowSeconds { get; set; } = DefaultPairRateLimitWindowSeconds;

    public string? CertificateThumbprint { get; set; }

    public bool EnableFileLogging { get; set; } = true;

    public bool AutoMigrate { get; set; } = true;

    public bool SeedDefaultData { get; set; } = true;

    public string ResolveLogDirectory()
    {
        if (!string.IsNullOrWhiteSpace(LogDirectory))
        {
            return LogDirectory;
        }

        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        if (!string.IsNullOrWhiteSpace(programData))
        {
            return Path.Combine(programData, "Billing", "logs");
        }

        return Path.Combine(AppContext.BaseDirectory, "logs");
    }

    public string ResolveKeysDirectory()
    {
        if (!string.IsNullOrWhiteSpace(KeysDirectory))
        {
            return KeysDirectory;
        }

        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        if (!string.IsNullOrWhiteSpace(programData))
        {
            return Path.Combine(programData, "Billing", "keys");
        }

        return Path.Combine(AppContext.BaseDirectory, "keys");
    }
}
