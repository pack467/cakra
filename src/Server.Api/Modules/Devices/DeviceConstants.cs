using System.Security.Claims;

namespace Server.Api.Modules.Devices;

public static class DeviceConstants
{
    public const string DeviceAuthScheme = "Device";
    public const string DeviceAuthenticatedPolicy = "DeviceAuthenticated";
    public const string PairRateLimitPolicy = "devices-pair-per-ip";
    public const string DashboardHubRoute = "/hubs/dashboard";
    public const string DashboardOperatorsGroup = "operators";

    public const string DeviceIdClaim = ClaimTypes.NameIdentifier;
    public const string DeviceNameClaim = ClaimTypes.Name;
    public const string DeviceMacClaim = "cakra:device_mac";
}
