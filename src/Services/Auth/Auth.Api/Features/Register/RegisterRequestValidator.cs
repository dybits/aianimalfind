using System.Net;
using System.Net.Mail;
using Auth.Infrastructure.Identity;
using FluentValidation;

namespace Auth.Api.Features.Register;

/// <summary>
/// The registration rules of US-4: a valid email of at most 254 characters, and a password of 10-128 characters with a
/// letter and a digit that is not the email. Field names in the errors are <c>email</c> and <c>password</c>.
/// </summary>
internal sealed class RegisterRequestValidator : AbstractValidator<RegisterRequest>
{
    public RegisterRequestValidator()
    {
        RuleFor(request => request.Email)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Email is required.")
            .Must(email => EmailNormalizer.Normalize(email).Length <= EmailNormalizer.MaxLength)
                .WithMessage("Email must be at most 254 characters.")
            .Must(email => IsValidAddress(EmailNormalizer.Normalize(email)))
                .WithMessage("Email must be a valid email address.");

        RuleFor(request => request.Password)
            .NotEmpty().WithMessage("Password is required.");

        When(request => !string.IsNullOrEmpty(request.Password), () =>
        {
            RuleFor(request => request.Password!)
                .Must(password => password.Length >= PasswordRules.MinLength).WithMessage(PasswordRules.TooShortMessage)
                .Must(password => password.Length <= PasswordRules.MaxLength).WithMessage(PasswordRules.TooLongMessage)
                .Must(PasswordRules.HasLetter).WithMessage(PasswordRules.RequiresLetterMessage)
                .Must(PasswordRules.HasDigit).WithMessage(PasswordRules.RequiresDigitMessage)
                .Must((request, password) => !PasswordRules.IsSameAsEmail(password, request.Email))
                    .WithMessage(PasswordRules.SameAsEmailMessage);
        });
    }

    /// <summary>
    /// A single address without a display name: exactly one <c>@</c>, a local part, a dotted domain that is not an IP
    /// literal, and no invisible, control or bidirectional characters (the address is checked in its NFKC form). Quoted local
    /// parts and comments are not accepted.
    /// </summary>
    internal static bool IsValidAddress(string address)
    {
        var at = address.IndexOf('@', StringComparison.Ordinal);
        if (at < 1 || at != address.LastIndexOf('@') || at == address.Length - 1)
        {
            return false;
        }

        var domain = address[(at + 1)..];
        if (!domain.Contains('.', StringComparison.Ordinal) || domain.StartsWith('.') || domain.EndsWith('.') || domain.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        // Invisible, bidirectional, control and separator characters make look-alike addresses; IP-literal domains
        // (a@[127.0.0.1], a@127.0.0.1) are not mailboxes a person registers with.
        if (EmailNormalizer.ContainsInvisibleOrControlCharacters(address)
            || domain.StartsWith('[') || domain.EndsWith(']')
            || IPAddress.TryParse(domain, out _))
        {
            return false;
        }

        return MailAddress.TryCreate(address, out var parsed) && string.Equals(parsed.Address, address, StringComparison.Ordinal);
    }
}
