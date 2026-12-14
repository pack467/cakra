namespace Server.Api.Modules.Devices;

public static class DeviceAuthHeaderParser
{
    public const string SchemePrefix = "Device ";

    public static bool TryParse(
        string? authorizationHeader,
        out Guid deviceId,
        out string deviceSecret)
    {
        deviceId = Guid.Empty;
        deviceSecret = string.Empty;

        if (string.IsNullOrWhiteSpace(authorizationHeader))
        {
            return false;
        }

        var trimmed = authorizationHeader.Trim();
        if (!trimmed.StartsWith(SchemePrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var credentials = trimmed[SchemePrefix.Length..].Trim();
        var separatorIndex = credentials.IndexOf(':', StringComparison.Ordinal);
        if (separatorIndex <= 0 || separatorIndex == credentials.Length - 1)
        {
            return false;
        }

        var idPart = credentials[..separatorIndex];
        var secretPart = credentials[(separatorIndex + 1)..];

        if (secretPart.Contains(':', StringComparison.Ordinal) || secretPart.Any(char.IsWhiteSpace))
        {
            return false;
        }

        if (!Guid.TryParse(idPart, out var parsedId) || parsedId == Guid.Empty)
        {
            return false;
        }

        deviceId = parsedId;
        deviceSecret = secretPart;
        return true;
    }
}
