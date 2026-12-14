using System.Text.Json.Serialization;
using Server.Core.Auth;
using Shared;

namespace Server.Api.Modules.Auth;

public sealed record AuthUserResponse(
    Guid Id,
    string Username,
    [property: JsonConverter(typeof(JsonStringEnumConverter<UserRole>))] UserRole Role,
    bool IsActive,
    bool TwoFactorEnabled,
    bool RequiresTwoFactorSetup,
    DateTimeOffset CreatedAt)
{
    public static AuthUserResponse FromEntity(User user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return new AuthUserResponse(
            Id: user.Id,
            Username: user.Username,
            Role: user.Role,
            IsActive: user.IsActive,
            TwoFactorEnabled: user.TwoFactorEnabled,
            RequiresTwoFactorSetup: user.Role == UserRole.Owner && !user.TwoFactorEnabled,
            CreatedAt: user.CreatedAt);
    }
}

public sealed record SetupStatusResponse(bool SetupRequired);

public sealed record SetupOwnerRequest(string Username, string Password);

public sealed record LoginRequest(string Username, string Password, string? TotpCode = null);

public sealed record LoginResponse(
    bool Authenticated,
    bool RequiresTwoFactor,
    bool RequiresTwoFactorSetup,
    AuthUserResponse? User);

public sealed record TwoFactorSetupResponse(
    string ManualSecret,
    string OtpAuthUri,
    string Issuer,
    string AccountName);

public sealed record TwoFactorVerifyRequest(string Code);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
