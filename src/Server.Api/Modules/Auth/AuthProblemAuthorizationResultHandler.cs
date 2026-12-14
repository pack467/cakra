using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace Server.Api.Modules.Auth;

public sealed class AuthProblemAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler defaultHandler = new();

    public async Task HandleAsync(
        RequestDelegate next,
        HttpContext context,
        AuthorizationPolicy policy,
        PolicyAuthorizationResult authorizeResult)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(authorizeResult);

        if (authorizeResult.Challenged)
        {
            await WriteAuthProblemAsync(
                context,
                StatusCodes.Status401Unauthorized,
                "Authentication required.",
                "Sign in to access this resource.",
                "unauthorized").ConfigureAwait(false);
            return;
        }

        if (authorizeResult.Forbidden)
        {
            var missingOwner2Fa = authorizeResult.AuthorizationFailure is not null
                && (authorizeResult.AuthorizationFailure.FailedRequirements.OfType<OwnerTwoFactorRequirement>().Any()
                    || authorizeResult.AuthorizationFailure.FailureReasons.Any(r => r.Handler is OwnerTwoFactorHandler));

            if (missingOwner2Fa)
            {
                await WriteAuthProblemAsync(
                    context,
                    StatusCodes.Status403Forbidden,
                    "Two-factor authentication setup required.",
                    "Owner accounts must enable 2FA before accessing this resource.",
                    "two_factor_setup_required",
                    extra => extra["twoFactorSetupRequired"] = true).ConfigureAwait(false);
                return;
            }

            await WriteAuthProblemAsync(
                context,
                StatusCodes.Status403Forbidden,
                "Access denied.",
                "You do not have permission to access this resource.",
                "forbidden").ConfigureAwait(false);
            return;
        }

        await defaultHandler.HandleAsync(next, context, policy, authorizeResult).ConfigureAwait(false);
    }

    internal static async Task WriteAuthProblemAsync(
        HttpContext context,
        int statusCode,
        string title,
        string detail,
        string code,
        Action<IDictionary<string, object?>>? enrichExtensions = null)
    {
        context.Response.StatusCode = statusCode;
        var problem = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = detail,
            Instance = context.Request.Path,
        };
        problem.Extensions["code"] = code;
        enrichExtensions?.Invoke(problem.Extensions);

        var problemService = context.RequestServices.GetRequiredService<IProblemDetailsService>();
        await problemService.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = problem,
        }).ConfigureAwait(false);
    }
}
