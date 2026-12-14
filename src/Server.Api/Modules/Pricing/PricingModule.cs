using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Server.Api.Modules.Auth;
using Server.Pricing;

namespace Server.Api.Modules.Pricing;

public static class PricingModule
{
    public static IServiceCollection AddPricingModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton<IPricingEngine, PricingEngine>();
        services.AddScoped<IPricingProfileLookup, PricingProfileLookup>();
        services.AddScoped<IPricingContextLoader, PricingContextLoader>();
        return services;
    }

    public static IEndpointRouteBuilder MapPricingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/api/pricing/profiles", async (
            IPricingProfileLookup lookup,
            CancellationToken cancellationToken) =>
        {
            var profiles = await lookup.ListAsync(cancellationToken).ConfigureAwait(false);
            return Results.Ok(profiles);
        })
        .RequireAuthorization(AuthConstants.CanOperatePolicy)
        .WithName("ListPricingProfileSummaries")
        .WithTags("Pricing")
        .Produces<IReadOnlyList<PricingProfileSummary>>(StatusCodes.Status200OK);

        return endpoints;
    }
}
