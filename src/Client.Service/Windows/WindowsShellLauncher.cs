using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Client.Service.Shell;
using Microsoft.Extensions.Logging;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security;
using Windows.Win32.System.Threading;

namespace Client.Service.Windows;

public sealed partial class WindowsShellLauncher : IShellLauncher
{
    private const uint NoActiveSessionId = 0xFFFFFFFF;

    private readonly ILogger<WindowsShellLauncher> logger;

    public WindowsShellLauncher(ILogger<WindowsShellLauncher> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        this.logger = logger;
    }

    public ShellLaunchResult LaunchInActiveSession(string executablePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);

        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 0, 6000))
        {
            return new ShellLaunchResult(null, DisabledPermanently: true, "Windows session launch is only supported on Windows Vista/10/11.");
        }

        return LaunchWindows(executablePath);
    }

    [SupportedOSPlatform("windows6.0.6000")]
    private unsafe ShellLaunchResult LaunchWindows(string executablePath)
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (!identity.IsSystem)
        {
            return new ShellLaunchResult(
                null,
                DisabledPermanently: true,
                "Running outside LocalSystem service context; WTSQueryUserToken/CreateProcessAsUser requires LocalSystem.");
        }

        var sessionId = PInvoke.WTSGetActiveConsoleSessionId();
        if (sessionId == NoActiveSessionId)
        {
            return new ShellLaunchResult(null, DisabledPermanently: false, "No active Windows console user session yet.");
        }

        HANDLE userToken = default;
        HANDLE primaryToken = default;
        void* environmentBlock = null;
        PROCESS_INFORMATION procInfo = default;

        try
        {
            if (!PInvoke.WTSQueryUserToken(sessionId, &userToken))
            {
                var err = Marshal.GetLastWin32Error();
                LogWin32StepFailed(logger, "WTSQueryUserToken", err);
                return new ShellLaunchResult(null, DisabledPermanently: false, $"WTSQueryUserToken failed (Win32={err}).");
            }

            if (!PInvoke.DuplicateTokenEx(
                userToken,
                TOKEN_ACCESS_MASK.TOKEN_ALL_ACCESS,
                null,
                SECURITY_IMPERSONATION_LEVEL.SecurityIdentification,
                TOKEN_TYPE.TokenPrimary,
                &primaryToken))
            {
                var err = Marshal.GetLastWin32Error();
                LogWin32StepFailed(logger, "DuplicateTokenEx", err);
                return new ShellLaunchResult(null, DisabledPermanently: false, $"DuplicateTokenEx failed (Win32={err}).");
            }

            var hasEnv = PInvoke.CreateEnvironmentBlock(&environmentBlock, primaryToken, false);
            var creationFlags = PROCESS_CREATION_FLAGS.CREATE_UNICODE_ENVIRONMENT;

            var workingDirectory = Path.GetDirectoryName(executablePath);
            var commandLineChars = $"\"{executablePath}\"\0".ToCharArray();

            fixed (char* desktopPtr = "winsta0\\default")
            fixed (char* appPtr = executablePath)
            fixed (char* workDirPtr = workingDirectory)
            fixed (char* cmdLinePtr = commandLineChars)
            {
                var startupInfo = new STARTUPINFOW
                {
                    cb = (uint)sizeof(STARTUPINFOW),
                    lpDesktop = new PWSTR(desktopPtr),
                };

                var launched = PInvoke.CreateProcessAsUser(
                    primaryToken,
                    lpApplicationName: new PCWSTR(appPtr),
                    lpCommandLine: new PWSTR(cmdLinePtr),
                    lpProcessAttributes: null,
                    lpThreadAttributes: null,
                    bInheritHandles: false,
                    dwCreationFlags: creationFlags,
                    lpEnvironment: hasEnv ? environmentBlock : null,
                    lpCurrentDirectory: new PCWSTR(workDirPtr),
                    lpStartupInfo: &startupInfo,
                    lpProcessInformation: &procInfo);

                if (!launched)
                {
                    var err = Marshal.GetLastWin32Error();
                    LogWin32StepFailed(logger, "CreateProcessAsUser", err);
                    return new ShellLaunchResult(null, DisabledPermanently: false, $"CreateProcessAsUser failed (Win32={err}).");
                }
            }

            var process = Process.GetProcessById((int)procInfo.dwProcessId);
            return new ShellLaunchResult(new ProcessShellHandle(process), DisabledPermanently: false, SkipReason: null);
        }
        finally
        {
            if (procInfo.hThread != HANDLE.Null)
            {
                PInvoke.CloseHandle(procInfo.hThread);
            }

            if (procInfo.hProcess != HANDLE.Null)
            {
                PInvoke.CloseHandle(procInfo.hProcess);
            }

            if (environmentBlock is not null)
            {
                PInvoke.DestroyEnvironmentBlock(environmentBlock);
            }

            if (primaryToken != HANDLE.Null)
            {
                PInvoke.CloseHandle(primaryToken);
            }

            if (userToken != HANDLE.Null)
            {
                PInvoke.CloseHandle(userToken);
            }
        }
    }

    [LoggerMessage(EventId = 9096, Level = LogLevel.Warning, Message = "Windows shell launch step '{Step}' failed with Win32 error {ErrorCode}.")]
    private static partial void LogWin32StepFailed(ILogger logger, string step, int errorCode);

    private sealed class ProcessShellHandle(Process process) : IShellProcessHandle
    {
        public int ProcessId => process.Id;

        public bool HasExited => process.HasExited;

        public Task WaitForExitAsync(CancellationToken cancellationToken) =>
            process.WaitForExitAsync(cancellationToken);

        public void Dispose() => process.Dispose();
    }
}
