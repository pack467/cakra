using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Client.Service.Security;
using Microsoft.Extensions.Logging;

namespace Client.Service.Windows;

public sealed partial class WindowsFileAclSetter : IFileAclSetter
{
    private readonly ILogger<WindowsFileAclSetter> logger;

    public WindowsFileAclSetter(ILogger<WindowsFileAclSetter> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        this.logger = logger;
    }

    public void RestrictToSystemAndAdmins(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        ApplyWindowsAcl(filePath);
    }

    [SupportedOSPlatform("windows")]
    private void ApplyWindowsAcl(string filePath)
    {
        try
        {
            var fileInfo = new FileInfo(filePath);
            var security = new FileSecurity();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);

            var systemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
            var adminsSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);

            security.AddAccessRule(new FileSystemAccessRule(
                systemSid,
                FileSystemRights.FullControl,
                AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(
                adminsSid,
                FileSystemRights.FullControl,
                AccessControlType.Allow));

            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            var isPrivileged = identity.IsSystem || principal.IsInRole(WindowsBuiltInRole.Administrator);
            if (!isPrivileged && identity.User is not null)
            {
                security.AddAccessRule(new FileSystemAccessRule(
                    identity.User,
                    FileSystemRights.FullControl,
                    AccessControlType.Allow));
                LogDevNonElevatedAcl(logger, filePath);
            }

            fileInfo.SetAccessControl(security);
        }
        catch (UnauthorizedAccessException ex)
        {
            LogAclApplyFailed(logger, filePath, ex);
        }
    }

    [LoggerMessage(EventId = 9090, Level = LogLevel.Warning, Message = "Running non-elevated dev console: included current user alongside SYSTEM/Administrators on ACL for {Path}.")]
    private static partial void LogDevNonElevatedAcl(ILogger logger, string path);

    [LoggerMessage(EventId = 9091, Level = LogLevel.Warning, Message = "Could not apply strict SYSTEM/Administrators ACL to {Path}.")]
    private static partial void LogAclApplyFailed(ILogger logger, string path, Exception exception);
}
