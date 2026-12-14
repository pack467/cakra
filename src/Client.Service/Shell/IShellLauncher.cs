namespace Client.Service.Shell;

public interface IShellProcessHandle : IDisposable
{
    int ProcessId { get; }

    bool HasExited { get; }

    Task WaitForExitAsync(CancellationToken cancellationToken);
}

public sealed record ShellLaunchResult(
    IShellProcessHandle? Process,
    bool DisabledPermanently,
    string? SkipReason);

public interface IShellLauncher
{
    ShellLaunchResult LaunchInActiveSession(string executablePath);
}
