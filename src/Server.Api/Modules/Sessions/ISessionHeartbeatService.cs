using Shared.Protocol;

namespace Server.Api.Modules.Sessions;

public interface ISessionHeartbeatService
{
    Task<SessionInfo?> RecordHeartbeatAsync(
        Guid deviceId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default);
}

public sealed class SessionHeartbeatService : ISessionHeartbeatService
{
    private readonly ISessionService sessionService;

    public SessionHeartbeatService(ISessionService sessionService)
    {
        ArgumentNullException.ThrowIfNull(sessionService);
        this.sessionService = sessionService;
    }

    public Task<SessionInfo?> RecordHeartbeatAsync(
        Guid deviceId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken = default) =>
        sessionService.RecoverOrBuildSessionInfoAsync(
            deviceId,
            nowUtc,
            dispatchSessionStartOnRecover: true,
            cancellationToken);
}
