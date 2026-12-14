using System.Text.Json.Serialization;
using FluentValidation;
using Server.Core.Sessions;
using Server.Pricing;
using Shared;

namespace Server.Api.Modules.Sessions;

public sealed record StartSessionRequest(
    Guid DeviceId,
    [property: JsonConverter(typeof(JsonStringEnumConverter<SessionType>))] SessionType Type,
    Guid? MemberId = null,
    Money? PrepaidAmount = null,
    int? DurationMinutes = null);

public sealed record ExtendSessionRequest(
    Money? AdditionalAmount = null,
    int? AdditionalMinutes = null);

public sealed record MoveSessionRequest(Guid TargetDeviceId);

public sealed record EndSessionRequest(
    [property: JsonConverter(typeof(JsonStringEnumConverter<SessionEndReason>))] SessionEndReason Reason = SessionEndReason.OperatorClosed);

public sealed record SessionSegmentDto(
    Guid Id,
    int Sequence,
    Guid DeviceId,
    [property: JsonConverter(typeof(JsonStringEnumConverter<PcClass>))] PcClass PcClass,
    Guid? PricingProfileId,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset? EndedAtUtc,
    bool IsBillable,
    [property: JsonConverter(typeof(JsonStringEnumConverter<SessionSegmentKind>))] SessionSegmentKind Kind,
    Money Charged,
    string? Notes);

public sealed record SessionDto(
    Guid Id,
    Guid DeviceId,
    string DeviceName,
    Guid? MemberId,
    string? MemberName,
    [property: JsonConverter(typeof(JsonStringEnumConverter<SessionType>))] SessionType Type,
    [property: JsonConverter(typeof(JsonStringEnumConverter<SessionStatus>))] SessionStatus Status,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset? EndedAtUtc,
    DateTimeOffset LastSeenAtUtc,
    Money PrepaidCredit,
    Money Charged,
    Money EstimatedTotal,
    long? RemainingSeconds,
    Money? WalletBalance,
    [property: JsonConverter(typeof(JsonStringEnumConverter<SessionEndReason>))] SessionEndReason? EndReason,
    [property: JsonConverter(typeof(JsonStringEnumConverter<PostpaidBillingStatus>))] PostpaidBillingStatus PostpaidStatus,
    bool PricingAnomalyFlagged,
    int Version,
    IReadOnlyList<SessionSegmentDto> Segments);

public sealed class SessionNotFoundException : InvalidOperationException
{
    public SessionNotFoundException()
        : base("Session or device was not found.")
    {
    }

    public SessionNotFoundException(string message)
        : base(message)
    {
    }

    public SessionNotFoundException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

public sealed class SessionConflictException : InvalidOperationException
{
    public SessionConflictException()
        : base("Session conflict occurred.")
    {
    }

    public SessionConflictException(string message)
        : base(message)
    {
    }

    public SessionConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

public sealed class SessionRuleException : InvalidOperationException
{
    public SessionRuleException()
        : base("Session business rule violated.")
    {
    }

    public SessionRuleException(string message)
        : base(message)
    {
    }

    public SessionRuleException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

public sealed class StartSessionRequestValidator : AbstractValidator<StartSessionRequest>
{
    private const int MaxDurationMinutes = 60 * 24 * 7; // 7 days upper guard

    public StartSessionRequestValidator()
    {
        RuleFor(x => x.DeviceId).NotEmpty();
        RuleFor(x => x.Type).IsInEnum();

        When(x => x.Type == SessionType.PrepaidGuest, () =>
        {
            RuleFor(x => x)
                .Must(x => x.PrepaidAmount.HasValue || x.DurationMinutes.HasValue)
                .WithMessage("PrepaidGuest session requires either prepaidAmount or durationMinutes.");

            RuleFor(x => x.PrepaidAmount)
                .Must(a => !a.HasValue || a.Value > Money.Zero)
                .WithMessage("prepaidAmount must be greater than Rp 0.");

            RuleFor(x => x.DurationMinutes)
                .Must(m => !m.HasValue || (m.Value > 0 && m.Value <= MaxDurationMinutes))
                .WithMessage($"durationMinutes must be between 1 and {MaxDurationMinutes}.");

            RuleFor(x => x.MemberId)
                .Null()
                .WithMessage("PrepaidGuest session cannot specify memberId.");
        });

        When(x => x.Type == SessionType.PostpaidGuest, () =>
        {
            RuleFor(x => x.MemberId)
                .Null()
                .WithMessage("PostpaidGuest session cannot specify memberId.");
        });

        When(x => x.Type == SessionType.Member, () =>
        {
            RuleFor(x => x.MemberId)
                .NotEmpty()
                .WithMessage("Member session requires memberId.");
        });
    }
}

public sealed class ExtendSessionRequestValidator : AbstractValidator<ExtendSessionRequest>
{
    private const int MaxDurationMinutes = 60 * 24 * 7;

    public ExtendSessionRequestValidator()
    {
        RuleFor(x => x)
            .Must(x => x.AdditionalAmount.HasValue || x.AdditionalMinutes.HasValue)
            .WithMessage("ExtendSession requires either additionalAmount or additionalMinutes.");

        RuleFor(x => x.AdditionalAmount)
            .Must(a => !a.HasValue || a.Value > Money.Zero)
            .WithMessage("additionalAmount must be greater than Rp 0.");

        RuleFor(x => x.AdditionalMinutes)
            .Must(m => !m.HasValue || (m.Value > 0 && m.Value <= MaxDurationMinutes))
            .WithMessage($"additionalMinutes must be between 1 and {MaxDurationMinutes}.");
    }
}

public sealed class MoveSessionRequestValidator : AbstractValidator<MoveSessionRequest>
{
    public MoveSessionRequestValidator()
    {
        RuleFor(x => x.TargetDeviceId).NotEmpty();
    }
}

public sealed class EndSessionRequestValidator : AbstractValidator<EndSessionRequest>
{
    public EndSessionRequestValidator()
    {
        RuleFor(x => x.Reason).IsInEnum();
    }
}
