using System.Security.Cryptography;

namespace Server.Api.Modules.Devices;

public static class PairingCodeGenerator
{
    public const int MinLength = 6;
    public const int MaxLength = 8;
    public const int DefaultLength = 8;

    // 32 unambiguous uppercase alphanumeric characters (excludes 0, O, 1, I).
    private const string Alphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";

    public static string GenerateCode(int length = DefaultLength)
    {
        if (length is < MinLength or > MaxLength)
        {
            throw new ArgumentOutOfRangeException(
                nameof(length),
                length,
                $"Pairing code length must be between {MinLength} and {MaxLength}.");
        }

        return string.Create(length, 0, static (span, _) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
            }
        });
    }

    public static string NormalizeCode(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        Span<char> buffer = raw.Length <= 64 ? stackalloc char[raw.Length] : new char[raw.Length];
        var index = 0;
        foreach (var ch in raw)
        {
            if (char.IsWhiteSpace(ch) || ch == '-')
            {
                continue;
            }

            buffer[index++] = char.ToUpperInvariant(ch);
        }

        return new string(buffer[..index]);
    }

    public static bool IsValidFormat(string? raw)
    {
        var normalized = NormalizeCode(raw);
        if (normalized.Length is < MinLength or > MaxLength)
        {
            return false;
        }

        foreach (var ch in normalized)
        {
            if (!Alphabet.Contains(ch, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}
