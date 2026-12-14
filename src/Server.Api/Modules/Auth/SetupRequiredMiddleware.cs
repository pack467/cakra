using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Server.Data;

namespace Server.Api.Modules.Auth;

public sealed class SetupRequiredMiddleware
{
    private readonly RequestDelegate next;

    public SetupRequiredMiddleware(RequestDelegate next)
    {
        ArgumentNullException.ThrowIfNull(next);
        this.next = next;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var path = context.Request.Path;
        if (path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase) && !IsSetupExemptPath(path))
        {
            var db = context.RequestServices.GetRequiredService<BillingDbContext>();
            var hasUsers = await db.Users.AsNoTracking().AnyAsync(context.RequestAborted).ConfigureAwait(false);
            if (!hasUsers)
            {
                context.Response.StatusCode = StatusCodes.Status409Conflict;
                var problem = new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
                    Title = "Initial setup is required.",
                    Detail = "Create the first Owner account via /api/setup/owner before accessing this endpoint.",
                    Instance = context.Request.Path,
                };
                problem.Extensions["setupRequired"] = true;
                problem.Extensions["code"] = "setup_required";

                var problemService = context.RequestServices.GetRequiredService<IProblemDetailsService>();
                await problemService.WriteAsync(new ProblemDetailsContext
                {
                    HttpContext = context,
                    ProblemDetails = problem,
                }).ConfigureAwait(false);
                return;
            }
        }

        await next(context).ConfigureAwait(false);
    }

    private static bool IsSetupExemptPath(PathString path) =>
        path.StartsWithSegments("/api/setup", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/auth/antiforgery", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/system/public-info", StringComparison.OrdinalIgnoreCase);
}
