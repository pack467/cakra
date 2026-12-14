namespace Server.Api.Modules.Audit;

public interface IAuditLogger
{
    void Stage(string actor, string action, string target, object? detail = null);

    Task LogAsync(
        string actor,
        string action,
        string target,
        object? detail = null,
        CancellationToken cancellationToken = default);
}
