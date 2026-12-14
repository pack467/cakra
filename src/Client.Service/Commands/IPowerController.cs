using Microsoft.Extensions.Logging;
using Shared.Protocol;

namespace Client.Service.Commands;

public interface IPowerController
{
    Task ShutdownAsync(string reason, CancellationToken cancellationToken = default);

    Task RestartAsync(string reason, CancellationToken cancellationToken = default);
}

public interface ICommandAckSender
{
    Task<bool> TrySendAckAsync(CommandAck ack, CancellationToken cancellationToken = default);
}

public interface IShellNotificationSink
{
    Task NotifyMessageAsync(
        string text,
        DateTimeOffset? serverTimeUtc,
        CancellationToken cancellationToken = default);

    Task NotifyTimerUpdateAsync(
        long? remainingSeconds,
        long? balanceRupiah,
        string? memberName,
        CancellationToken cancellationToken = default);
}

public sealed partial class DryRunPowerController : IPowerController
{
    private readonly ILogger<DryRunPowerController> logger;

    public DryRunPowerController(ILogger<DryRunPowerController> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        this.logger = logger;
    }

    public Task ShutdownAsync(string reason, CancellationToken cancellationToken = default)
    {
        LogDryRunPower(logger, "Shutdown", reason);
        return Task.CompletedTask;
    }

    public Task RestartAsync(string reason, CancellationToken cancellationToken = default)
    {
        LogDryRunPower(logger, "Restart", reason);
        return Task.CompletedTask;
    }

    [LoggerMessage(EventId = 9050, Level = LogLevel.Warning, Message = "[PowerDryRun] Simulated OS {Action} (reason: {Reason}). Machine power state was NOT changed.")]
    private static partial void LogDryRunPower(ILogger logger, string action, string reason);
}
