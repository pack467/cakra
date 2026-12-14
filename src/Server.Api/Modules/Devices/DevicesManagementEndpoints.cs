using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Server.Api.Infrastructure;
using Server.Api.Modules.Audit;
using Server.Api.Modules.Auth;
using Server.Core.Devices;
using Server.Data;
using Shared;

namespace Server.Api.Modules.Devices;

internal static class DevicesManagementEndpoints
{
    public static IEndpointRouteBuilder MapDeviceManagementEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup("/api/devices")
            .WithTags("Devices");

        group.MapGet("/", ListDevicesAsync)
            .RequireAuthorization(AuthConstants.CanOperatePolicy)
            .WithName("ListDevices")
            .Produces<IReadOnlyList<DeviceResponse>>(StatusCodes.Status200OK);

        group.MapGet("/{id:guid}", GetDeviceByIdAsync)
            .RequireAuthorization(AuthConstants.CanOperatePolicy)
            .WithName("GetDeviceById")
            .Produces<DeviceResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPut("/{id:guid}", UpdateDeviceAsync)
            .RequireAuthorization(AuthConstants.CanManagePolicy)
            .WithValidation<UpdateDeviceRequest>()
            .WithName("UpdateDevice")
            .Produces<DeviceResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/{id:guid}/revoke", RevokeDeviceAsync)
            .RequireAuthorization(AuthConstants.CanManagePolicy)
            .WithName("RevokeDevice")
            .Produces<DeviceResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return endpoints;
    }

    private static async Task<IResult> ListDevicesAsync(
        BillingDbContext db,
        CancellationToken cancellationToken)
    {
        var devices = await db.Devices
            .AsNoTracking()
            .Include(d => d.Group)
            .OrderBy(d => d.Name)
            .ThenBy(d => d.Mac)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var response = devices.Select(d => DeviceResponse.FromEntity(d, d.Group)).ToList();
        return Results.Ok(response);
    }

    private static async Task<IResult> GetDeviceByIdAsync(
        Guid id,
        BillingDbContext db,
        CancellationToken cancellationToken)
    {
        var device = await db.Devices
            .AsNoTracking()
            .Include(d => d.Group)
            .SingleOrDefaultAsync(d => d.Id == id, cancellationToken)
            .ConfigureAwait(false);

        if (device is null)
        {
            return AuthEndpoints.ProblemResult(
                StatusCodes.Status404NotFound,
                "Device not found.",
                "Perangkat PC tidak ditemukan.",
                "device_not_found");
        }

        return Results.Ok(DeviceResponse.FromEntity(device, device.Group));
    }

    private static async Task<IResult> UpdateDeviceAsync(
        Guid id,
        UpdateDeviceRequest request,
        HttpContext httpContext,
        BillingDbContext db,
        IAuditLogger audit,
        CancellationToken cancellationToken)
    {
        var device = await db.Devices
            .Include(d => d.Group)
            .SingleOrDefaultAsync(d => d.Id == id, cancellationToken)
            .ConfigureAwait(false);

        if (device is null)
        {
            return AuthEndpoints.ProblemResult(
                StatusCodes.Status404NotFound,
                "Device not found.",
                "Perangkat PC tidak ditemukan.",
                "device_not_found");
        }

        DeviceGroup? nextGroup = null;
        if (request.GroupId.HasValue)
        {
            nextGroup = await db.DeviceGroups
                .AsNoTracking()
                .SingleOrDefaultAsync(g => g.Id == request.GroupId.Value, cancellationToken)
                .ConfigureAwait(false);

            if (nextGroup is null)
            {
                return AuthEndpoints.ProblemResult(
                    StatusCodes.Status400BadRequest,
                    "Invalid device group.",
                    "Grup PC yang dipilih tidak ditemukan.",
                    "device_group_not_found");
            }
        }

        var oldName = device.Name;
        var oldGroupId = device.GroupId;

        device.Name = request.Name.Trim();
        device.GroupId = request.GroupId;

        var actor = httpContext.User.Identity?.Name ?? "unknown";
        audit.Stage(
            actor,
            "devices.updated",
            device.Id.ToString("D"),
            new
            {
                oldName,
                newName = device.Name,
                oldGroupId,
                newGroupId = device.GroupId,
            });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Results.Ok(DeviceResponse.FromEntity(device, nextGroup));
    }

    private static async Task<IResult> RevokeDeviceAsync(
        Guid id,
        HttpContext httpContext,
        BillingDbContext db,
        IAuditLogger audit,
        IDeviceSessionTerminator sessionTerminator,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var device = await db.Devices
            .Include(d => d.Group)
            .SingleOrDefaultAsync(d => d.Id == id, cancellationToken)
            .ConfigureAwait(false);

        if (device is null)
        {
            return AuthEndpoints.ProblemResult(
                StatusCodes.Status404NotFound,
                "Device not found.",
                "Perangkat PC tidak ditemukan.",
                "device_not_found");
        }

        var nowUtc = timeProvider.GetUtcNow();
        device.TokenHash = null;
        device.RevokedAt = nowUtc;
        device.Status = DeviceStatus.Offline;

        var actor = httpContext.User.Identity?.Name ?? "unknown";
        audit.Stage(
            actor,
            "devices.revoked",
            device.Id.ToString("D"),
            new { name = device.Name, mac = device.Mac });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await sessionTerminator.DisconnectDeviceAsync(device.Id, "revoked", cancellationToken).ConfigureAwait(false);

        return Results.Ok(DeviceResponse.FromEntity(device, device.Group));
    }
}
