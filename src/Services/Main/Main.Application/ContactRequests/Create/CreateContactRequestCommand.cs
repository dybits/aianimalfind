using FluentValidation;
using Main.Domain;
using Microsoft.Extensions.Options;

namespace Main.Application.ContactRequests.Create;

/// <summary><c>POST /api/contact-requests</c> (US-1): ask the author of a listing to exchange e-mail addresses.</summary>
/// <param name="UserId">The token <c>sub</c>: the requester.</param>
/// <param name="Email">The token <c>email</c>: the requester's account address, taken over into the author snapshot (A2). Personal data: never logged.</param>
/// <param name="ListingId">The listing whose author is asked.</param>
/// <param name="AttachedListingIds">One to three of the requester's own Active listings the author will see (BR-14).</param>
/// <param name="Consent">The requester agreed to share their address if the author accepts; must be <see langword="true"/>.</param>
/// <param name="ConsentVersion">The version of the consent text the requester saw.</param>
public sealed record CreateContactRequestCommand(
    Guid UserId,
    string Email,
    Guid ListingId,
    IReadOnlyList<Guid>? AttachedListingIds,
    bool Consent,
    int ConsentVersion)
{
    /// <summary>Hides the address from any accidental log or dump.</summary>
    public override string ToString() => "[redacted]";
}

/// <summary>
/// Validates <see cref="CreateContactRequestCommand"/>: consent given, the consent version known, one to the configured maximum of
/// distinct attached listings. The message of a failure is its stable code (400 <c>errors</c>).
/// </summary>
public sealed class CreateContactRequestValidator : AbstractValidator<CreateContactRequestCommand>
{
    public CreateContactRequestValidator(IOptions<ContactRequestsOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var limits = options.Value;

        RuleFor(command => command.ListingId)
            .NotEqual(Guid.Empty)
            .OverridePropertyName("listingId")
            .WithMessage("listingId.invalid");

        RuleFor(command => command.Consent)
            .Equal(true)
            .OverridePropertyName("consent")
            .WithMessage(DomainErrorCodes.ConsentRequired);

        RuleFor(command => command.ConsentVersion)
            .Equal(limits.ConsentVersion)
            .OverridePropertyName("consentVersion")
            .WithMessage(DomainErrorCodes.ConsentVersionUnknown);

        RuleFor(command => command.AttachedListingIds).Custom((ids, context) =>
        {
            if (ids is null || ids.Count == 0 || ids.Any(id => id == Guid.Empty))
            {
                context.AddFailure("attachments", DomainErrorCodes.AttachmentsRequired);
            }
            else if (ids.Count > limits.MaxAttachments)
            {
                context.AddFailure("attachments", DomainErrorCodes.AttachmentsTooMany);
            }
            else if (ids.Distinct().Count() != ids.Count)
            {
                context.AddFailure("attachments", DomainErrorCodes.AttachmentsDuplicate);
            }
        });
    }
}
