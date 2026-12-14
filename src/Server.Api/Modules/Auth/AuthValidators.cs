using System.Text.RegularExpressions;
using FluentValidation;

namespace Server.Api.Modules.Auth;

internal static partial class AuthValidationRules
{
    [GeneratedRegex("^[a-zA-Z0-9._-]+$", RegexOptions.CultureInvariant)]
    internal static partial Regex UsernameRegex();

    [GeneratedRegex("^\\d{6}$", RegexOptions.CultureInvariant)]
    internal static partial Regex SixDigitCodeRegex();

    internal static string NormalizeUsername(string username) =>
        username.Trim().ToLowerInvariant();
}

public sealed class SetupOwnerRequestValidator : AbstractValidator<SetupOwnerRequest>
{
    public SetupOwnerRequestValidator()
    {
        RuleFor(x => x.Username)
            .NotEmpty()
            .Must(u => u is not null && u.Trim().Length is >= 3 and <= 64)
            .WithMessage("Username must be between 3 and 64 characters.")
            .Must(u => u is not null && AuthValidationRules.UsernameRegex().IsMatch(u.Trim()))
            .WithMessage("Username may only contain letters, digits, dots, underscores, and hyphens.");

        RuleFor(x => x.Password)
            .NotEmpty()
            .MinimumLength(8)
            .MaximumLength(128);
    }
}

public sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Username)
            .NotEmpty()
            .MaximumLength(64);

        RuleFor(x => x.Password)
            .NotEmpty()
            .MaximumLength(128);

        RuleFor(x => x.TotpCode)
            .MaximumLength(16)
            .When(x => x.TotpCode is not null);
    }
}

public sealed class TwoFactorVerifyRequestValidator : AbstractValidator<TwoFactorVerifyRequest>
{
    public TwoFactorVerifyRequestValidator()
    {
        RuleFor(x => x.Code)
            .NotEmpty()
            .Must(c => c is not null && AuthValidationRules.SixDigitCodeRegex().IsMatch(c.Trim().Replace(" ", string.Empty, StringComparison.Ordinal)))
            .WithMessage("Verification code must be a 6-digit number.");
    }
}

public sealed class ChangePasswordRequestValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordRequestValidator()
    {
        RuleFor(x => x.CurrentPassword)
            .NotEmpty()
            .MaximumLength(128);

        RuleFor(x => x.NewPassword)
            .NotEmpty()
            .MinimumLength(8)
            .MaximumLength(128)
            .NotEqual(x => x.CurrentPassword)
            .WithMessage("New password must differ from current password.");
    }
}

public sealed class CreateUserRequestValidator : AbstractValidator<CreateUserRequest>
{
    public CreateUserRequestValidator()
    {
        RuleFor(x => x.Username)
            .NotEmpty()
            .Must(u => u is not null && u.Trim().Length is >= 3 and <= 64)
            .WithMessage("Username must be between 3 and 64 characters.")
            .Must(u => u is not null && AuthValidationRules.UsernameRegex().IsMatch(u.Trim()))
            .WithMessage("Username may only contain letters, digits, dots, underscores, and hyphens.");

        RuleFor(x => x.Password)
            .NotEmpty()
            .MinimumLength(8)
            .MaximumLength(128);

        RuleFor(x => x.Role)
            .IsInEnum();
    }
}

public sealed class UpdateUserRequestValidator : AbstractValidator<UpdateUserRequest>
{
    public UpdateUserRequestValidator()
    {
        RuleFor(x => x.Role)
            .IsInEnum()
            .When(x => x.Role.HasValue);

        RuleFor(x => x.NewPassword)
            .MinimumLength(8)
            .MaximumLength(128)
            .When(x => !string.IsNullOrEmpty(x.NewPassword));
    }
}
