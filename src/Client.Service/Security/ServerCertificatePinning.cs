using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Client.Service.Security;

public static partial class ServerCertificatePinning
{
    public static string NormalizeThumbprint(string thumbprint)
    {
        ArgumentNullException.ThrowIfNull(thumbprint);
        var sb = new StringBuilder(thumbprint.Length);
        foreach (var ch in thumbprint)
        {
            if (ch is ':' or '-' or ' ')
            {
                continue;
            }

            sb.Append(char.ToUpperInvariant(ch));
        }

        return sb.ToString();
    }

    public static bool IsLoopbackHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        var trimmed = host.Trim();
        if (string.Equals(trimmed, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return IPAddress.TryParse(trimmed, out var ip) && IPAddress.IsLoopback(ip);
    }

    public static bool ValidateServerCertificate(
        X509Certificate? certificate,
        SslPolicyErrors sslPolicyErrors,
        string? pinnedThumbprint,
        string? targetHost,
        bool allowUnpinnedLocalhostCertificate,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);

        if (certificate is null)
        {
            LogMissingCertificate(logger, targetHost ?? "unknown");
            return false;
        }

        if (!string.IsNullOrWhiteSpace(pinnedThumbprint))
        {
            var actualHex = Convert.ToHexString(certificate.GetCertHash(HashAlgorithmName.SHA256));
            var expectedHex = NormalizeThumbprint(pinnedThumbprint);

            var actualBytes = Encoding.ASCII.GetBytes(actualHex);
            var expectedBytes = Encoding.ASCII.GetBytes(expectedHex);

            var matched = actualBytes.Length == expectedBytes.Length
                && CryptographicOperations.FixedTimeEquals(actualBytes, expectedBytes);

            if (!matched)
            {
                LogCertificatePinMismatch(logger, targetHost ?? "unknown", actualHex, expectedHex);
            }

            return matched;
        }

        if (allowUnpinnedLocalhostCertificate && IsLoopbackHost(targetHost))
        {
            LogAllowingUnpinnedLocalhost(logger, targetHost ?? "localhost", sslPolicyErrors);
            return true;
        }

        LogUnpinnedCertificateRejected(logger, targetHost ?? "unknown");
        return false;
    }

    public static bool ValidateForPairing(
        X509Certificate? certificate,
        SslPolicyErrors sslPolicyErrors,
        string? preConfiguredThumbprint,
        string? targetHost,
        bool allowUnpinnedLocalhostCertificate,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);

        if (!string.IsNullOrWhiteSpace(preConfiguredThumbprint))
        {
            return ValidateServerCertificate(
                certificate,
                sslPolicyErrors,
                preConfiguredThumbprint,
                targetHost,
                allowUnpinnedLocalhostCertificate,
                logger);
        }

        if (certificate is not null && sslPolicyErrors == SslPolicyErrors.None)
        {
            return true;
        }

        return ValidateServerCertificate(
            certificate,
            sslPolicyErrors,
            pinnedThumbprint: null,
            targetHost,
            allowUnpinnedLocalhostCertificate,
            logger);
    }

    [LoggerMessage(EventId = 9001, Level = LogLevel.Error, Message = "TLS handshake rejected for host {Host}: server presented no certificate.")]
    private static partial void LogMissingCertificate(ILogger logger, string host);

    [LoggerMessage(EventId = 9002, Level = LogLevel.Error, Message = "TLS certificate pin mismatch for host {Host}. Actual SHA-256={Actual}, Expected={Expected}.")]
    private static partial void LogCertificatePinMismatch(ILogger logger, string host, string actual, string expected);

    [LoggerMessage(EventId = 9003, Level = LogLevel.Warning, Message = "Allowing unpinned TLS certificate for localhost dev host {Host} (SslPolicyErrors={Errors}). Do not use in production.")]
    private static partial void LogAllowingUnpinnedLocalhost(ILogger logger, string host, SslPolicyErrors errors);

    [LoggerMessage(EventId = 9004, Level = LogLevel.Error, Message = "TLS handshake rejected (fail-closed) for host {Host}: no pinned serverCertThumbprint is configured.")]
    private static partial void LogUnpinnedCertificateRejected(ILogger logger, string host);
}
