using FluentValidation;

namespace Auth.Api.Features.EmailVerification;

/// <summary>
/// The token must be exactly 43 characters of <c>[A-Za-z0-9_-]</c> (32 random bytes as base64url). The messages never repeat the value.
/// A well-formed token that is not known is answered by the handler with the same <c>400</c> problem as a tampered link.
/// </summary>
internal sealed class ConfirmEmailVerificationRequestValidator : AbstractValidator<ConfirmEmailVerificationRequest>
{
    public const int TokenLength = 43;

    public ConfirmEmailVerificationRequestValidator()
    {
        RuleFor(request => request.Token)
            .Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Token is required.")
            .Must(IsWellFormed).WithMessage("Token must be exactly 43 characters from A-Z, a-z, 0-9, '-' and '_'.");
    }

    private static bool IsWellFormed(string? token) =>
        token is { Length: TokenLength } && token.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');
}
