using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Server.Api.Modules.Audit;
using Server.Api.Modules.Auth;
using Server.Api.Modules.Devices;
using Server.Api.Modules.Licensing;
using Server.Api.Modules.Members;
using Server.Api.Modules.Notifications;
using Server.Api.Modules.Policies;
using Server.Api.Modules.Pos;
using Server.Api.Modules.Pricing;
using Server.Api.Modules.Reports;
using Server.Api.Modules.Sessions;
using Server.Api.Modules.Shifts;
using Server.Api.Modules.Updates;

namespace Server.Api.Modules;

public static class ModuleRegistrationExtensions
{
    public static IServiceCollection AddBillingModules(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services
            .AddAuthModule()
            .AddDevicesModule()
            .AddSessionsModule()
            .AddPricingModule()
            .AddMembersModule()
            .AddPosModule()
            .AddShiftsModule()
            .AddReportsModule()
            .AddPoliciesModule()
            .AddUpdatesModule()
            .AddNotificationsModule()
            .AddAuditModule()
            .AddLicensingModule();

        return services;
    }

    public static IEndpointRouteBuilder MapBillingModules(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints
            .MapAuthEndpoints()
            .MapDevicesEndpoints()
            .MapSessionsEndpoints()
            .MapPricingEndpoints()
            .MapMembersEndpoints()
            .MapPosEndpoints()
            .MapShiftsEndpoints()
            .MapReportsEndpoints()
            .MapPoliciesEndpoints()
            .MapUpdatesEndpoints()
            .MapNotificationsEndpoints()
            .MapAuditEndpoints()
            .MapLicensingEndpoints();

        return endpoints;
    }
}
