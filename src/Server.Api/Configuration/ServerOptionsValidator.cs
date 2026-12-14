using FluentValidation;
using Microsoft.Extensions.Options;

namespace Server.Api.Configuration;

public sealed class ServerOptionsValidator : AbstractValidator<ServerOptions>, IValidateOptions<ServerOptions>
{
    public ServerOptionsValidator()
    {
        RuleFor(x => x.CafeName)
            .NotEmpty()
            .MaximumLength(120);

        RuleFor(x => x.HttpsPort)
            .InclusiveBetween(1, 65535);

        RuleFor(x => x.HttpPort)
            .InclusiveBetween(1, 65535)
            .NotEqual(x => x.HttpsPort)
            .WithMessage("HttpPort must be different from HttpsPort.");

        RuleFor(x => x.OfflinePolicy)
            .IsInEnum();

        RuleFor(x => x.RecoveryWindowMinutes)
            .InclusiveBetween(1, 60);

        RuleFor(x => x.OfflineGraceMinutes)
            .InclusiveBetween(0, 1440);

        RuleFor(x => x.LoginRateLimitPermitLimit)
            .InclusiveBetween(1, 1000);

        RuleFor(x => x.LoginRateLimitWindowSeconds)
            .InclusiveBetween(1, 3600);

        RuleFor(x => x.PairRateLimitPermitLimit)
            .InclusiveBetween(1, 1000);

        RuleFor(x => x.PairRateLimitWindowSeconds)
            .InclusiveBetween(1, 3600);
    }

    ValidateOptionsResult IValidateOptions<ServerOptions>.Validate(string? name, ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var result = Validate(options);
        return result.IsValid
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(result.Errors.Select(e => e.ErrorMessage));
    }
}
