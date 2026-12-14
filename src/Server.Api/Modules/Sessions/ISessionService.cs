using Server.Core.Sessions;
using Shared;
using Shared.Protocol;

namespace Server.Api.Modules.Sessions;

public sealed record SessionLiveMetrics(
    long? RemainingSeconds,
    Money? BalanceRupiah,
    string? MemberName,
    Money EstimatedTotal);

public interface ISessionService
{
    Task<IReadOnlyList<SessionDto>> ListSessionsAsync(
        bool activeOnly = false,
        Guid? deviceId = null,
        Guid? memberId = null,
        CancellationToken cancellationToken = default);

    Task<SessionDto?> GetSessionAsync(Guid sessionId, CancellationToken cancellationToken = default);

    Task<SessionDto> StartSessionAsync(
        StartSessionRequest request,
        string actor,
        Guid? operatorId,
        bool dispatchCommandsInBackground = false,
        CancellationToken cancellationToken = default);

    Task<SessionDto> ExtendSessionAsync(
        Guid sessionId,
        ExtendSessionRequest request,
        string actor,
        Guid? operatorId,
        CancellationToken cancellationToken = default);

    Task<SessionDto> MoveSessionAsync(
        Guid sessionId,
        Guid targetDeviceId,
        string actor,
        Guid? operatorId,
        CancellationToken cancellationToken = default);

    Task<SessionDto> PauseSessionAsync(
        Guid sessionId,
        string actor,
        Guid? operatorId,
        CancellationToken cancellationToken = default);

    Task<SessionDto> ResumeSessionAsync(
        Guid sessionId,
        string actor,
        Guid? operatorId,
        CancellationToken cancellationToken = default);

    Task<SessionDto> EndSessionAsync(
        Guid sessionId,
        SessionEndReason reason,
        string actor,
        Guid? operatorId,
        DateTimeOffset? explicitEndedAtUtc = null,
        bool dispatchCommandsInBackground = false,
        CancellationToken cancellationToken = default);

    Task<SessionLiveMetrics> ComputeLiveMetricsAsync(
        Session session,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default);

    Task<SessionInfo?> RecoverOrBuildSessionInfoAsync(
        Guid deviceId,
        DateTimeOffset nowUtc,
        bool dispatchSessionStartOnRecover,
        CancellationToken cancellationToken = default);
}
