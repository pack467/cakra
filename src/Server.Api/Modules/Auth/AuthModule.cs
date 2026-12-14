using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Server.Api.Configuration;
using Shared;

namespace Server.Api.Modules.Auth;

public sealed record AntiforgeryTokenResponse(string Token);

public static class AuthModule
{
    public static IServiceCollection AddAuthModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<SetupCoordinator>();
        services.AddSingleton<IPasswordHashingService, PasswordHashingService>();
        services.AddSingleton<ITotpService, TotpService>();
        services.AddSingleton<ITotpSecretProtector, TotpSecretProtector>();
        services.AddScoped<BillingCookieAuthenticationEvents>();
        services.AddSingleton<IAuthorizationHandler, OwnerTwoFactorHandler>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, AuthProblemAuthorizationResultHandler>();

        services.AddDataProtection().SetApplicationName(DataProtectionExtensions.ApplicationName);

        services
            .AddAuthentication(AuthConstants.AuthScheme)
            .AddCookie(AuthConstants.AuthScheme, options =>
            {
                options.Cookie.Name = AuthConstants.AuthCookieName;
                options.Cookie.HttpOnly = true;
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                options.Cookie.SameSite = SameSiteMode.Strict;
                options.Cookie.Path = "/";
                options.Cookie.IsEssential = true;
                options.SlidingExpiration = true;
                options.ExpireTimeSpan = TimeSpan.FromHours(8);
                options.EventsType = typeof(BillingCookieAuthenticationEvents);
            });

        services
            .AddOptions<CookieAuthenticationOptions>(AuthConstants.AuthScheme)
            .Configure<TimeProvider>((options, timeProvider) => options.TimeProvider = timeProvider);

        services.AddAuthorizationBuilder()
            .AddPolicy(AuthConstants.CanOperatePolicy, policy => policy
                .RequireAuthenticatedUser()
                .RequireRole(nameof(UserRole.Operator), nameof(UserRole.Admin), nameof(UserRole.Owner))
                .AddRequirements(new OwnerTwoFactorRequirement()))
            .AddPolicy(AuthConstants.CanManagePolicy, policy => policy
                .RequireAuthenticatedUser()
                .RequireRole(nameof(UserRole.Admin), nameof(UserRole.Owner))
                .AddRequirements(new OwnerTwoFactorRequirement()))
            .AddPolicy(AuthConstants.OwnerOnlyPolicy, policy => policy
                .RequireAuthenticatedUser()
                .RequireRole(nameof(UserRole.Owner))
                .AddRequirements(new OwnerTwoFactorRequirement()))
            .AddPolicy(AuthConstants.AuthenticatedAllowPending2FaPolicy, policy => policy
                .RequireAuthenticatedUser());

        services.AddAntiforgery(options =>
        {
            options.HeaderName = AuthConstants.AntiforgeryHeaderName;
            options.Cookie.Name = AuthConstants.AntiforgeryCookieName;
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.Path = "/";
            options.Cookie.IsEssential = true;
        });

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, _) =>
            {
                context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                var problem = new ProblemDetails
                {
                    Status = StatusCodes.Status429TooManyRequests,
                    Title = "Too many login attempts.",
                    Detail = "Rate limit exceeded. Please wait before trying again.",
                    Instance = context.HttpContext.Request.Path,
                };
                problem.Extensions["code"] = "rate_limit_exceeded";

                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    var seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
                    context.HttpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
                    problem.Extensions["retryAfterSeconds"] = seconds;
                }

                var problemService = context.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>();
                await problemService.WriteAsync(new ProblemDetailsContext
                {
                    HttpContext = context.HttpContext,
                    ProblemDetails = problem,
                }).ConfigureAwait(false);
            };

            options.AddPolicy(AuthConstants.LoginRateLimitPolicy, httpContext =>
            {
                var opts = httpContext.RequestServices.GetService<IOptions<ServerOptions>>()?.Value
                    ?? new ServerOptions();
                var partitionKey = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = opts.LoginRateLimitPermitLimit,
                    Window = TimeSpan.FromSeconds(opts.LoginRateLimitWindowSeconds),
                    QueueLimit = 0,
                    AutoReplenishment = true,
                });
            });
        });

        return services;
    }

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/api/auth/antiforgery", (HttpContext httpContext, IAntiforgery antiforgery) =>
        {
            var tokens = antiforgery.GetAndStoreTokens(httpContext);
            return Results.Ok(new AntiforgeryTokenResponse(tokens.RequestToken ?? string.Empty));
        })
        .AllowAnonymous()
        .WithName("GetAntiforgeryToken")
        .WithTags("Auth")
        .Produces<AntiforgeryTokenResponse>(StatusCodes.Status200OK);

        endpoints.MapAuthFlowEndpoints();
        endpoints.MapUsersEndpoints();

        return endpoints;
    }
}
