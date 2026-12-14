using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Server.Api.Infrastructure;
using Server.Api.Modules.Audit;
using Server.Core.Auth;
using Server.Data;
using Shared;

namespace Server.Api.Modules.Auth;

internal static class UsersEndpoints
{
    public static IEndpointRouteBuilder MapUsersEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup("/api/users")
            .WithTags("Users");

        group.MapGet("/", ListUsersAsync)
            .RequireAuthorization(AuthConstants.CanManagePolicy)
            .WithName("ListUsers")
            .Produces<IReadOnlyList<AuthUserResponse>>(StatusCodes.Status200OK);

        group.MapGet("/{id:guid}", GetUserByIdAsync)
            .RequireAuthorization(AuthConstants.CanManagePolicy)
            .WithName("GetUserById")
            .Produces<AuthUserResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/", CreateUserAsync)
            .RequireAuthorization(AuthConstants.CanManagePolicy)
            .WithValidation<CreateUserRequest>()
            .WithName("CreateUser")
            .Produces<AuthUserResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/{id:guid}", UpdateUserAsync)
            .RequireAuthorization(AuthConstants.CanManagePolicy)
            .WithValidation<UpdateUserRequest>()
            .WithName("UpdateUser")
            .Produces<AuthUserResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/{id:guid}", DeactivateUserAsync)
            .RequireAuthorization(AuthConstants.CanManagePolicy)
            .WithName("DeactivateUser")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{id:guid}/reset-2fa", ResetTwoFactorAsync)
            .RequireAuthorization(AuthConstants.OwnerOnlyPolicy)
            .WithName("ResetUserTwoFactor")
            .Produces<AuthUserResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return endpoints;
    }

    private static async Task<IResult> ListUsersAsync(
        BillingDbContext db,
        CancellationToken cancellationToken)
    {
        var users = await db.Users
            .AsNoTracking()
            .OrderBy(u => u.CreatedAt)
            .ThenBy(u => u.Username)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var response = users.Select(AuthUserResponse.FromEntity).ToList();
        return Results.Ok(response);
    }

    private static async Task<IResult> GetUserByIdAsync(
        Guid id,
        BillingDbContext db,
        CancellationToken cancellationToken)
    {
        var user = await db.Users
            .AsNoTracking()
            .SingleOrDefaultAsync(u => u.Id == id, cancellationToken)
            .ConfigureAwait(false);

        if (user is null)
        {
            return AuthEndpoints.ProblemResult(
                StatusCodes.Status404NotFound,
                "User not found.",
                "Pengguna tidak ditemukan.",
                "user_not_found");
        }

        return Results.Ok(AuthUserResponse.FromEntity(user));
    }

    private static async Task<IResult> CreateUserAsync(
        CreateUserRequest request,
        HttpContext httpContext,
        BillingDbContext db,
        IPasswordHashingService hasher,
        IAuditLogger audit,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var callerIsOwner = httpContext.User.IsInRole(nameof(UserRole.Owner));
        if (!callerIsOwner && request.Role == UserRole.Owner)
        {
            return AuthEndpoints.ProblemResult(
                StatusCodes.Status403Forbidden,
                "Insufficient role.",
                "Admin tidak diizinkan membuat akun Owner.",
                "admin_cannot_manage_owner");
        }

        var normalizedUsername = AuthValidationRules.NormalizeUsername(request.Username);
        var exists = await db.Users
            .AsNoTracking()
            .AnyAsync(u => u.Username == normalizedUsername, cancellationToken)
            .ConfigureAwait(false);
        if (exists)
        {
            return AuthEndpoints.ProblemResult(
                StatusCodes.Status409Conflict,
                "Username already exists.",
                "Username sudah digunakan.",
                "username_exists");
        }

        var user = new User
        {
            Username = normalizedUsername,
            Role = request.Role,
            IsActive = true,
            TwoFactorEnabled = false,
            SecurityStamp = Guid.NewGuid().ToString("N"),
            CreatedAt = timeProvider.GetUtcNow(),
        };
        user.PasswordHash = hasher.HashPassword(user, request.Password);

        var actor = httpContext.User.Identity?.Name ?? "unknown";
        db.Users.Add(user);
        audit.Stage(
            actor,
            "users.created",
            user.Id.ToString("D"),
            new { username = user.Username, role = user.Role.ToString() });

        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            return AuthEndpoints.ProblemResult(
                StatusCodes.Status409Conflict,
                "Username already exists.",
                "Username sudah digunakan.",
                "username_exists");
        }

        return Results.Created($"/api/users/{user.Id:D}", AuthUserResponse.FromEntity(user));
    }

    private static async Task<IResult> UpdateUserAsync(
        Guid id,
        UpdateUserRequest request,
        HttpContext httpContext,
        BillingDbContext db,
        IPasswordHashingService hasher,
        IAuditLogger audit,
        CancellationToken cancellationToken)
    {
        var target = await db.Users
            .SingleOrDefaultAsync(u => u.Id == id, cancellationToken)
            .ConfigureAwait(false);
        if (target is null)
        {
            return AuthEndpoints.ProblemResult(
                StatusCodes.Status404NotFound,
                "User not found.",
                "Pengguna tidak ditemukan.",
                "user_not_found");
        }

        var callerIsOwner = httpContext.User.IsInRole(nameof(UserRole.Owner));
        if (!callerIsOwner && (target.Role == UserRole.Owner || request.Role == UserRole.Owner))
        {
            return AuthEndpoints.ProblemResult(
                StatusCodes.Status403Forbidden,
                "Insufficient role.",
                "Admin tidak diizinkan mengubah atau mempromosikan akun Owner.",
                "admin_cannot_manage_owner");
        }

        var nextRole = request.Role ?? target.Role;
        var nextIsActive = request.IsActive ?? target.IsActive;
        var demotingOrDeactivatingOwner =
            target.Role == UserRole.Owner
            && target.IsActive
            && (nextRole != UserRole.Owner || !nextIsActive);

        if (demotingOrDeactivatingOwner)
        {
            var otherActiveOwners = await db.Users
                .AsNoTracking()
                .CountAsync(u => u.Role == UserRole.Owner && u.IsActive && u.Id != target.Id, cancellationToken)
                .ConfigureAwait(false);

            if (otherActiveOwners == 0)
            {
                return AuthEndpoints.ProblemResult(
                    StatusCodes.Status409Conflict,
                    "Last active Owner protected.",
                    "Owner aktif terakhir tidak dapat dinonaktifkan atau diturunkan perannya.",
                    "last_active_owner_protected");
            }
        }

        var oldRole = target.Role;
        var oldIsActive = target.IsActive;
        var passwordReset = !string.IsNullOrEmpty(request.NewPassword);
        var securityChanged = nextRole != oldRole || nextIsActive != oldIsActive || passwordReset;

        target.Role = nextRole;
        target.IsActive = nextIsActive;

        if (passwordReset)
        {
            target.PasswordHash = hasher.HashPassword(target, request.NewPassword!);
            LoginLockoutPolicy.ResetOnSuccess(target);
        }

        if (securityChanged)
        {
            target.SecurityStamp = Guid.NewGuid().ToString("N");
        }

        var actor = httpContext.User.Identity?.Name ?? "unknown";
        audit.Stage(
            actor,
            "users.updated",
            target.Id.ToString("D"),
            new
            {
                username = target.Username,
                oldRole = oldRole.ToString(),
                newRole = target.Role.ToString(),
                oldIsActive,
                newIsActive = target.IsActive,
                passwordReset,
            });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Results.Ok(AuthUserResponse.FromEntity(target));
    }

    private static async Task<IResult> DeactivateUserAsync(
        Guid id,
        HttpContext httpContext,
        BillingDbContext db,
        IAuditLogger audit,
        CancellationToken cancellationToken)
    {
        var target = await db.Users
            .SingleOrDefaultAsync(u => u.Id == id, cancellationToken)
            .ConfigureAwait(false);
        if (target is null)
        {
            return AuthEndpoints.ProblemResult(
                StatusCodes.Status404NotFound,
                "User not found.",
                "Pengguna tidak ditemukan.",
                "user_not_found");
        }

        var callerIsOwner = httpContext.User.IsInRole(nameof(UserRole.Owner));
        if (!callerIsOwner && target.Role == UserRole.Owner)
        {
            return AuthEndpoints.ProblemResult(
                StatusCodes.Status403Forbidden,
                "Insufficient role.",
                "Admin tidak diizinkan menonaktifkan akun Owner.",
                "admin_cannot_manage_owner");
        }

        if (target.Role == UserRole.Owner && target.IsActive)
        {
            var otherActiveOwners = await db.Users
                .AsNoTracking()
                .CountAsync(u => u.Role == UserRole.Owner && u.IsActive && u.Id != target.Id, cancellationToken)
                .ConfigureAwait(false);

            if (otherActiveOwners == 0)
            {
                return AuthEndpoints.ProblemResult(
                    StatusCodes.Status409Conflict,
                    "Last active Owner protected.",
                    "Owner aktif terakhir tidak dapat dinonaktifkan.",
                    "last_active_owner_protected");
            }
        }

        target.IsActive = false;
        target.SecurityStamp = Guid.NewGuid().ToString("N");

        var actor = httpContext.User.Identity?.Name ?? "unknown";
        audit.Stage(
            actor,
            "users.deactivated",
            target.Id.ToString("D"),
            new { username = target.Username, role = target.Role.ToString() });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static async Task<IResult> ResetTwoFactorAsync(
        Guid id,
        HttpContext httpContext,
        BillingDbContext db,
        IAuditLogger audit,
        CancellationToken cancellationToken)
    {
        var target = await db.Users
            .SingleOrDefaultAsync(u => u.Id == id, cancellationToken)
            .ConfigureAwait(false);
        if (target is null)
        {
            return AuthEndpoints.ProblemResult(
                StatusCodes.Status404NotFound,
                "User not found.",
                "Pengguna tidak ditemukan.",
                "user_not_found");
        }

        target.TwoFactorEnabled = false;
        target.TotpSecretEnc = null;
        target.PendingTotpSecretEnc = null;
        target.LastTotpTimeStep = null;
        target.SecurityStamp = Guid.NewGuid().ToString("N");

        var actor = httpContext.User.Identity?.Name ?? "unknown";
        audit.Stage(
            actor,
            "users.2fa_reset",
            target.Id.ToString("D"),
            new { username = target.Username, role = target.Role.ToString() });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Results.Ok(AuthUserResponse.FromEntity(target));
    }
}
