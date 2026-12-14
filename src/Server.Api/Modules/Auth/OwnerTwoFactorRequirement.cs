using Microsoft.AspNetCore.Authorization;
using Shared;

namespace Server.Api.Modules.Auth;

public sealed class OwnerTwoFactorRequirement : IAuthorizationRequirement;

public sealed class OwnerTwoFactorHandler : AuthorizationHandler<OwnerTwoFactorRequirement>
{
    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        OwnerTwoFactorRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);

        if (context.User.Identity?.IsAuthenticated != true)
        {
            return Task.CompletedTask;
        }

        if (!context.User.IsInRole(nameof(UserRole.Owner)))
        {
            context.Succeed(requirement);
            return Task.CompletedTask;
        }

        var twoFactorEnabled = context.User.FindFirst(AuthConstants.TwoFactorEnabledClaim)?.Value;
        if (string.Equals(twoFactorEnabled, "true", StringComparison.OrdinalIgnoreCase))
        {
            context.Succeed(requirement);
        }
        else
        {
            context.Fail(new AuthorizationFailureReason(
                this,
                "Owner accounts must enable two-factor authentication before accessing this resource."));
        }

        return Task.CompletedTask;
    }
}
