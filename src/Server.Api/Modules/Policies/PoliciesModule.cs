using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Server.Api.Modules.Auth;

namespace Server.Api.Modules.Policies;

public static class PoliciesModule
{
    public static IServiceCollection AddPoliciesModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<IPolicyLookup, PolicyLookup>();
        return services;
    }

    public static IEndpointRouteBuilder MapPoliciesEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/api/policies", async (
            IPolicyLookup lookup,
            CancellationToken cancellationToken) =>
        {
            var policies = await lookup.ListAsync(cancellationToken).ConfigureAwait(false);
            return Results.Ok(policies);
        })
        .RequireAuthorization(AuthConstants.CanOperatePolicy)
        .WithName("ListPolicySummaries")
        .WithTags("Policies")
        .Produces<IReadOnlyList<PolicySummary>>(StatusCodes.Status200OK);

        return endpoints;
    }
}
