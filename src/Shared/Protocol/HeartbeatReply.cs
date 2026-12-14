namespace Shared.Protocol;

public sealed record HeartbeatReply(DateTimeOffset ServerTimeUtc, SessionInfo? Session);

public sealed record SessionInfo(
    Guid SessionId,
    DateTimeOffset StartedAt,
    long? RemainingSeconds,
    long? BalanceRupiah,
    string? MemberName);
