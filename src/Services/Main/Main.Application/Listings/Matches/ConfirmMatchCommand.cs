using FluentValidation;
using Main.Application.ContactRequests;
using Main.Domain;
using Microsoft.Extensions.Options;

namespace Main.Application.Listings.Matches;

/// <summary><c>POST /api/listings/{id}/matches/{counterpartId}/confirmation</c> (FEAT-029): "this is my pet" / "this is the pet I found" - ask the author of the matched listing to exchange e-mail addresses.</summary>
/// <param name="UserId">The token <c>sub</c>: the author of <paramref name="ListingId"/>.</param>
/// <param name="Email">The token <c>email</c>: the caller's account address, taken over into the author snapshot. Personal data: never logged.</param>
/// <param name="ListingId">The caller's own listing.</param>
/// <param name="CounterpartListingId">The matched listing whose author is asked.</param>
/// <param name="Consent">The caller agreed to share their address if the other author accepts; must be <see langword="true"/>.</param>
/// <param name="ConsentVersion">The version of the match consent text the caller saw.</param>
public sealed record ConfirmMatchCommand(
    Guid UserId,
    string Email,
    Guid ListingId,
    Guid CounterpartListingId,
    bool Consent,
    int ConsentVersion)
{
    /// <summary>Hides the address from any accidental log or dump.</summary>
    public override string ToString() => "[redacted]";
}

/// <summary>
/// Validates <see cref="ConfirmMatchCommand"/>: consent given, the match consent version known, two real and different ids. The message of a failure
/// is its stable code (400 <c>errors</c>).
/// </summary>
public sealed class ConfirmMatchValidator : AbstractValidator<ConfirmMatchCommand>
{
    public ConfirmMatchValidator(IOptions<ContactRequestsOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var limits = options.Value;

        RuleFor(command => command.ListingId)
            .NotEqual(Guid.Empty)
            .OverridePropertyName("listingId")
            .WithMessage("listingId.invalid");

        RuleFor(command => command.CounterpartListingId)
            .NotEqual(Guid.Empty)
            .OverridePropertyName("counterpartId")
            .WithMessage("counterpartId.invalid")
            .NotEqual(command => command.ListingId)
            .OverridePropertyName("counterpartId")
            .WithMessage("counterpartId.invalid");

        RuleFor(command => command.Consent)
            .Equal(true)
            .OverridePropertyName("consent")
            .WithMessage(DomainErrorCodes.ConsentRequired);

        RuleFor(command => command.ConsentVersion)
            .Equal(limits.MatchConsentVersion)
            .OverridePropertyName("consentVersion")
            .WithMessage(DomainErrorCodes.ConsentVersionUnknown);
    }
}

/// <summary>How a confirmation ended.</summary>
public enum MatchConfirmationStatus
{
    /// <summary>A request was sent (201).</summary>
    Sent,

    /// <summary>The caller confirmed this pair already and the request is still open or was accepted: nothing was written (200).</summary>
    AlreadyConfirmed,
}

/// <summary>The answer of the confirm endpoint.</summary>
/// <param name="Status">Sent or AlreadyConfirmed.</param>
/// <param name="RequestId">The request that was sent, or the open/accepted one a repeat points at (<see langword="null"/> when there is none to name).</param>
/// <param name="ConfirmedAt">When the caller first confirmed this pair.</param>
/// <param name="ExpiresAt">When the sent request expires; <see langword="null"/> for a repeat.</param>
public sealed record MatchConfirmationResult(MatchConfirmationStatus Status, Guid? RequestId, DateTimeOffset ConfirmedAt, DateTimeOffset? ExpiresAt);
