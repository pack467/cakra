using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Server.Data;

namespace Server.Api.Modules.Auth;

public sealed class BillingCookieAuthenticationEvents : CookieAuthenticationEvents
{
    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var principal = context.Principal;
        var userIdRaw = principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        var stamp = principal?.FindFirst(AuthConstants.SecurityStampClaim)?.Value;

        if (!Guid.TryParse(userIdRaw, out var userId) || string.IsNullOrWhiteSpace(stamp))
        {
            await RejectAsync(context).ConfigureAwait(false);
            return;
        }

        var db = context.HttpContext.RequestServices.GetRequiredService<BillingDbContext>();
        var user = await db.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.IsActive, u.SecurityStamp })
            .SingleOrDefaultAsync(context.HttpContext.RequestAborted)
            .ConfigureAwait(false);

        if (user is null
            || !user.IsActive
            || !string.Equals(user.SecurityStamp, stamp, StringComparison.Ordinal))
        {
            await RejectAsync(context).ConfigureAwait(false);
        }
    }

    public override Task RedirectToLogin(RedirectContext<CookieAuthenticationOptions> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return AuthProblemAuthorizationResultHandler.WriteAuthProblemAsync(
            context.HttpContext,
            StatusCodes.Status401Unauthorized,
            "Authentication required.",
            "Sign in to access this resource.",
            "unauthorized");
    }

    public override Task RedirectToAccessDenied(RedirectContext<CookieAuthenticationOptions> context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return AuthProblemAuthorizationResultHandler.WriteAuthProblemAsync(
            context.HttpContext,
            StatusCodes.Status403Forbidden,
            "Access denied.",
            "You do not have permission to access this resource.",
            "forbidden");
    }

    private static async Task RejectAsync(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(AuthConstants.AuthScheme).ConfigureAwait(false);
    }
}
