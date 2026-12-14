using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Client.Service.Security;

public interface IMachineInfoProvider
{
    string GetMachineGuid();

    string GetPrimaryMacAddress();

    string GetHostname();
}

public sealed record MachineIdentity(
    string MacAddress,
    string Hostname,
    string MachineFingerprint);

public sealed class MachineIdentityProvider
{
    private readonly IMachineInfoProvider infoProvider;

    public MachineIdentityProvider(IMachineInfoProvider infoProvider)
    {
        ArgumentNullException.ThrowIfNull(infoProvider);
        this.infoProvider = infoProvider;
    }

    public MachineIdentity GetIdentity()
    {
        var rawMac = infoProvider.GetPrimaryMacAddress();
        if (!TryNormalizeMac(rawMac, out var normalizedMac))
        {
            throw new InvalidOperationException($"Primary network adapter returned invalid MAC address '{rawMac}'.");
        }

        var machineGuid = infoProvider.GetMachineGuid().Trim();
        if (string.IsNullOrWhiteSpace(machineGuid))
        {
            throw new InvalidOperationException("MachineGuid could not be resolved.");
        }

        var hostname = infoProvider.GetHostname().Trim();
        if (string.IsNullOrWhiteSpace(hostname))
        {
            hostname = "UNKNOWN-PC";
        }

        var fingerprint = ComputeFingerprint(machineGuid, normalizedMac);
        return new MachineIdentity(normalizedMac, hostname, fingerprint);
    }

    public static string ComputeFingerprint(string machineGuid, string normalizedMac)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(machineGuid);
        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedMac);

        var input = $"{machineGuid.Trim().ToUpperInvariant()}|{normalizedMac.Trim().ToUpperInvariant()}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(hash);
    }

    public static bool TryNormalizeMac(string? rawMac, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(rawMac))
        {
            return false;
        }

        Span<char> hex = stackalloc char[12];
        var count = 0;
        foreach (var ch in rawMac.Trim())
        {
            if (ch is ':' or '-' or '.' or ' ')
            {
                continue;
            }

            if (!Uri.IsHexDigit(ch) || count >= 12)
            {
                return false;
            }

            hex[count++] = char.ToUpper(ch, CultureInfo.InvariantCulture);
        }

        if (count != 12)
        {
            return false;
        }

        var raw12 = new string(hex);
        if (raw12 is "000000000000" or "FFFFFFFFFFFF")
        {
            return false;
        }

        normalized = string.Create(17, raw12, static (dst, src) =>
        {
            var srcIdx = 0;
            for (var i = 0; i < 6; i++)
            {
                if (i > 0)
                {
                    dst[(i * 3) - 1] = ':';
                }

                dst[i * 3] = src[srcIdx++];
                dst[(i * 3) + 1] = src[srcIdx++];
            }
        });

        return true;
    }
}
