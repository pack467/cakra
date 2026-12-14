using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Server.Api.Modules.Auth;

public enum TotpVerificationOutcome
{
    Invalid = 0,
    Valid = 1,
    Replayed = 2,
}

public readonly record struct TotpVerificationResult(TotpVerificationOutcome Outcome, long? MatchedTimeStep)
{
    public bool IsValid => Outcome == TotpVerificationOutcome.Valid;

    public static TotpVerificationResult Invalid() => new(TotpVerificationOutcome.Invalid, null);

    public static TotpVerificationResult Valid(long matchedTimeStep) => new(TotpVerificationOutcome.Valid, matchedTimeStep);

    public static TotpVerificationResult Replayed(long matchedTimeStep) => new(TotpVerificationOutcome.Replayed, matchedTimeStep);
}

public interface ITotpService
{
    string GenerateSecretBase32();

    long GetTimeStep(DateTimeOffset utcTimestamp);

    string ComputeCode(ReadOnlySpan<byte> secretBytes, long timeStep, int digits = TotpService.DefaultDigits);

    string ComputeCodeBase32(string base32Secret, DateTimeOffset utcTimestamp, int digits = TotpService.DefaultDigits);

    TotpVerificationResult VerifyCode(
        string base32Secret,
        string code,
        DateTimeOffset utcTimestamp,
        long? lastUsedTimeStep);

    string BuildOtpAuthUri(string issuer, string accountName, string base32Secret);
}

public sealed class TotpService : ITotpService
{
    public const int PeriodSeconds = 30;
    public const int DefaultDigits = 6;
    public const int AllowedDriftSteps = 1;
    public const int SecretByteLength = 20;

    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public string GenerateSecretBase32()
    {
        Span<byte> secret = stackalloc byte[SecretByteLength];
        RandomNumberGenerator.Fill(secret);
        return EncodeBase32(secret);
    }

    public long GetTimeStep(DateTimeOffset utcTimestamp)
    {
        var unixSeconds = utcTimestamp.ToUnixTimeSeconds();
        if (unixSeconds >= 0)
        {
            return unixSeconds / PeriodSeconds;
        }

        // Floor division for negative timestamps (before 1970-01-01).
        return -((-unixSeconds + PeriodSeconds - 1) / PeriodSeconds);
    }

    [SuppressMessage(
        "Security",
        "CA5350:Do Not Use Weak Cryptographic Algorithms",
        Justification = "RFC 6238 TOTP specifies HMAC-SHA1 as the standard interoperable algorithm for authenticator apps.")]
    public string ComputeCode(ReadOnlySpan<byte> secretBytes, long timeStep, int digits = DefaultDigits)
    {
        if (secretBytes.IsEmpty)
        {
            throw new ArgumentException("TOTP secret cannot be empty.", nameof(secretBytes));
        }

        if (digits is < 6 or > 8)
        {
            throw new ArgumentOutOfRangeException(nameof(digits), digits, "TOTP digits must be between 6 and 8.");
        }

        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, timeStep);

        Span<byte> hash = stackalloc byte[HMACSHA1.HashSizeInBytes];
        HMACSHA1.HashData(secretBytes, counter, hash);

        var offset = hash[^1] & 0x0F;
        var binaryCode =
            ((hash[offset] & 0x7F) << 24)
            | (hash[offset + 1] << 16)
            | (hash[offset + 2] << 8)
            | hash[offset + 3];

        var modulus = digits switch
        {
            6 => 1_000_000,
            7 => 10_000_000,
            8 => 100_000_000,
            _ => throw new ArgumentOutOfRangeException(nameof(digits)),
        };

