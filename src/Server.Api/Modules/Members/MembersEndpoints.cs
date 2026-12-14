using System.Security.Claims;
using System.Text.RegularExpressions;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Server.Api.Infrastructure;
using Server.Api.Modules.Auth;
using Shared;

namespace Server.Api.Modules.Members;

public sealed partial class CreateMemberRequestValidator : AbstractValidator<CreateMemberRequest>
{
    public CreateMemberRequestValidator()
    {
        RuleFor(x => x.Username)
            .NotEmpty()
            .Length(3, 64)
            .Must(u => !string.IsNullOrWhiteSpace(u) && UsernameRegex().IsMatch(u.Trim()))
            .WithMessage("Username must be 3-64 characters of letters, digits, dots, underscores, or hyphens.");

        RuleFor(x => x.Pin)
            .NotEmpty()
            .Must(p => !string.IsNullOrWhiteSpace(p) && PinRegex().IsMatch(p))
            .WithMessage("PIN must be 4 to 6 numeric digits.");

        RuleFor(x => x.Name)
            .NotEmpty()
            .MaximumLength(150);

        RuleFor(x => x.Phone)
            .MaximumLength(32)
            .When(x => x.Phone is not null);
    }

    [GeneratedRegex("^[a-zA-Z0-9._-]+$")]
    private static partial Regex UsernameRegex();

    [GeneratedRegex("^[0-9]{4,6}$")]
    private static partial Regex PinRegex();
}

public sealed class TopUpWalletRequestValidator : AbstractValidator<TopUpWalletRequest>
{
    private static readonly Money MaxSingleTopUp = Money.FromRupiah(100_000_000);

    public TopUpWalletRequestValidator()
    {
        RuleFor(x => x.Amount)
            .Must(a => a > Money.Zero && a <= MaxSingleTopUp)
            .WithMessage("Top-up amount must be between Rp 1 and Rp 100.000.000.");

        RuleFor(x => x.Note)
            .MaximumLength(128)
            .When(x => x.Note is not null);
    }
}

internal static class MembersEndpoints
{
    public static IEndpointRouteBuilder MapMemberEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup("/api/members")
            .WithTags("Members");

        group.MapGet("/", ListMembersAsync)
            .RequireAuthorization(AuthConstants.CanOperatePolicy)
            .WithName("ListMembers")
            .Produces<IReadOnlyList<MemberSummary>>(StatusCodes.Status200OK);

        group.MapPost("/", CreateMemberAsync)
            .RequireAuthorization(AuthConstants.CanManagePolicy)
            .WithValidation<CreateMemberRequest>()
            .WithName("CreateMember")
            .Produces<MemberSummary>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/{id:guid}/balance", GetMemberBalanceAsync)
            .RequireAuthorization(AuthConstants.CanOperatePolicy)
            .WithName("GetMemberBalance")
            .Produces<WalletBalanceResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/{id:guid}/topup", TopUpMemberAsync)
            .RequireAuthorization(AuthConstants.CanOperatePolicy)
            .WithValidation<TopUpWalletRequest>()
            .WithName("TopUpMemberWallet")
            .Produces<WalletTopUpResult>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return endpoints;
    }

    private static async Task<IResult> ListMembersAsync(
        IWalletService walletService,
        CancellationToken cancellationToken)
    {
        var members = await walletService.ListMembersAsync(cancellationToken).ConfigureAwait(false);
        return Results.Ok(members);
    }

    private static async Task<IResult> CreateMemberAsync(
        CreateMemberRequest request,
        HttpContext httpContext,
        IWalletService walletService,
        CancellationToken cancellationToken)
    {
        var (actor, operatorId) = GetActor(httpContext.User);
        try
        {
            var created = await walletService
                .CreateMemberAsync(request, actor, operatorId, cancellationToken)
                .ConfigureAwait(false);
            return Results.Created($"/api/members/{created.Id:D}", created);
        }
        catch (MemberConflictException ex)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Member conflict.",
                detail: ex.Message,
                instance: httpContext.Request.Path);
        }
        catch (MemberNotFoundException ex)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Related resource not found.",
                detail: ex.Message,
                instance: httpContext.Request.Path);
        }
    }

    private static async Task<IResult> GetMemberBalanceAsync(
        Guid id,
        HttpContext httpContext,
        IWalletService walletService,
        CancellationToken cancellationToken)
    {
        var balance = await walletService.GetBalanceAsync(id, cancellationToken).ConfigureAwait(false);
        if (balance is null)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Member not found.",
                detail: $"Member '{id}' was not found.",
                instance: httpContext.Request.Path);
        }

        return Results.Ok(balance);
    }

    private static async Task<IResult> TopUpMemberAsync(
        Guid id,
        TopUpWalletRequest request,
        HttpContext httpContext,
        IWalletService walletService,
        CancellationToken cancellationToken)
    {
        var (actor, operatorId) = GetActor(httpContext.User);
        try
        {
            var result = await walletService
                .TopUpAsync(id, request.Amount, actor, operatorId, request.Note, cancellationToken)
                .ConfigureAwait(false);
            return Results.Ok(result);
        }
        catch (MemberNotFoundException ex)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Member not found.",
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
