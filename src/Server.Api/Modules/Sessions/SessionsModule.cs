using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Server.Api.Modules.Sessions;

public static class SessionsModule
{
    public static IServiceCollection AddSessionsModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<MemberPinRateLimiter>();
        services.AddScoped<ISessionService, SessionService>();
        services.AddScoped<ISessionRecoveryService, SessionRecoveryService>();
        services.AddScoped<ISessionHeartbeatService, SessionHeartbeatService>();
        services.AddScoped<IClientSessionGateway, ClientSessionGateway>();
        services.AddSingleton<SessionTicker>();
        services.AddHostedService(sp => sp.GetRequiredService<SessionTicker>());
        return services;
    }

    public static IEndpointRouteBuilder MapSessionsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapSessionEndpoints();
        return endpoints;
    }
}
