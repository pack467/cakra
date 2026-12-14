namespace Server.Api.Modules.Devices;

public static class MacAddressNormalizer
{
    private const string ZeroMac = "00:00:00:00:00:00";
    private const string BroadcastMac = "FF:FF:FF:FF:FF:FF";

    public static bool TryNormalize(string? raw, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        Span<char> hex = stackalloc char[12];
        var hexIndex = 0;

        foreach (var ch in trimmed)
        {
            if (ch is ':' or '-')
            {
                continue;
            }

            if (!Uri.IsHexDigit(ch) || hexIndex >= 12)
            {
                return false;
            }

            hex[hexIndex++] = char.ToUpperInvariant(ch);
        }

        if (hexIndex != 12)
        {
            return false;
        }

        var formatted = string.Create(17, hex.ToArray(), static (span, digits) =>
        {
            var src = 0;
            var dst = 0;
            for (var octet = 0; octet < 6; octet++)
            {
                if (octet > 0)
                {
                    span[dst++] = ':';
                }

                span[dst++] = digits[src++];
                span[dst++] = digits[src++];
            }
        });

        if (string.Equals(formatted, ZeroMac, StringComparison.Ordinal)
            || string.Equals(formatted, BroadcastMac, StringComparison.Ordinal))
        {
            return false;
        }

        normalized = formatted;
        return true;
    }
}
