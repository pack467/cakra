using System.Security.Cryptography;
using System.Text;

namespace Server.Api.Modules.Devices;

public static class DeviceSecretCrypto
{
    public const int SecretByteLength = 32;

    public static string GenerateDeviceSecret()
    {
        Span<byte> secretBytes = stackalloc byte[SecretByteLength];
        RandomNumberGenerator.Fill(secretBytes);
        return Convert.ToBase64String(secretBytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    public static string ComputeSha256Hex(string plaintext)
    {
        ArgumentException.ThrowIfNullOrEmpty(plaintext);

        var inputBytes = Encoding.UTF8.GetBytes(plaintext);
        var hashBytes = SHA256.HashData(inputBytes);
        return Convert.ToHexStringLower(hashBytes);
    }

    public static bool VerifySha256Hex(string? plaintext, string? expectedHexHash)
    {
        if (string.IsNullOrEmpty(plaintext) || string.IsNullOrWhiteSpace(expectedHexHash))
        {
            return false;
        }

        byte[] expectedBytes;
        try
        {
            expectedBytes = Convert.FromHexString(expectedHexHash.Trim());
        }
        catch (FormatException)
        {
            return false;
        }

        if (expectedBytes.Length != SHA256.HashSizeInBytes)
        {
            return false;
        }

        var actualBytes = SHA256.HashData(Encoding.UTF8.GetBytes(plaintext));
        return CryptographicOperations.FixedTimeEquals(actualBytes, expectedBytes);
    }
}
