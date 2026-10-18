using FluentValidation;
using Main.Domain;
using Main.Domain.Listings;
using Main.Domain.Moderation;

namespace Main.Application.Listings;

/// <summary>The contact consent rules shared by creating and editing a listing (US-2).</summary>
internal static class ContactRules
{
    /// <summary>
    /// A phone number is required (and must be valid) only while it is shared; one that is sent without the consent is ignored and never
    /// stored. Sharing the email needs an account email in the token.
    /// </summary>
    public static void Check<T>(ValidationContext<T> context, bool showEmail, string? email, bool showPhone, string? phone)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (showPhone && phone is not null && FreeText.HasUnsafeCharacters(phone, allowLineBreaks: false))
        {
            context.AddFailure("phone", DomainErrorCodes.PhoneUnsafe);
        }
        else if (showPhone && !PhoneNumber.IsValid(phone))
        {
            context.AddFailure("phone", DomainErrorCodes.PhoneInvalid);
        }

        if (showEmail && string.IsNullOrWhiteSpace(email))
        {
            context.AddFailure("showEmail", DomainErrorCodes.ShowEmailNoEmail);
        }
    }
}
