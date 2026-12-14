using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Client.Service.Security;

namespace Client.Service.Configuration;

public sealed class ClientConfigStore
{
    private const int DefaultServerHttpsPort = 5443;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly string dataDirectory;
    private readonly ISecretProtector secretProtector;
    private readonly IFileAclSetter fileAclSetter;
    private readonly Lock sync = new();

    public ClientConfigStore(
        string dataDirectory,
        ISecretProtector secretProtector,
        IFileAclSetter fileAclSetter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        ArgumentNullException.ThrowIfNull(secretProtector);
        ArgumentNullException.ThrowIfNull(fileAclSetter);

        this.dataDirectory = dataDirectory;
        this.secretProtector = secretProtector;
        this.fileAclSetter = fileAclSetter;
    }

    public string DataDirectory => dataDirectory;

    public string ConfigFilePath => Path.Combine(dataDirectory, "client.json");

    public string SecretFilePath => Path.Combine(dataDirectory, "device.secret");

    public static string NormalizeServerUrl(string raw)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(raw);
        var trimmed = raw.Trim().TrimEnd('/');

        if (!trimmed.Contains("://", StringComparison.Ordinal))
        {
            var hasPort = trimmed.Contains(':', StringComparison.Ordinal)
                && !trimmed.StartsWith('[');
            trimmed = hasPort
                ? $"https://{trimmed}"
                : $"https://{trimmed}:{DefaultServerHttpsPort}";
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException($"Invalid server URL '{raw}'.", nameof(raw));
        }

        return uri.GetLeftPart(UriPartial.Authority).TrimEnd('/');
    }

    public async Task<ClientConfigFile> LoadConfigAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(ConfigFilePath))
        {
            return new ClientConfigFile();
        }

        var json = await File.ReadAllTextAsync(ConfigFilePath, Encoding.UTF8, cancellationToken).ConfigureAwait(false);
        return JsonSerializer.Deserialize<ClientConfigFile>(json, JsonOptions) ?? new ClientConfigFile();
    }

    public async Task SaveConfigAsync(ClientConfigFile config, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        Directory.CreateDirectory(dataDirectory);

        var json = JsonSerializer.Serialize(config, JsonOptions);
        var tempPath = $"{ConfigFilePath}.{Guid.NewGuid():N}.tmp";

        await File.WriteAllTextAsync(tempPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), cancellationToken)
            .ConfigureAwait(false);

        lock (sync)
        {
            File.Move(tempPath, ConfigFilePath, overwrite: true);
        }
    }

    public async Task SaveSecretAsync(string deviceSecret, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceSecret);
        Directory.CreateDirectory(dataDirectory);

        var plaintext = Encoding.UTF8.GetBytes(deviceSecret);
        byte[] encrypted;
        try
        {
            encrypted = secretProtector.Protect(plaintext);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }

        var tempPath = $"{SecretFilePath}.{Guid.NewGuid():N}.tmp";
        await File.WriteAllBytesAsync(tempPath, encrypted, cancellationToken).ConfigureAwait(false);
        fileAclSetter.RestrictToSystemAndAdmins(tempPath);

        lock (sync)
        {
            File.Move(tempPath, SecretFilePath, overwrite: true);
        }

        fileAclSetter.RestrictToSystemAndAdmins(SecretFilePath);
    }

    public async Task<string?> TryLoadSecretAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(SecretFilePath))
        {
            return null;
        }

        var encrypted = await File.ReadAllBytesAsync(SecretFilePath, cancellationToken).ConfigureAwait(false);
        if (encrypted.Length == 0)
        {
            return null;
        }

        var plaintext = secretProtector.Unprotect(encrypted);
        try
        {
            var value = Encoding.UTF8.GetString(plaintext).Trim();
            return string.IsNullOrEmpty(value) ? null : value;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }
}
