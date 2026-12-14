using System.Security.Claims;
using System.Text.Json;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.Api.Infrastructure;
using Server.Api.Modules.Auth;
using Server.Core.Sessions;

namespace Server.Api.Modules.Sessions;

internal static class SessionsEndpoints
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapSessionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup("/api/sessions")
            .WithTags("Sessions")
            .RequireAuthorization(AuthConstants.CanOperatePolicy);

        group.MapGet("/", ListSessionsAsync)
            .WithName("ListSessions")
            .Produces<IReadOnlyList<SessionDto>>(StatusCodes.Status200OK);

        group.MapGet("/{id:guid}", GetSessionAsync)
            .WithName("GetSession")
            .Produces<SessionDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/start", StartSessionAsync)
            .WithValidation<StartSessionRequest>()
            .WithName("StartSession")
            .Produces<SessionDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPost("/{id:guid}/extend", ExtendSessionAsync)
            .WithValidation<ExtendSessionRequest>()
            .WithName("ExtendSession")
            .Produces<SessionDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPost("/{id:guid}/move", MoveSessionAsync)
            .WithValidation<MoveSessionRequest>()
            .WithName("MoveSession")
            .Produces<SessionDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPost("/{id:guid}/pause", PauseSessionAsync)
            .WithName("PauseSession")
            .Produces<SessionDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{id:guid}/resume", ResumeSessionAsync)
            .WithName("ResumeSession")
            .Produces<SessionDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{id:guid}/end", EndSessionAsync)
            .WithName("EndSession")
            .Produces<SessionDto>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return endpoints;
    }

    private static async Task<IResult> ListSessionsAsync(
        ISessionService sessionService,
        bool activeOnly = false,
        Guid? deviceId = null,
        Guid? memberId = null,
        CancellationToken cancellationToken = default)
    {
        var sessions = await sessionService
            .ListSessionsAsync(activeOnly, deviceId, memberId, cancellationToken)
            .ConfigureAwait(false);
        return Results.Ok(sessions);
    }

    private static async Task<IResult> GetSessionAsync(
        Guid id,
        HttpContext httpContext,
        ISessionService sessionService,
        CancellationToken cancellationToken)
    {
        var session = await sessionService.GetSessionAsync(id, cancellationToken).ConfigureAwait(false);
        return session is null
            ? Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Session not found.",
                detail: $"Session '{id}' was not found.",
                instance: httpContext.Request.Path)
            : Results.Ok(session);
    }

    private static async Task<IResult> StartSessionAsync(
        StartSessionRequest request,
        HttpContext httpContext,
        ISessionService sessionService,
        CancellationToken cancellationToken)
    {
        var (actor, operatorId) = GetActor(httpContext.User);
        return await ExecuteMappedAsync(httpContext, async () =>
        {
            var created = await sessionService
                .StartSessionAsync(request, actor, operatorId, dispatchCommandsInBackground: false, cancellationToken)
                .ConfigureAwait(false);
            return Results.Created($"/api/sessions/{created.Id:D}", created);
        }).ConfigureAwait(false);
    }

    private static async Task<IResult> ExtendSessionAsync(
        Guid id,
        ExtendSessionRequest request,
        HttpContext httpContext,
        ISessionService sessionService,
        CancellationToken cancellationToken)
    {
        var (actor, operatorId) = GetActor(httpContext.User);
        return await ExecuteMappedAsync(httpContext, async () =>
        {
            var updated = await sessionService
                .ExtendSessionAsync(id, request, actor, operatorId, cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(updated);
        }).ConfigureAwait(false);
    }

    private static async Task<IResult> MoveSessionAsync(
        Guid id,
        MoveSessionRequest request,
        HttpContext httpContext,
        ISessionService sessionService,
        CancellationToken cancellationToken)
    {
        var (actor, operatorId) = GetActor(httpContext.User);
        return await ExecuteMappedAsync(httpContext, async () =>
        {
            var moved = await sessionService
                .MoveSessionAsync(id, request.TargetDeviceId, actor, operatorId, cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(moved);
        }).ConfigureAwait(false);
    }

    private static async Task<IResult> PauseSessionAsync(
        Guid id,
        HttpContext httpContext,
        ISessionService sessionService,
        CancellationToken cancellationToken)
    {
        var (actor, operatorId) = GetActor(httpContext.User);
        return await ExecuteMappedAsync(httpContext, async () =>
        {
            var paused = await sessionService
                .PauseSessionAsync(id, actor, operatorId, cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(paused);
        }).ConfigureAwait(false);
    }

    private static async Task<IResult> ResumeSessionAsync(
        Guid id,
        HttpContext httpContext,
        ISessionService sessionService,
        CancellationToken cancellationToken)
    {
        var (actor, operatorId) = GetActor(httpContext.User);
        return await ExecuteMappedAsync(httpContext, async () =>
        {
            var resumed = await sessionService
                .ResumeSessionAsync(id, actor, operatorId, cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(resumed);
        }).ConfigureAwait(false);
    }

    private static async Task<IResult> EndSessionAsync(
        Guid id,
        HttpContext httpContext,
        ISessionService sessionService,
        IValidator<EndSessionRequest> validator,
        CancellationToken cancellationToken)
    {
        var request = new EndSessionRequest();
        if (httpContext.Request.ContentLength is > 0 || httpContext.Request.HasJsonContentType())
        {
            try
            {
                var parsed = await JsonSerializer
                    .DeserializeAsync<EndSessionRequest>(httpContext.Request.Body, JsonOptions, cancellationToken)
                    .ConfigureAwait(false);
                if (parsed is not null)
                {
                    request = parsed;
                }
            }
            catch (JsonException ex)
            {
                return Results.Problem(
                    statusCode: StatusCodes.Status400BadRequest,
                    title: "Invalid JSON payload.",
                    detail: ex.Message,
                    instance: httpContext.Request.Path);
            }
        }

        var validation = await validator.ValidateAsync(request, cancellationToken).ConfigureAwait(false);
        if (!validation.IsValid)
        {
            throw new ValidationException(validation.Errors);
        }

        var (actor, operatorId) = GetActor(httpContext.User);
        return await ExecuteMappedAsync(httpContext, async () =>
        {
            var closed = await sessionService
                .EndSessionAsync(id, request.Reason, actor, operatorId, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(closed);
        }).ConfigureAwait(false);
    }

    private static async Task<IResult> ExecuteMappedAsync(HttpContext httpContext, Func<Task<IResult>> action)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (SessionNotFoundException ex)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Resource not found.",
                detail: ex.Message,
                instance: httpContext.Request.Path);
        }
        catch (SessionConflictException ex)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Session conflict.",
                detail: ex.Message,
                instance: httpContext.Request.Path);
        }
        catch (SessionRuleException ex)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Session rule violated.",
                detail: ex.Message,
                instance: httpContext.Request.Path);
        }
    }

    private static (string Actor, Guid? OperatorId) GetActor(ClaimsPrincipal user)
    {
        var actor = user.FindFirst(ClaimTypes.Name)?.Value ?? "system";
        var idRaw = user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        Guid? operatorId = Guid.TryParse(idRaw, out var parsed) ? parsed : null;
        return (actor, operatorId);
    }
}
