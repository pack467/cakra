using FluentValidation;
using Server.Core.Devices;

namespace Server.Api.Modules.Devices;

public sealed class CreatePairingTokenRequestValidator : AbstractValidator<CreatePairingTokenRequest>
{
    public CreatePairingTokenRequestValidator()
    {
        RuleFor(x => x.MaxUses)
            .InclusiveBetween(1, 500);

        RuleFor(x => x.ExpiresInHours)
            .InclusiveBetween(1, 168);

        RuleFor(x => x.Label)
            .MaximumLength(100)
            .When(x => x.Label is not null);
    }
}

public sealed class PairDeviceRequestValidator : AbstractValidator<PairDeviceRequest>
{
    public PairDeviceRequestValidator()
    {
        RuleFor(x => x.Token)
            .NotEmpty()
            .Must(PairingCodeGenerator.IsValidFormat)
            .WithMessage("Pairing token format is invalid.");

        RuleFor(x => x.Mac)
            .NotEmpty()
            .Must(mac => MacAddressNormalizer.TryNormalize(mac, out _))
            .WithMessage("MAC address format is invalid.");

        RuleFor(x => x.Hostname)
            .NotEmpty()
            .MaximumLength(100);

        RuleFor(x => x.ClientVersion)
            .NotEmpty()
            .MaximumLength(32);

        RuleFor(x => x.MachineFingerprint)
            .NotEmpty()
            .MaximumLength(128);
    }
}

public sealed class CreateDeviceGroupRequestValidator : AbstractValidator<CreateDeviceGroupRequest>
{
    public CreateDeviceGroupRequestValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty()
            .Must(name => !string.IsNullOrWhiteSpace(name) && name.Trim().Length <= 100)
            .WithMessage("Group name must be between 1 and 100 characters.");

        RuleFor(x => x.PcClass)
            .IsInEnum();
    }
}

public sealed class UpdateDeviceGroupRequestValidator : AbstractValidator<UpdateDeviceGroupRequest>
{
    public UpdateDeviceGroupRequestValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty()
            .Must(name => !string.IsNullOrWhiteSpace(name) && name.Trim().Length <= 100)
            .WithMessage("Group name must be between 1 and 100 characters.");

        RuleFor(x => x.PcClass)
            .IsInEnum();
    }
}

public sealed class UpdateDeviceRequestValidator : AbstractValidator<UpdateDeviceRequest>
{
    public UpdateDeviceRequestValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty()
            .Must(name => !string.IsNullOrWhiteSpace(name) && name.Trim().Length <= 100)
            .WithMessage("Device name must be between 1 and 100 characters.");
    }
}

public sealed class DeviceCommandRequestValidator : AbstractValidator<DeviceCommandRequest>
{
    public DeviceCommandRequestValidator()
    {
        RuleFor(x => x.CommandId)
            .Must(id => !id.HasValue || id.Value != Guid.Empty)
            .WithMessage("CommandId cannot be an empty GUID.");
    }
}

public sealed class DeviceMessageCommandRequestValidator : AbstractValidator<DeviceMessageCommandRequest>
{
    public DeviceMessageCommandRequestValidator()
    {
        RuleFor(x => x.Text)
            .NotEmpty()
            .Must(text => !string.IsNullOrWhiteSpace(text) && text.Trim().Length <= 500)
            .WithMessage("Message text must be between 1 and 500 characters.");

        RuleFor(x => x.CommandId)
            .Must(id => !id.HasValue || id.Value != Guid.Empty)
            .WithMessage("CommandId cannot be an empty GUID.");
    }
}

public sealed class DevicePowerCommandRequestValidator : AbstractValidator<DevicePowerCommandRequest>
{
    public DevicePowerCommandRequestValidator()
    {
        RuleFor(x => x.DelaySeconds)
            .InclusiveBetween(PowerCommandPolicy.MinDelaySeconds, PowerCommandPolicy.MaxDelaySeconds);

        RuleFor(x => x.CommandId)
            .Must(id => !id.HasValue || id.Value != Guid.Empty)
            .WithMessage("CommandId cannot be an empty GUID.");
    }
}
