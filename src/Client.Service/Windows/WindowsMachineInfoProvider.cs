using System.Net.NetworkInformation;
using System.Runtime.Versioning;
using Client.Service.Security;
using Microsoft.Win32;

namespace Client.Service.Windows;

public sealed class WindowsMachineInfoProvider : IMachineInfoProvider
{
    private static readonly string[] VirtualAdapterHints =
    [
        "virtual",
        "hyper-v",
        "vethernet",
        "vmware",
        "virtualbox",
        "wsl",
        "docker",
        "loopback",
        "teredo",
        "isatap",
        "tap-windows",
        "wireguard",
        "tailscale",
        "zerotier",
        "bluetooth",
        "vpn",
    ];

    public string GetMachineGuid()
    {
        if (OperatingSystem.IsWindows())
        {
            var fromRegistry = ReadWindowsMachineGuid();
            if (!string.IsNullOrWhiteSpace(fromRegistry))
            {
                return fromRegistry;
            }
        }

        return $"FALLBACK-{Environment.MachineName}";
    }

    public string GetPrimaryMacAddress()
    {
        var interfaces = NetworkInterface.GetAllNetworkInterfaces();

        // 1. Prefer operational, physical Ethernet/Wi-Fi adapters with a valid non-virtual MAC.
        var preferred = SelectBestMac(interfaces, requireOperational: true, skipVirtual: true)
            ?? SelectBestMac(interfaces, requireOperational: false, skipVirtual: true)
            ?? SelectBestMac(interfaces, requireOperational: true, skipVirtual: false)
            ?? SelectBestMac(interfaces, requireOperational: false, skipVirtual: false);

        if (preferred is not null)
        {
            return preferred;
        }

        throw new InvalidOperationException("No network interface with a valid MAC address was found.");
    }

    public string GetHostname() => Environment.MachineName;

    [SupportedOSPlatform("windows")]
    private static string? ReadWindowsMachineGuid()
    {
        using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography", writable: false);
        return key?.GetValue("MachineGuid") as string;
    }

    private static string? SelectBestMac(
        NetworkInterface[] interfaces,
        bool requireOperational,
        bool skipVirtual)
    {
        var candidates = interfaces
            .Where(nic => nic.NetworkInterfaceType is not NetworkInterfaceType.Loopback and not NetworkInterfaceType.Tunnel)
            .Where(nic => !requireOperational || nic.OperationalStatus == OperationalStatus.Up)
            .Where(nic => !skipVirtual || !LooksVirtual(nic))
            .OrderByDescending(nic => nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet)
            .ThenByDescending(nic => nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
            .ThenBy(nic => nic.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var nic in candidates)
        {
            var raw = nic.GetPhysicalAddress().ToString();
            if (MachineIdentityProvider.TryNormalizeMac(raw, out var normalized))
            {
                return normalized;
            }
        }

        return null;
    }

    private static bool LooksVirtual(NetworkInterface nic)
    {
        var combined = $"{nic.Name} {nic.Description}";
        foreach (var hint in VirtualAdapterHints)
        {
            if (combined.Contains(hint, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
