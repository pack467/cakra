using System.Runtime.Versioning;
using System.Security.Cryptography;
using Client.Service.Security;

namespace Client.Service.Windows;

public sealed class WindowsDpapiSecretProtector : ISecretProtector
{
    public byte[] Protect(byte[] plaintext)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("DPAPI LocalMachine protection is supported only on Windows.");
        }

        return ProtectWindows(plaintext);
    }

    public byte[] Unprotect(byte[] ciphertext)
    {
        ArgumentNullException.ThrowIfNull(ciphertext);
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("DPAPI LocalMachine unprotection is supported only on Windows.");
        }

        return UnprotectWindows(ciphertext);
    }

    [SupportedOSPlatform("windows")]
    private static byte[] ProtectWindows(byte[] plaintext) =>
        ProtectedData.Protect(plaintext, optionalEntropy: null, scope: DataProtectionScope.LocalMachine);

    [SupportedOSPlatform("windows")]
    private static byte[] UnprotectWindows(byte[] ciphertext) =>
        ProtectedData.Unprotect(ciphertext, optionalEntropy: null, scope: DataProtectionScope.LocalMachine);
}
