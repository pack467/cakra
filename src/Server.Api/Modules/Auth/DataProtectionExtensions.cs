using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Server.Api.Configuration;

namespace Server.Api.Modules.Auth;

public static class DataProtectionExtensions
{
    public const string ApplicationName = "Cakra.Billing";

    public static IServiceCollection AddBillingDataProtection(
        this IServiceCollection services,
        ServerOptions serverOptions)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(serverOptions);

        var dp = services.AddDataProtection().SetApplicationName(ApplicationName);

        if (serverOptions.UseEphemeralDataProtectionKeys)
        {
            dp.UseEphemeralDataProtectionProvider();
            return services;
        }

        var keysDirectory = serverOptions.ResolveKeysDirectory();
        Directory.CreateDirectory(keysDirectory);
        dp.PersistKeysToFileSystem(new DirectoryInfo(keysDirectory));

        if (OperatingSystem.IsWindows())
        {
            dp.ProtectKeysWithDpapi();
        }

        return services;
    }
}
