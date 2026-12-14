using Client.Service.Configuration;
using Client.Service.Connection;
using Microsoft.Extensions.Logging;
using Shared.Protocol;

namespace Client.Service.Shell;

public sealed partial class ShellWatchdog
{
    public static readonly TimeSpan RelaunchDelay = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan RetryOnTransientFailureDelay = TimeSpan.FromSeconds(2);

    private readonly ClientOptions options;
    private readonly IShellLauncher launcher;
    private readonly IServerEventSender eventSender;
    private readonly TimeProvider timeProvider;
    private readonly ILogger<ShellWatchdog> logger;

    private volatile bool isWaitingForRelaunch;

    public ShellWatchdog(
        ClientOptions options,
        IShellLauncher launcher,
        IServerEventSender eventSender,
        TimeProvider timeProvider,
        ILogger<ShellWatchdog> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(launcher);
        ArgumentNullException.ThrowIfNull(eventSender);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);

        this.options = options;
        this.launcher = launcher;
        this.eventSender = eventSender;
        this.timeProvider = timeProvider;
        this.logger = logger;
    }

    public bool IsWaitingForRelaunch => isWaitingForRelaunch;

    public async Task RunAsync(CancellationToken stoppingToken)
    {
        var executablePath = options.ShellExecutablePath?.Trim();
        if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
        {
            LogShellExecutableMissing(logger, executablePath ?? "<not configured>");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            var result = launcher.LaunchInActiveSession(executablePath);
            if (result.DisabledPermanently)
            {
                LogWatchdogDisabled(logger, result.SkipReason ?? "Shell launcher disabled.");
                return;
            }

            if (result.Process is null)
            {
                LogTransientLaunchFailure(logger, result.SkipReason ?? "Unknown launch error", RetryOnTransientFailureDelay.TotalSeconds);
                await WaitDelayAsync(RetryOnTransientFailureDelay, stoppingToken).ConfigureAwait(false);
                continue;
            }

            using var process = result.Process;
            LogShellStarted(logger, process.ProcessId, executablePath);

            try
            {
                await process.WaitForExitAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }

            if (stoppingToken.IsCancellationRequested)
            {
                return;
            }

            LogShellKilled(logger, process.ProcessId, RelaunchDelay.TotalSeconds);
            await eventSender.SendTamperEventAsync(
                new TamperEvent("ShellKilled", $"Shell process {process.ProcessId} exited unexpectedly."),
                stoppingToken).ConfigureAwait(false);

            await WaitDelayAsync(RelaunchDelay, stoppingToken).ConfigureAwait(false);
        }
    }

    private async Task WaitDelayAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var reg = cancellationToken.Register(static state => ((TaskCompletionSource)state!).TrySetCanceled(), tcs);
        await using var timer = timeProvider.CreateTimer(
            static state => ((TaskCompletionSource)state!).TrySetResult(),
            tcs,
            dueTime: delay,
            period: Timeout.InfiniteTimeSpan);

        isWaitingForRelaunch = true;
        try
        {
            await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            isWaitingForRelaunch = false;
        }
    }

    [LoggerMessage(EventId = 9080, Level = LogLevel.Information, Message = "ShellWatchdog disabled: Client.Shell executable not found at '{Path}'.")]
    private static partial void LogShellExecutableMissing(ILogger logger, string path);

    [LoggerMessage(EventId = 9081, Level = LogLevel.Information, Message = "ShellWatchdog disabled cleanly: {Reason}")]
    private static partial void LogWatchdogDisabled(ILogger logger, string reason);

    [LoggerMessage(EventId = 9082, Level = LogLevel.Information, Message = "Launched Client.Shell process PID={Pid} ({Path}).")]
    private static partial void LogShellStarted(ILogger logger, int pid, string path);

    [LoggerMessage(EventId = 9083, Level = LogLevel.Warning, Message = "Client.Shell process PID={Pid} exited unexpectedly; sending TamperEvent(ShellKilled) and relaunching in {DelaySeconds:F0}s.")]
    private static partial void LogShellKilled(ILogger logger, int pid, double delaySeconds);

    [LoggerMessage(EventId = 9084, Level = LogLevel.Warning, Message = "Could not launch Client.Shell ({Reason}); retrying in {DelaySeconds:F0}s.")]
    private static partial void LogTransientLaunchFailure(ILogger logger, string reason, double delaySeconds);
}