        var otp = binaryCode % modulus;
        return otp.ToString(CultureInfo.InvariantCulture).PadLeft(digits, '0');
    }

    public string ComputeCodeBase32(string base32Secret, DateTimeOffset utcTimestamp, int digits = DefaultDigits)
    {
        var secretBytes = DecodeBase32(base32Secret);
        var step = GetTimeStep(utcTimestamp);
        return ComputeCode(secretBytes, step, digits);
    }

    public TotpVerificationResult VerifyCode(
        string base32Secret,
        string code,
        DateTimeOffset utcTimestamp,
        long? lastUsedTimeStep)
    {
        if (string.IsNullOrWhiteSpace(base32Secret) || string.IsNullOrWhiteSpace(code))
        {
            return TotpVerificationResult.Invalid();
        }

        var normalizedCode = code.Trim().Replace(" ", string.Empty, StringComparison.Ordinal);
        if (normalizedCode.Length != DefaultDigits || !IsAllAsciiDigits(normalizedCode))
        {
            return TotpVerificationResult.Invalid();
        }

        byte[] secretBytes;
        try
        {
            secretBytes = DecodeBase32(base32Secret);
        }
        catch (FormatException)
        {
            return TotpVerificationResult.Invalid();
        }

        var currentStep = GetTimeStep(utcTimestamp);
        Span<byte> providedBytes = stackalloc byte[DefaultDigits];
        Span<byte> expectedBytes = stackalloc byte[DefaultDigits];
        Encoding.ASCII.GetBytes(normalizedCode, providedBytes);

        for (var drift = -AllowedDriftSteps; drift <= AllowedDriftSteps; drift++)
        {
            var candidateStep = currentStep + drift;
            var expectedCode = ComputeCode(secretBytes, candidateStep, DefaultDigits);
            Encoding.ASCII.GetBytes(expectedCode, expectedBytes);

            if (CryptographicOperations.FixedTimeEquals(providedBytes, expectedBytes))
            {
                if (lastUsedTimeStep.HasValue && candidateStep <= lastUsedTimeStep.Value)
                {
                    return TotpVerificationResult.Replayed(candidateStep);
                }

                return TotpVerificationResult.Valid(candidateStep);
            }
        }

        return TotpVerificationResult.Invalid();
    }

    public string BuildOtpAuthUri(string issuer, string accountName, string base32Secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(accountName);
        ArgumentException.ThrowIfNullOrWhiteSpace(base32Secret);

        var escapedIssuer = Uri.EscapeDataString(issuer.Trim());
        var escapedAccount = Uri.EscapeDataString(accountName.Trim());
        return $"otpauth://totp/{escapedIssuer}:{escapedAccount}?secret={base32Secret.Trim()}&issuer={escapedIssuer}&algorithm=SHA1&digits={DefaultDigits}&period={PeriodSeconds}";
    }

    public static string EncodeBase32(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty)
        {
            return string.Empty;
        }

        var outputLength = (data.Length * 8 + 4) / 5;
        var chars = new char[outputLength];
        var buffer = 0;
        var bitsLeft = 0;
        var index = 0;

        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bitsLeft += 8;

            while (bitsLeft >= 5)
            {
                bitsLeft -= 5;
                chars[index++] = Base32Alphabet[(buffer >> bitsLeft) & 0x1F];
            }
        }

        if (bitsLeft > 0)
        {
            chars[index++] = Base32Alphabet[(buffer << (5 - bitsLeft)) & 0x1F];
        }

        return new string(chars, 0, index);
    }

    public static byte[] DecodeBase32(string base32)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(base32);

        var cleaned = new List<char>(base32.Length);
        foreach (var ch in base32)
        {
            if (ch is ' ' or '-' or '=')
            {
                continue;
            }

            cleaned.Add(char.ToUpperInvariant(ch));
        }

        if (cleaned.Count == 0)
        {
            throw new FormatException("Base32 input is empty.");
        }

        var result = new byte[cleaned.Count * 5 / 8];
        var buffer = 0;
        var bitsLeft = 0;
        var outputIndex = 0;

        foreach (var ch in cleaned)
        {
            var value = ch switch
            {
                >= 'A' and <= 'Z' => ch - 'A',
                >= '2' and <= '7' => ch - '2' + 26,
                _ => throw new FormatException($"Invalid Base32 character '{ch}'."),
            };

            buffer = (buffer << 5) | value;
            bitsLeft += 5;

            if (bitsLeft >= 8)
            {
                bitsLeft -= 8;
                result[outputIndex++] = (byte)(buffer >> bitsLeft);
            }
        }

        return result;
    }

    private static bool IsAllAsciiDigits(string value)
    {
        foreach (var ch in value)
        {
            if (ch is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
    }
}
