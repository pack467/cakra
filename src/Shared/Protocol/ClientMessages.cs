namespace Shared.Protocol;

public sealed record Hello(Guid DeviceId, string ClientVersion, string Hostname, string MacAddress)
{
    public int ProtocolVersion { get; init; } = ProtocolConstants.ProtocolVersion;
}

public sealed record Heartbeat(Guid DeviceId, ClientSessionState ClientState, long MonotonicUptimeMs);

public sealed record LoginRequest(string Username, string Pin)
{
    public override string ToString() => nameof(LoginRequest);
}

public sealed record LogoutRequest;

public sealed record ChatMessage(string Text);

public sealed record Telemetry(
    double? CpuTemperatureCelsius,
    double? GpuTemperatureCelsius,
    double? CpuUsagePercent,
    double? GpuUsagePercent,
    long? MemoryUsedBytes,
    long? MemoryTotalBytes,
    long? DiskFreeBytes,
    long? DiskTotalBytes,
    bool? DiskIsHealthy);

public sealed record TamperEvent(string Kind, string Detail);

public sealed record PrintEvent(int Pages, string Printer, string Document);

public sealed record CommandAck(Guid CommandId, bool Success, string? Error = null);
