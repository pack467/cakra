using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Client.Service.Commands;
using Microsoft.Extensions.Logging;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security;
using Windows.Win32.System.Shutdown;

namespace Client.Service.Windows;

public sealed partial class WindowsPowerController : IPowerController
{
    private readonly ILogger<WindowsPowerController> logger;

    public WindowsPowerController(ILogger<WindowsPowerController> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        this.logger = logger;
    }

    public Task ShutdownAsync(string reason, CancellationToken cancellationToken = default)
    {
        ExecutePowerAction(reboot: false, reason);
        return Task.CompletedTask;
    }

    public Task RestartAsync(string reason, CancellationToken cancellationToken = default)
    {
        ExecutePowerAction(reboot: true, reason);
        return Task.CompletedTask;
    }

    private void ExecutePowerAction(bool reboot, string reason)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(5, 1, 2600))
        {
            throw new PlatformNotSupportedException("Windows power control is supported only on Windows.");
        }

        ExecuteWindowsShutdown(reboot, reason);
    }

    [SupportedOSPlatform("windows5.1.2600")]
    private unsafe void ExecuteWindowsShutdown(bool reboot, string reason)
    {
        EnableShutdownPrivilege();

        LogInitiatingPowerAction(logger, reboot ? "Restart" : "Shutdown", reason);
        var messageChars = $"{reason}\0".ToCharArray();
        BOOL ok;
        fixed (char* msgPtr = messageChars)
        {
            ok = PInvoke.InitiateSystemShutdownEx(
                lpMachineName: default,
                lpMessage: new PWSTR(msgPtr),
                dwTimeout: 0,
                bForceAppsClosed: true,
                bRebootAfterShutdown: reboot,
                dwReason: SHUTDOWN_REASON.SHTDN_REASON_MAJOR_APPLICATION | SHUTDOWN_REASON.SHTDN_REASON_FLAG_PLANNED);
        }

        if (!ok)
        {
            var err = Marshal.GetLastWin32Error();
            throw new Win32Exception(err, $"InitiateSystemShutdownEx failed with Win32 error {err}.");
        }
    }

    [SupportedOSPlatform("windows5.1.2600")]
    private static unsafe void EnableShutdownPrivilege()
    {
        using var currentProcess = Process.GetCurrentProcess();
        HANDLE tokenHandle = default;
        if (!PInvoke.OpenProcessToken(
            new HANDLE(currentProcess.Handle),
            TOKEN_ACCESS_MASK.TOKEN_ADJUST_PRIVILEGES | TOKEN_ACCESS_MASK.TOKEN_QUERY,
            &tokenHandle))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "OpenProcessToken failed.");
        }

        try
        {
            if (!PInvoke.LookupPrivilegeValue(null, PInvoke.SE_SHUTDOWN_NAME, out var luid))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "LookupPrivilegeValue(SE_SHUTDOWN_NAME) failed.");
            }

            var privileges = new TOKEN_PRIVILEGES
            {
                PrivilegeCount = 1,
            };
            privileges.Privileges[0] = new LUID_AND_ATTRIBUTES
            {
                Luid = luid,
                Attributes = TOKEN_PRIVILEGES_ATTRIBUTES.SE_PRIVILEGE_ENABLED,
            };

            if (!PInvoke.AdjustTokenPrivileges(tokenHandle, false, &privileges, 0, null, null))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "AdjustTokenPrivileges(SE_SHUTDOWN_NAME) failed.");
            }
        }
        finally
        {
            PInvoke.CloseHandle(tokenHandle);
        }
    }

    [LoggerMessage(EventId = 9095, Level = LogLevel.Warning, Message = "Initiating Windows OS {Action} (reason: {Reason}).")]
    private static partial void LogInitiatingPowerAction(ILogger logger, string action, string reason);
}
