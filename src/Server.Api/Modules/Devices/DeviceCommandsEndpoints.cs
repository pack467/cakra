using System.Text.Json;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Server.Api.Infrastructure;
using Server.Api.Modules.Audit;
using Server.Api.Modules.Auth;
using Server.Core.Devices;
using Server.Data;
using Shared.Protocol;

namespace Server.Api.Modules.Devices;

internal static class DeviceCommandsEndpoints
{
    private const int DefaultHistoryLimit = 50;

    public static IEndpointRouteBuilder MapDeviceCommandEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup("/api/devices/{id:guid}/commands")
            .WithTags("DeviceCommands")
            .RequireAuthorization(AuthConstants.CanOperatePolicy);

        group.MapGet("/", ListDeviceCommandsAsync)
            .WithName("ListDeviceCommands")
            .Produces<IReadOnlyList<DeviceCommandDeliveryResult>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/lock", SendLockCommandAsync)
            .WithName("SendDeviceLockCommand")
            .Produces<DeviceCommandDeliveryResult>(StatusCodes.Status200OK)
            .Produces<DeviceCommandDeliveryResult>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/unlock", SendUnlockCommandAsync)
            .WithName("SendDeviceUnlockCommand")
            .Produces<DeviceCommandDeliveryResult>(StatusCodes.Status200OK)
            .Produces<DeviceCommandDeliveryResult>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/message", SendMessageCommandAsync)
            .WithValidation<DeviceMessageCommandRequest>()
            .WithName("SendDeviceMessageCommand")
            .Produces<DeviceCommandDeliveryResult>(StatusCodes.Status200OK)
            .Produces<DeviceCommandDeliveryResult>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/restart", SendRestartCommandAsync)
            .WithName("SendDeviceRestartCommand")
            .Produces<DeviceCommandDeliveryResult>(StatusCodes.Status200OK)
            .Produces<DeviceCommandDeliveryResult>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/shutdown", SendShutdownCommandAsync)
            .WithName("SendDeviceShutdownCommand")
            .Produces<DeviceCommandDeliveryResult>(StatusCodes.Status200OK)
            .Produces<DeviceCommandDeliveryResult>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return endpoints;
    }

    private static async Task<IResult> ListDeviceCommandsAsync(
        Guid id,
        BillingDbContext db,
        CancellationToken cancellationToken)
    {
        var exists = await db.Devices
            .AsNoTracking()
            .AnyAsync(d => d.Id == id, cancellationToken)
            .ConfigureAwait(false);

        if (!exists)
        {
            return DeviceNotFound();
        }

        var commands = await db.Commands
            .AsNoTracking()
            .Where(c => c.DeviceId == id)
            .OrderByDescending(c => c.IssuedAt)
            .Take(DefaultHistoryLimit)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var response = commands
            .Select(c => DeviceCommandDeliveryResult.FromEntity(c, wasReplay: false))
            .ToList();

        return Results.Ok(response);
    }

    private static async Task<IResult> SendLockCommandAsync(
        Guid id,
        IValidator<DeviceCommandRequest> validator,
        HttpContext httpContext,
        BillingDbContext db,
        IAuditLogger audit,
        ICommandDispatcher dispatcher,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var (ok, request, errorResult) = await TryReadOptionalJsonBodyAsync<DeviceCommandRequest>(httpContext, cancellationToken)
            .ConfigureAwait(false);
        if (!ok)
        {
            return errorResult!;
        }

        if (request is not null)
        {
            var validation = await validator.ValidateAsync(request, cancellationToken).ConfigureAwait(false);
            if (!validation.IsValid)
            {
                return Results.ValidationProblem(validation.ToDictionary(), statusCode: StatusCodes.Status400BadRequest);
            }
        }

        var command = new Shared.Protocol.Lock(
            request?.CommandId ?? Guid.CreateVersion7(),
            timeProvider.GetUtcNow());

        return await DispatchCommandAsync(id, command, httpContext, db, audit, dispatcher, cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task<IResult> SendUnlockCommandAsync(
        Guid id,
        IValidator<DeviceCommandRequest> validator,
        HttpContext httpContext,
        BillingDbContext db,
        IAuditLogger audit,
        ICommandDispatcher dispatcher,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var (ok, request, errorResult) = await TryReadOptionalJsonBodyAsync<DeviceCommandRequest>(httpContext, cancellationToken)
            .ConfigureAwait(false);
        if (!ok)
        {
            return errorResult!;
        }

        if (request is not null)
        {
            var validation = await validator.ValidateAsync(request, cancellationToken).ConfigureAwait(false);
            if (!validation.IsValid)
            {
                return Results.ValidationProblem(validation.ToDictionary(), statusCode: StatusCodes.Status400BadRequest);
            }
        }

        var command = new Unlock(
            request?.CommandId ?? Guid.CreateVersion7(),
            timeProvider.GetUtcNow());

        return await DispatchCommandAsync(id, command, httpContext, db, audit, dispatcher, cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task<IResult> SendMessageCommandAsync(
        Guid id,
        DeviceMessageCommandRequest request,
        HttpContext httpContext,
        BillingDbContext db,
        IAuditLogger audit,
        ICommandDispatcher dispatcher,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var command = new Message(
            request.CommandId ?? Guid.CreateVersion7(),
            timeProvider.GetUtcNow(),
            request.Text.Trim());

        return await DispatchCommandAsync(id, command, httpContext, db, audit, dispatcher, cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task<IResult> SendRestartCommandAsync(
        Guid id,
        IValidator<DevicePowerCommandRequest> validator,
        HttpContext httpContext,
        BillingDbContext db,
        IAuditLogger audit,
        ICommandDispatcher dispatcher,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var (ok, request, errorResult) = await TryReadOptionalJsonBodyAsync<DevicePowerCommandRequest>(httpContext, cancellationToken)
            .ConfigureAwait(false);
        if (!ok)
        {
            return errorResult!;
        }

        var effective = request ?? new DevicePowerCommandRequest();
        var validation = await validator.ValidateAsync(effective, cancellationToken).ConfigureAwait(false);
        if (!validation.IsValid)
        {
            return Results.ValidationProblem(validation.ToDictionary(), statusCode: StatusCodes.Status400BadRequest);
        }

        var command = new Restart(
            effective.CommandId ?? Guid.CreateVersion7(),
            timeProvider.GetUtcNow(),
            effective.DelaySeconds);

        return await DispatchCommandAsync(id, command, httpContext, db, audit, dispatcher, cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task<IResult> SendShutdownCommandAsync(
        Guid id,
        IValidator<DevicePowerCommandRequest> validator,
        HttpContext httpContext,
        BillingDbContext db,
        IAuditLogger audit,
        ICommandDispatcher dispatcher,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var (ok, request, errorResult) = await TryReadOptionalJsonBodyAsync<DevicePowerCommandRequest>(httpContext, cancellationToken)
            .ConfigureAwait(false);
        if (!ok)
        {
            return errorResult!;
        }

        var effective = request ?? new DevicePowerCommandRequest();
        var validation = await validator.ValidateAsync(effective, cancellationToken).ConfigureAwait(false);
        if (!validation.IsValid)
        {
            return Results.ValidationProblem(validation.ToDictionary(), statusCode: StatusCodes.Status400BadRequest);
        }

        var command = new Shutdown(
            effective.CommandId ?? Guid.CreateVersion7(),
            timeProvider.GetUtcNow(),
            effective.DelaySeconds);

        return await DispatchCommandAsync(id, command, httpContext, db, audit, dispatcher, cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task<(bool Ok, T? Value, IResult? ErrorResult)> TryReadOptionalJsonBodyAsync<T>(
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var request = httpContext.Request;
        if (request.ContentLength is 0)
        {
            return (true, default, null);
        }

        if (!request.HasJsonContentType())
        {
            if (request.ContentLength is null)
            {
                return (true, default, null);
            }

            return (
                false,
                default,
                AuthEndpoints.ProblemResult(
                    StatusCodes.Status415UnsupportedMediaType,
                    "Unsupported media type.",
                    "Body perintah harus berformat application/json.",
                    "unsupported_media_type"));
        }

        try
        {
            var value = await request.ReadFromJsonAsync<T>(cancellationToken).ConfigureAwait(false);
            return (true, value, null);
        }
        catch (JsonException)
        {
            return (
                false,
                default,
                AuthEndpoints.ProblemResult(
                    StatusCodes.Status400BadRequest,
                    "Invalid JSON payload.",
                    "Payload JSON perintah tidak valid.",
                    "invalid_json_payload"));
        }
    }

    private static async Task<IResult> DispatchCommandAsync(
        Guid deviceId,
        ServerCommand command,
        HttpContext httpContext,
        BillingDbContext db,
        IAuditLogger audit,
        ICommandDispatcher dispatcher,
        CancellationToken cancellationToken)
    {
        var deviceExists = await db.Devices
            .AsNoTracking()
            .AnyAsync(d => d.Id == deviceId, cancellationToken)
            .ConfigureAwait(false);

        if (!deviceExists)
        {
            return DeviceNotFound();
        }

        DeviceCommandDeliveryResult result;
        try
        {
            result = await dispatcher.SendAsync(deviceId, command, cancellationToken).ConfigureAwait(false);
        }
        catch (CommandIdConflictException)
        {
            return AuthEndpoints.ProblemResult(
                StatusCodes.Status409Conflict,
                "Command ID conflict.",
                "CommandId sudah digunakan untuk perangkat lain.",
                "command_id_conflict");
        }

        if (!result.WasIdempotentReplay)
        {
            var actor = httpContext.User.Identity?.Name ?? "unknown";
            audit.Stage(
                actor,
                "devices.command_issued",
                deviceId.ToString("D"),
                new
                {
                    commandId = result.CommandId,
                    type = result.Type,
                    status = result.Status.ToString(),
                    attempts = result.Attempts,
                });

            await db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
        }

        return result.Status == CommandStatus.Pending
            ? Results.Accepted($"/api/devices/{deviceId:D}/commands", result)
            : Results.Ok(result);
    }

    private static IResult DeviceNotFound() =>
        AuthEndpoints.ProblemResult(
            StatusCodes.Status404NotFound,
            "Device not found.",
            "Perangkat PC tidak ditemukan.",
            "device_not_found");
}
