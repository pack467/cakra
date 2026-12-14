using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Server.Api.Modules.Auth;
using Server.Data;

namespace Server.Api.Modules.Devices;

public sealed class DeviceAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    private readonly BillingDbContext db;

    public DeviceAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        BillingDbContext db)
        : base(options, logger, encoder)
    {
        ArgumentNullException.ThrowIfNull(db);
        this.db = db;
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue("Authorization", out var headerValues))
        {
            return AuthenticateResult.NoResult();
        }

        var header = headerValues.ToString();
        if (!header.TrimStart().StartsWith(DeviceAuthHeaderParser.SchemePrefix, StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.NoResult();
        }

        if (!DeviceAuthHeaderParser.TryParse(header, out var deviceId, out var deviceSecret))
        {
            return AuthenticateResult.Fail("Invalid Device authorization header.");
        }

        var device = await db.Devices
            .AsNoTracking()
            .Where(d => d.Id == deviceId)
            .Select(d => new { d.Id, d.Name, d.Mac, d.TokenHash, d.RevokedAt })
            .SingleOrDefaultAsync(Context.RequestAborted)
            .ConfigureAwait(false);

        if (device is null
            || device.RevokedAt.HasValue
            || string.IsNullOrWhiteSpace(device.TokenHash)
            || !DeviceSecretCrypto.VerifySha256Hex(deviceSecret, device.TokenHash))
        {
            return AuthenticateResult.Fail("Invalid or revoked device credentials.");
        }

        var claims = new[]
        {
            new Claim(DeviceConstants.DeviceIdClaim, device.Id.ToString("D")),
            new Claim(DeviceConstants.DeviceNameClaim, device.Name),
            new Claim(DeviceConstants.DeviceMacClaim, device.Mac),
        };

        var identity = new ClaimsIdentity(claims, Scheme.Name);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, Scheme.Name);

        return AuthenticateResult.Success(ticket);
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties) =>
        AuthProblemAuthorizationResultHandler.WriteAuthProblemAsync(
            Context,
            StatusCodes.Status401Unauthorized,
            "Device authentication required.",
            "Provide a valid Authorization: Device <deviceId>:<deviceSecret> header.",
            "device_unauthorized");
}
