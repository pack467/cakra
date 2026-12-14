using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.Cookies;
using Server.Core.Auth;

namespace Server.Api.Modules.Auth;

public static class AuthConstants
{
    public const string AuthScheme = CookieAuthenticationDefaults.AuthenticationScheme;
    public const string AuthCookieName = "cakra.auth";
    public const string AntiforgeryCookieName = "cakra.antiforgery";
    public const string AntiforgeryHeaderName = "X-XSRF-TOKEN";
    public const string LoginRateLimitPolicy = "auth-login-per-ip";

    public const string CanOperatePolicy = "CanOperate";
    public const string CanManagePolicy = "CanManage";
    public const string OwnerOnlyPolicy = "OwnerOnly";
    public const string AuthenticatedAllowPending2FaPolicy = "AuthenticatedAllowPending2Fa";

    public const string SecurityStampClaim = "cakra:security_stamp";
    public const string TwoFactorEnabledClaim = "cakra:two_factor_enabled";

    public static ClaimsPrincipal CreatePrincipal(User user)
    {
        ArgumentNullException.ThrowIfNull(user);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString("D")),
            new(ClaimTypes.Name, user.Username),
            new(ClaimTypes.Role, user.Role.ToString()),
            new(SecurityStampClaim, user.SecurityStamp),
            new(TwoFactorEnabledClaim, user.TwoFactorEnabled ? "true" : "false"),
        };

        var identity = new ClaimsIdentity(claims, AuthScheme);
        return new ClaimsPrincipal(identity);
    }
}
