using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Server.Api.Infrastructure;
using Server.Api.Modules.Audit;
using Server.Api.Modules.Auth;
using Server.Api.Modules.Policies;
using Server.Api.Modules.Pricing;
using Server.Core.Devices;
using Server.Data;

namespace Server.Api.Modules.Devices;

internal static class DeviceGroupsEndpoints
{
    public static IEndpointRouteBuilder MapDeviceGroupEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup("/api/device-groups")
            .WithTags("DeviceGroups");

        group.MapGet("/", ListDeviceGroupsAsync)
            .RequireAuthorization(AuthConstants.CanOperatePolicy)
            .WithName("ListDeviceGroups")
            .Produces<IReadOnlyList<DeviceGroupResponse>>(StatusCodes.Status200OK);

        group.MapGet("/{id:guid}", GetDeviceGroupByIdAsync)
            .RequireAuthorization(AuthConstants.CanOperatePolicy)
            .WithName("GetDeviceGroupById")
            .Produces<DeviceGroupResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/", CreateDeviceGroupAsync)
            .RequireAuthorization(AuthConstants.CanManagePolicy)
            .WithValidation<CreateDeviceGroupRequest>()
            .WithName("CreateDeviceGroup")
            .Produces<DeviceGroupResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/{id:guid}", UpdateDeviceGroupAsync)
            .RequireAuthorization(AuthConstants.CanManagePolicy)
            .WithValidation<UpdateDeviceGroupRequest>()
            .WithName("UpdateDeviceGroup")
            .Produces<DeviceGroupResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/{id:guid}", DeleteDeviceGroupAsync)
            .RequireAuthorization(AuthConstants.CanManagePolicy)
            .WithName("DeleteDeviceGroup")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return endpoints;
    }

    private static async Task<IResult> ListDeviceGroupsAsync(
        BillingDbContext db,
        IPricingProfileLookup pricingLookup,
        IPolicyLookup policyLookup,
        CancellationToken cancellationToken)
    {
        var groups = await db.DeviceGroups
            .AsNoTracking()
            .OrderBy(g => g.Name)
            .Select(g => new
            {
                g.Id,
                g.Name,
                g.PcClass,
                g.PricingProfileId,
                g.PolicyId,
                DeviceCount = g.Devices.Count,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var profiles = (await pricingLookup.ListAsync(cancellationToken).ConfigureAwait(false))
            .ToDictionary(p => p.Id, p => p.Name);
        var policies = (await policyLookup.ListAsync(cancellationToken).ConfigureAwait(false))
            .ToDictionary(p => p.Id, p => p.Name);

        var response = groups
            .Select(g => new DeviceGroupResponse(
                Id: g.Id,
                Name: g.Name,
                PcClass: g.PcClass,
                PricingProfileId: g.PricingProfileId,
                PricingProfileName: g.PricingProfileId.HasValue && profiles.TryGetValue(g.PricingProfileId.Value, out var pName) ? pName : null,
                PolicyId: g.PolicyId,
                PolicyName: g.PolicyId.HasValue && policies.TryGetValue(g.PolicyId.Value, out var polName) ? polName : null,
                DeviceCount: g.DeviceCount))
            .ToList();

        return Results.Ok(response);
    }

    private static async Task<IResult> GetDeviceGroupByIdAsync(
        Guid id,
        BillingDbContext db,
        IPricingProfileLookup pricingLookup,
        IPolicyLookup policyLookup,
        CancellationToken cancellationToken)
    {
        var group = await db.DeviceGroups
            .AsNoTracking()
            .Where(g => g.Id == id)
            .Select(g => new
            {
                g.Id,
                g.Name,
                g.PcClass,
                g.PricingProfileId,
                g.PolicyId,
                DeviceCount = g.Devices.Count,
            })
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (group is null)
        {
            return AuthEndpoints.ProblemResult(
                StatusCodes.Status404NotFound,
                "Device group not found.",
                "Grup PC tidak ditemukan.",
                "device_group_not_found");
        }

        var profiles = (await pricingLookup.ListAsync(cancellationToken).ConfigureAwait(false))
            .ToDictionary(p => p.Id, p => p.Name);
        var policies = (await policyLookup.ListAsync(cancellationToken).ConfigureAwait(false))
            .ToDictionary(p => p.Id, p => p.Name);

        return Results.Ok(new DeviceGroupResponse(
            Id: group.Id,
            Name: group.Name,
            PcClass: group.PcClass,
            PricingProfileId: group.PricingProfileId,
            PricingProfileName: group.PricingProfileId.HasValue && profiles.TryGetValue(group.PricingProfileId.Value, out var pName) ? pName : null,
            PolicyId: group.PolicyId,
            PolicyName: group.PolicyId.HasValue && policies.TryGetValue(group.PolicyId.Value, out var polName) ? polName : null,
            DeviceCount: group.DeviceCount));
    }

    private static async Task<IResult> CreateDeviceGroupAsync(
        CreateDeviceGroupRequest request,
        HttpContext httpContext,
        BillingDbContext db,
        IPricingProfileLookup pricingLookup,
        IPolicyLookup policyLookup,
        IAuditLogger audit,
        CancellationToken cancellationToken)
    {
        var trimmedName = request.Name.Trim();
        var duplicate = await HasDuplicateNameAsync(db, trimmedName, excludeId: null, cancellationToken)
            .ConfigureAwait(false);
        if (duplicate)
        {
            return AuthEndpoints.ProblemResult(
                StatusCodes.Status409Conflict,
                "Device group name already exists.",
                "Nama grup PC sudah digunakan.",
                "device_group_name_exists");
        }

        var refError = await ValidateForeignReferencesAsync(
            request.PricingProfileId,
            request.PolicyId,
            pricingLookup,
            policyLookup,
            cancellationToken).ConfigureAwait(false);
        if (refError is not null)
        {
            return refError;
        }

        var entity = new DeviceGroup
        {
            Name = trimmedName,
            PcClass = request.PcClass,
            PricingProfileId = request.PricingProfileId,
            PolicyId = request.PolicyId,
        };

        var actor = httpContext.User.Identity?.Name ?? "unknown";
        db.DeviceGroups.Add(entity);
        audit.Stage(
            actor,
            "device_groups.created",
            entity.Id.ToString("D"),
            new
            {
                name = entity.Name,
                pcClass = entity.PcClass.ToString(),
                pricingProfileId = entity.PricingProfileId,
                policyId = entity.PolicyId,
            });

        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            return AuthEndpoints.ProblemResult(
                StatusCodes.Status409Conflict,
                "Device group name already exists.",
                "Nama grup PC sudah digunakan.",
                "device_group_name_exists");
        }

        var response = await BuildSingleResponseAsync(entity, 0, pricingLookup, policyLookup, cancellationToken)
            .ConfigureAwait(false);
        return Results.Created($"/api/device-groups/{entity.Id:D}", response);
    }

    private static async Task<IResult> UpdateDeviceGroupAsync(
        Guid id,
        UpdateDeviceGroupRequest request,
        HttpContext httpContext,
        BillingDbContext db,
        IPricingProfileLookup pricingLookup,
        IPolicyLookup policyLookup,
        IAuditLogger audit,
        CancellationToken cancellationToken)
    {
        var entity = await db.DeviceGroups
            .SingleOrDefaultAsync(g => g.Id == id, cancellationToken)
            .ConfigureAwait(false);

        if (entity is null)
        {
            return AuthEndpoints.ProblemResult(
                StatusCodes.Status404NotFound,
                "Device group not found.",
                "Grup PC tidak ditemukan.",
                "device_group_not_found");
        }

        var trimmedName = request.Name.Trim();
        var duplicate = await HasDuplicateNameAsync(db, trimmedName, excludeId: id, cancellationToken)
            .ConfigureAwait(false);
        if (duplicate)
        {
            return AuthEndpoints.ProblemResult(
                StatusCodes.Status409Conflict,
                "Device group name already exists.",
                "Nama grup PC sudah digunakan.",
                "device_group_name_exists");
        }

        var refError = await ValidateForeignReferencesAsync(
            request.PricingProfileId,
            request.PolicyId,
            pricingLookup,
            policyLookup,
            cancellationToken).ConfigureAwait(false);
        if (refError is not null)
        {
            return refError;
        }

        var oldName = entity.Name;
        var oldPcClass = entity.PcClass;

        entity.Name = trimmedName;
        entity.PcClass = request.PcClass;
        entity.PricingProfileId = request.PricingProfileId;
        entity.PolicyId = request.PolicyId;

        var actor = httpContext.User.Identity?.Name ?? "unknown";
        audit.Stage(
            actor,
            "device_groups.updated",
            entity.Id.ToString("D"),
            new
            {
                oldName,
                newName = entity.Name,
                oldPcClass = oldPcClass.ToString(),
                newPcClass = entity.PcClass.ToString(),
                pricingProfileId = entity.PricingProfileId,
                policyId = entity.PolicyId,
            });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var deviceCount = await db.Devices.AsNoTracking().CountAsync(d => d.GroupId == id, cancellationToken).ConfigureAwait(false);
        var response = await BuildSingleResponseAsync(entity, deviceCount, pricingLookup, policyLookup, cancellationToken)
            .ConfigureAwait(false);
        return Results.Ok(response);
    }

    private static async Task<IResult> DeleteDeviceGroupAsync(
        Guid id,
        HttpContext httpContext,
        BillingDbContext db,
        IAuditLogger audit,
        CancellationToken cancellationToken)
    {
        var entity = await db.DeviceGroups
            .SingleOrDefaultAsync(g => g.Id == id, cancellationToken)
            .ConfigureAwait(false);

        if (entity is null)
        {
            return AuthEndpoints.ProblemResult(
                StatusCodes.Status404NotFound,
                "Device group not found.",
                "Grup PC tidak ditemukan.",
                "device_group_not_found");
        }

        var assignedCount = await db.Devices
            .AsNoTracking()
            .CountAsync(d => d.GroupId == id, cancellationToken)
            .ConfigureAwait(false);

        if (assignedCount > 0)
        {
            return AuthEndpoints.ProblemResult(
                StatusCodes.Status409Conflict,
                "Device group is still in use.",
                "Pindahkan semua PC dari grup ini sebelum menghapus grup.",
                "device_group_in_use");
        }

        var actor = httpContext.User.Identity?.Name ?? "unknown";
        db.DeviceGroups.Remove(entity);
        audit.Stage(
            actor,
            "device_groups.deleted",
            entity.Id.ToString("D"),
            new { name = entity.Name, pcClass = entity.PcClass.ToString() });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static async Task<bool> HasDuplicateNameAsync(
        BillingDbContext db,
        string candidateName,
        Guid? excludeId,
        CancellationToken cancellationToken)
    {
        var existingNames = await db.DeviceGroups
            .AsNoTracking()
            .Where(g => !excludeId.HasValue || g.Id != excludeId.Value)
            .Select(g => g.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return existingNames.Any(n => string.Equals(n, candidateName, StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<IResult?> ValidateForeignReferencesAsync(
        Guid? pricingProfileId,
        Guid? policyId,
        IPricingProfileLookup pricingLookup,
        IPolicyLookup policyLookup,
        CancellationToken cancellationToken)
    {
        if (pricingProfileId.HasValue
            && !await pricingLookup.ExistsAsync(pricingProfileId.Value, cancellationToken).ConfigureAwait(false))
        {
            return AuthEndpoints.ProblemResult(
                StatusCodes.Status400BadRequest,
                "Invalid pricing profile.",
                "Profil tarif yang dipilih tidak ditemukan.",
                "pricing_profile_not_found");
        }

        if (policyId.HasValue
            && !await policyLookup.ExistsAsync(policyId.Value, cancellationToken).ConfigureAwait(false))
        {
            return AuthEndpoints.ProblemResult(
                StatusCodes.Status400BadRequest,
                "Invalid policy.",
                "Policy yang dipilih tidak ditemukan.",
                "policy_not_found");
        }

        return null;
    }

    private static async Task<DeviceGroupResponse> BuildSingleResponseAsync(
        DeviceGroup entity,
        int deviceCount,
        IPricingProfileLookup pricingLookup,
        IPolicyLookup policyLookup,
        CancellationToken cancellationToken)
    {
        string? pricingProfileName = null;
        if (entity.PricingProfileId.HasValue)
        {
            var profiles = await pricingLookup.ListAsync(cancellationToken).ConfigureAwait(false);
            pricingProfileName = profiles.FirstOrDefault(p => p.Id == entity.PricingProfileId.Value)?.Name;
        }

        string? policyName = null;
        if (entity.PolicyId.HasValue)
        {
            var policies = await policyLookup.ListAsync(cancellationToken).ConfigureAwait(false);
            policyName = policies.FirstOrDefault(p => p.Id == entity.PolicyId.Value)?.Name;
        }

        return new DeviceGroupResponse(
            Id: entity.Id,
            Name: entity.Name,
            PcClass: entity.PcClass,
            PricingProfileId: entity.PricingProfileId,
            PricingProfileName: pricingProfileName,
            PolicyId: entity.PolicyId,
            PolicyName: policyName,
            DeviceCount: deviceCount);
    }
}
