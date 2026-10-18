using FluentValidation;
using Main.Domain;
using Main.Domain.Moderation;

namespace Main.Application.Moderation;

/// <summary>A moderator's action on a listing: remove, restore or dismiss the reports.</summary>
/// <param name="ActorId">The token <c>sub</c> of the moderator.</param>
/// <param name="ActorEmail">The token <c>email</c> claim, kept as a snapshot in the audit entry. Personal data: never logged.</param>
/// <param name="ListingId">The listing from the route.</param>
/// <param name="Reason">The reason, 1 to 500 characters. User text: never logged.</param>
public sealed record ModerationCommand(Guid ActorId, string ActorEmail, Guid ListingId, string? Reason)
{
    public override string ToString() => "[redacted]";
}

/// <summary>Validates the reason of a <see cref="ModerationCommand"/>: required, at most 500 characters after trimming (US-7/S4).</summary>
public sealed class ModerationReasonValidator : AbstractValidator<ModerationCommand>
{
    public ModerationReasonValidator()
    {
        RuleFor(command => command.Reason)
            .Must(reason => !string.IsNullOrWhiteSpace(reason))
            .OverridePropertyName("reason")
            .WithMessage(DomainErrorCodes.ReasonRequired);
        RuleFor(command => command.Reason)
            .Must(reason => reason is null || reason.Trim().Length <= ModerationReason.MaxLength)
            .OverridePropertyName("reason")
            .WithMessage(DomainErrorCodes.ReasonTooLong);
        RuleFor(command => command.Reason)
            .Must(reason => reason is null || !FreeText.HasUnsafeCharacters(reason, allowLineBreaks: false))
            .OverridePropertyName("reason")
            .WithMessage(DomainErrorCodes.ReasonInvalid);
    }
}
