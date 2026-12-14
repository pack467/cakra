using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Server.Api.Configuration;

namespace Server.Api.Modules.Devices;

public interface IServerCertificateThumbprintProvider
{
    string? GetThumbprint(HttpContext httpContext);
}

public sealed class ServerCertificateThumbprintProvider : IServerCertificateThumbprintProvider
{
    private readonly IOptions<ServerOptions> options;

    public ServerCertificateThumbprintProvider(IOptions<ServerOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        this.options = options;
    }

    public string? GetThumbprint(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        var configured = options.Value.CertificateThumbprint;
        if (string.IsNullOrWhiteSpace(configured))
        {
            return null;
        }

        return configured
            .Trim()
            .Replace(":", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .ToUpperInvariant();
    }
}
