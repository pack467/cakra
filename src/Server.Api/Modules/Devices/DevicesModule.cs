using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Server.Api.Configuration;
using Shared.Protocol;

namespace Server.Api.Modules.Devices;

public static class DevicesModule
{
    public static IServiceCollection AddDevicesModule(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSignalR();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<PairingCoordinator>();
        services.AddSingleton<ConnectionRegistry>();
        services.AddSingleton<IDashboardNotifier, DashboardNotifier>();
        services.TryAddSingleton<IClientCommandSender, SignalRClientCommandSender>();
        services.TryAddSingleton<ICommandDispatcher, CommandDispatcher>();
        services.TryAddSingleton<IDeviceSessionTerminator, SignalRDeviceSessionTerminator>();
        services.AddSingleton<IServerCertificateThumbprintProvider, ServerCertificateThumbprintProvider>();

        services.AddSingleton<DeviceWatchdog>();
        services.AddHostedService(sp => sp.GetRequiredService<DeviceWatchdog>());

        // Register "Device" authentication scheme without changing the default "Cookies" scheme.
        services
            .AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, DeviceAuthenticationHandler>(
                DeviceConstants.DeviceAuthScheme,
                _ => { });

        services.AddAuthorizationBuilder()
            .AddPolicy(DeviceConstants.DeviceAuthenticatedPolicy, policy => policy
                .AddAuthenticationSchemes(DeviceConstants.DeviceAuthScheme)
                .RequireAuthenticatedUser());

        services.Configure<RateLimiterOptions>(options =>
        {
            options.AddPolicy(DeviceConstants.PairRateLimitPolicy, httpContext =>
            {
                var opts = httpContext.RequestServices.GetService<IOptions<ServerOptions>>()?.Value
                    ?? new ServerOptions();
                var partitionKey = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = opts.PairRateLimitPermitLimit,
                    Window = TimeSpan.FromSeconds(opts.PairRateLimitWindowSeconds),
                    QueueLimit = 0,
                    AutoReplenishment = true,
                });
            });
        });

        return services;
    }

    public static IEndpointRouteBuilder MapDevicesEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapHub<ClientHub>(ProtocolConstants.HubRoute);
        endpoints.MapHub<DashboardHub>(DeviceConstants.DashboardHubRoute);

        endpoints.MapPairingEndpoints();
        endpoints.MapDeviceGroupEndpoints();
        endpoints.MapDeviceManagementEndpoints();
        endpoints.MapDeviceCommandEndpoints();

        return endpoints;
    }
}
