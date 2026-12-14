using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Server.Api.Configuration;
using Server.Api.Infrastructure;
using Server.Api.Modules.Audit;
using Server.Core.Auth;
using Server.Core.Settings;
using Server.Data;
using Shared;

namespace Server.Api.Modules.Auth;

internal static class AuthEndpoints
{
    private const string SetupCompletedSettingKey = "auth.setup_completed";
    private const string GenericLoginErrorMessage = "Username atau password salah.";

    public static IEndpointRouteBuilder MapAuthFlowEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/api/setup/status", GetSetupStatusAsync)
            .AllowAnonymous()
            .WithName("GetSetupStatus")
            .WithTags("Setup")
            .Produces<SetupStatusResponse>(StatusCodes.Status200OK);

        endpoints.MapPost("/api/setup/owner", SetupOwnerAsync)
            .AllowAnonymous()
            .WithValidation<SetupOwnerRequest>()
            .WithName("SetupOwner")
            .WithTags("Setup")
            .Produces<AuthUserResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        endpoints.MapPost("/api/auth/login", LoginAsync)
            .AllowAnonymous()
            .RequireRateLimiting(AuthConstants.LoginRateLimitPolicy)
            .WithValidation<LoginRequest>()
            .WithName("Login")
            .WithTags("Auth")
            .Produces<LoginResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status423Locked)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        endpoints.MapPost("/api/auth/logout", LogoutAsync)
            .RequireAuthorization(AuthConstants.AuthenticatedAllowPending2FaPolicy)
            .WithName("Logout")
            .WithTags("Auth")
            .Produces(StatusCodes.Status204NoContent);

        endpoints.MapGet("/api/auth/me", GetCurrentUserAsync)
            .RequireAuthorization(AuthConstants.AuthenticatedAllowPending2FaPolicy)
            .WithName("GetCurrentUser")
            .WithTags("Auth")
            .Produces<AuthUserResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        endpoints.MapPost("/api/auth/2fa/setup", SetupTwoFactorAsync)
            .RequireAuthorization(AuthConstants.AuthenticatedAllowPending2FaPolicy)
            .WithName("SetupTwoFactor")
            .WithTags("Auth")
            .Produces<TwoFactorSetupResponse>(StatusCodes.Status200OK);

        endpoints.MapPost("/api/auth/2fa/verify", VerifyTwoFactorAsync)
            .RequireAuthorization(AuthConstants.AuthenticatedAllowPending2FaPolicy)
            .WithValidation<TwoFactorVerifyRequest>()
            .WithName("VerifyTwoFactor")
            .WithTags("Auth")
            .Produces<AuthUserResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest);

        endpoints.MapPost("/api/auth/change-password", ChangePasswordAsync)
            .RequireAuthorization(AuthConstants.CanOperatePolicy)
            .WithValidation<ChangePasswordRequest>()
            .WithName("ChangePassword")
            .WithTags("Auth")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest);

        return endpoints;
    }

    private static async Task<IResult> GetSetupStatusAsync(
        BillingDbContext db,
        CancellationToken cancellationToken)
    {
        var hasUsers = await db.Users.AsNoTracking().AnyAsync(cancellationToken).ConfigureAwait(false);
        return Results.Ok(new SetupStatusResponse(SetupRequired: !hasUsers));
    }

    private static async Task<IResult> SetupOwnerAsync(
        SetupOwnerRequest request,
        HttpContext httpContext,
        BillingDbContext db,
        IPasswordHashingService hasher,
        IAuditLogger audit,
        SetupCoordinator coordinator,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        using var _ = await coordinator.AcquireAsync(cancellationToken).ConfigureAwait(false);

        if (await db.Users.AsNoTracking().AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            return ProblemResult(
                StatusCodes.Status409Conflict,
                "Setup already completed.",
                "An initial Owner account already exists.",
                "setup_already_completed");
        }

        var nowUtc = timeProvider.GetUtcNow();
        var normalizedUsername = AuthValidationRules.NormalizeUsername(request.Username);

        var owner = new User
        {
            Username = normalizedUsername,
            Role = UserRole.Owner,
            IsActive = true,
            TwoFactorEnabled = false,
            SecurityStamp = Guid.NewGuid().ToString("N"),
            CreatedAt = nowUtc,
        };
        owner.PasswordHash = hasher.HashPassword(owner, request.Password);

        db.Users.Add(owner);

        // Sentinel PK row guards cross-process concurrent setup calls on PostgreSQL & SQLite.
        var sentinelExists = await db.Settings
            .AsNoTracking()
            .AnyAsync(s => s.Key == SetupCompletedSettingKey, cancellationToken)
            .ConfigureAwait(false);
        if (!sentinelExists)
        {
            db.Settings.Add(new Setting
            {
                Key = SetupCompletedSettingKey,
                ValueJson = JsonSerializer.Serialize(new { completedAtUtc = nowUtc }),
            });
        }

        audit.Stage(
            normalizedUsername,
            "auth.setup_owner",
            owner.Id.ToString("D"),
            new { username = normalizedUsername, role = nameof(UserRole.Owner) });

        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            return ProblemResult(
                StatusCodes.Status409Conflict,
                "Setup already completed.",
                "An initial Owner account already exists.",
                "setup_already_completed");
        }

        await SignInAsync(httpContext, owner).ConfigureAwait(false);

        var response = AuthUserResponse.FromEntity(owner);
        return Results.Created($"/api/users/{owner.Id:D}", response);
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request,
        HttpContext httpContext,
        BillingDbContext db,
        IPasswordHashingService hasher,
        ITotpService totpService,
        ITotpSecretProtector secretProtector,
        IAuditLogger audit,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var nowUtc = timeProvider.GetUtcNow();
        var normalizedUsername = AuthValidationRules.NormalizeUsername(request.Username);

        var user = await db.Users
            .SingleOrDefaultAsync(u => u.Username == normalizedUsername, cancellationToken)
            .ConfigureAwait(false);

        if (user is null)
        {
            hasher.VerifyDummyPassword(request.Password);
            await audit.LogAsync(
                normalizedUsername,
                "auth.login_failed",
                normalizedUsername,
                new { reason = "invalid_credentials" },
                cancellationToken).ConfigureAwait(false);

            return InvalidCredentialsResult();
        }

        if (!user.IsActive)
        {
            hasher.VerifyDummyPassword(request.Password);
            await audit.LogAsync(
                user.Username,
                "auth.login_failed",
                user.Id.ToString("D"),
                new { reason = "inactive_account" },
                cancellationToken).ConfigureAwait(false);

            return InvalidCredentialsResult();
        }

        if (LoginLockoutPolicy.IsLockedOut(user, nowUtc))
        {
            var remainingSeconds = LoginLockoutPolicy.GetRemainingLockoutSeconds(user, nowUtc);
            await audit.LogAsync(
                user.Username,
                "auth.login_blocked_lockout",
                user.Id.ToString("D"),
                new { remainingSeconds },
                cancellationToken).ConfigureAwait(false);

            return AccountLockedResult(user, nowUtc);
        }

        var passwordStatus = hasher.VerifyPassword(user, user.PasswordHash, request.Password);
        if (passwordStatus == PasswordVerificationStatus.Failed)
        {
            var justLocked = LoginLockoutPolicy.RecordFailedAttempt(user, nowUtc);
            audit.Stage(
                user.Username,
                "auth.login_failed",
                user.Id.ToString("D"),
                new { reason = "invalid_password", failedAttempts = user.FailedAttempts });

            if (justLocked)
            {
                audit.Stage(
                    user.Username,
                    "auth.lockout",
                    user.Id.ToString("D"),
                    new { failedAttempts = user.FailedAttempts, lockedUntilUtc = user.LockedUntil });
            }

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return justLocked ? AccountLockedResult(user, nowUtc) : InvalidCredentialsResult();
        }

        if (passwordStatus == PasswordVerificationStatus.SuccessRehashNeeded)
        {
            user.PasswordHash = hasher.HashPassword(user, request.Password);
        }

        if (user.TwoFactorEnabled)
        {
            if (string.IsNullOrWhiteSpace(request.TotpCode))
            {
                if (db.ChangeTracker.HasChanges())
                {
                    await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                }

                return Results.Ok(new LoginResponse(
                    Authenticated: false,
                    RequiresTwoFactor: true,
                    RequiresTwoFactorSetup: false,
                    User: null));
            }

            if (string.IsNullOrWhiteSpace(user.TotpSecretEnc))
            {
                return InvalidCredentialsResult();
            }

            var secret = secretProtector.Unprotect(user.TotpSecretEnc);
            var totpResult = totpService.VerifyCode(secret, request.TotpCode, nowUtc, user.LastTotpTimeStep);
            if (!totpResult.IsValid)
            {
                var justLocked = LoginLockoutPolicy.RecordFailedAttempt(user, nowUtc);
                var reason = totpResult.Outcome == TotpVerificationOutcome.Replayed
                    ? "replayed_totp"
                    : "invalid_totp";

                audit.Stage(
                    user.Username,
                    "auth.login_failed",
                    user.Id.ToString("D"),
                    new { reason, failedAttempts = user.FailedAttempts });

                if (justLocked)
                {
                    audit.Stage(
                        user.Username,
                        "auth.lockout",
                        user.Id.ToString("D"),
                        new { failedAttempts = user.FailedAttempts, lockedUntilUtc = user.LockedUntil });
                }

                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

                if (justLocked)
                {
                    return AccountLockedResult(user, nowUtc);
                }

                return ProblemResult(
                    StatusCodes.Status401Unauthorized,
                    "Invalid two-factor authentication code.",
                    totpResult.Outcome == TotpVerificationOutcome.Replayed
                        ? "Kode 2FA sudah pernah digunakan. Tunggu kode berikutnya."
                        : "Kode 2FA tidak valid.",
                    reason);
            }

            user.LastTotpTimeStep = totpResult.MatchedTimeStep;
        }

        LoginLockoutPolicy.ResetOnSuccess(user);
        audit.Stage(
            user.Username,
            "auth.login_succeeded",
            user.Id.ToString("D"),
            new { role = user.Role.ToString(), twoFactorUsed = user.TwoFactorEnabled });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await SignInAsync(httpContext, user).ConfigureAwait(false);

        var userDto = AuthUserResponse.FromEntity(user);
        return Results.Ok(new LoginResponse(
            Authenticated: true,
            RequiresTwoFactor: false,
            RequiresTwoFactorSetup: userDto.RequiresTwoFactorSetup,
            User: userDto));
    }

    private static async Task<IResult> LogoutAsync(
        HttpContext httpContext,
        IAuditLogger audit,
        CancellationToken cancellationToken)
    {
        var actor = httpContext.User.Identity?.Name ?? "unknown";
        var userId = httpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? actor;

        await audit.LogAsync(actor, "auth.logout", userId, null, cancellationToken).ConfigureAwait(false);
        await httpContext.SignOutAsync(AuthConstants.AuthScheme).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static async Task<IResult> GetCurrentUserAsync(
        HttpContext httpContext,
        BillingDbContext db,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(httpContext.User, out var userId))
        {
            return ProblemResult(
                StatusCodes.Status401Unauthorized,
                "Authentication required.",
                "Sign in to access this resource.",
                "unauthorized");
        }

        var user = await db.Users
            .AsNoTracking()
            .SingleOrDefaultAsync(u => u.Id == userId && u.IsActive, cancellationToken)
            .ConfigureAwait(false);

        if (user is null)
        {
            return ProblemResult(
                StatusCodes.Status401Unauthorized,
                "Authentication required.",
                "Sign in to access this resource.",
                "unauthorized");
        }

        return Results.Ok(AuthUserResponse.FromEntity(user));
    }

    private static async Task<IResult> SetupTwoFactorAsync(
        HttpContext httpContext,
        BillingDbContext db,
        ITotpService totpService,
        ITotpSecretProtector secretProtector,
        IAuditLogger audit,
        IOptions<ServerOptions> serverOptions,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(httpContext.User, out var userId))
        {
            return Results.Unauthorized();
        }

        var user = await db.Users
            .SingleOrDefaultAsync(u => u.Id == userId && u.IsActive, cancellationToken)
            .ConfigureAwait(false);
        if (user is null)
        {
            return Results.Unauthorized();
        }

        var secret = totpService.GenerateSecretBase32();
        user.PendingTotpSecretEnc = secretProtector.Protect(secret);

        audit.Stage(
            user.Username,
            "auth.2fa_setup_initiated",
            user.Id.ToString("D"),
            new { role = user.Role.ToString() });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        var issuer = serverOptions.Value.CafeName;
        var otpAuthUri = totpService.BuildOtpAuthUri(issuer, user.Username, secret);
        return Results.Ok(new TwoFactorSetupResponse(secret, otpAuthUri, issuer, user.Username));
    }

    private static async Task<IResult> VerifyTwoFactorAsync(
        TwoFactorVerifyRequest request,
        HttpContext httpContext,
        BillingDbContext db,
        ITotpService totpService,
        ITotpSecretProtector secretProtector,
        IAuditLogger audit,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(httpContext.User, out var userId))
        {
            return Results.Unauthorized();
        }

        var user = await db.Users
            .SingleOrDefaultAsync(u => u.Id == userId && u.IsActive, cancellationToken)
            .ConfigureAwait(false);
        if (user is null)
        {
            return Results.Unauthorized();
        }

        if (string.IsNullOrWhiteSpace(user.PendingTotpSecretEnc))
        {
            return ProblemResult(
                StatusCodes.Status400BadRequest,
                "Two-factor setup not started.",
                "Start 2FA setup via /api/auth/2fa/setup before verifying a code.",
                "two_factor_setup_not_started");
        }

        var pendingSecret = secretProtector.Unprotect(user.PendingTotpSecretEnc);
        var verification = totpService.VerifyCode(pendingSecret, request.Code, timeProvider.GetUtcNow(), lastUsedTimeStep: null);
        if (!verification.IsValid)
        {
            await audit.LogAsync(
                user.Username,
                "auth.2fa_verify_failed",
                user.Id.ToString("D"),
                new { reason = "invalid_totp" },
                cancellationToken).ConfigureAwait(false);

            return ProblemResult(
                StatusCodes.Status400BadRequest,
                "Invalid two-factor code.",
                "Kode verifikasi 2FA tidak valid.",
                "invalid_totp");
        }

        user.TotpSecretEnc = user.PendingTotpSecretEnc;
        user.PendingTotpSecretEnc = null;
        user.TwoFactorEnabled = true;
        user.LastTotpTimeStep = verification.MatchedTimeStep;
        user.SecurityStamp = Guid.NewGuid().ToString("N");

        audit.Stage(
            user.Username,
            "auth.2fa_enabled",
            user.Id.ToString("D"),
            new { role = user.Role.ToString() });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await SignInAsync(httpContext, user).ConfigureAwait(false);

        return Results.Ok(AuthUserResponse.FromEntity(user));
    }

    private static async Task<IResult> ChangePasswordAsync(
        ChangePasswordRequest request,
        HttpContext httpContext,
        BillingDbContext db,
        IPasswordHashingService hasher,
        IAuditLogger audit,
        CancellationToken cancellationToken)
    {
        if (!TryGetCurrentUserId(httpContext.User, out var userId))
        {
            return Results.Unauthorized();
        }

        var user = await db.Users
            .SingleOrDefaultAsync(u => u.Id == userId && u.IsActive, cancellationToken)
            .ConfigureAwait(false);
        if (user is null)
        {
            return Results.Unauthorized();
        }

        if (hasher.VerifyPassword(user, user.PasswordHash, request.CurrentPassword) == PasswordVerificationStatus.Failed)
        {
            await audit.LogAsync(
                user.Username,
                "auth.password_change_failed",
                user.Id.ToString("D"),
                new { reason = "invalid_current_password" },
                cancellationToken).ConfigureAwait(false);

            return ProblemResult(
                StatusCodes.Status400BadRequest,
                "Invalid current password.",
                "Password saat ini tidak cocok.",
                "invalid_current_password");
        }

        user.PasswordHash = hasher.HashPassword(user, request.NewPassword);
        user.SecurityStamp = Guid.NewGuid().ToString("N");

        audit.Stage(
            user.Username,
            "auth.password_changed",
            user.Id.ToString("D"),
            new { selfService = true });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await SignInAsync(httpContext, user).ConfigureAwait(false);

        return Results.NoContent();
    }

    internal static bool TryGetCurrentUserId(ClaimsPrincipal principal, out Guid userId)
    {
        var raw = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(raw, out userId);
    }

    private static Task SignInAsync(HttpContext httpContext, User user) =>
        httpContext.SignInAsync(
            AuthConstants.AuthScheme,
            AuthConstants.CreatePrincipal(user),
            new AuthenticationProperties { IsPersistent = false });

    private static IResult InvalidCredentialsResult() =>
        ProblemResult(
            StatusCodes.Status401Unauthorized,
            "Login failed.",
            GenericLoginErrorMessage,
            "invalid_credentials");

    private static IResult AccountLockedResult(User user, DateTimeOffset nowUtc)
    {
        var retryAfterSeconds = LoginLockoutPolicy.GetRemainingLockoutSeconds(user, nowUtc);
        return Results.Problem(
            statusCode: StatusCodes.Status423Locked,
            title: "Account temporarily locked.",
            detail: "Akun terkunci sementara karena terlalu banyak percobaan login gagal.",
            extensions: new Dictionary<string, object?>
            {
                ["code"] = "account_locked",
                ["retryAfterSeconds"] = retryAfterSeconds,
                ["lockedUntilUtc"] = user.LockedUntil,
            });
    }

    internal static IResult ProblemResult(int statusCode, string title, string detail, string code) =>
        Results.Problem(
            statusCode: statusCode,
            title: title,
            detail: detail,
            extensions: new Dictionary<string, object?> { ["code"] = code });
}
