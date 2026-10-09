using System.Text.RegularExpressions;
using Auth.Infrastructure.Google;
using FluentValidation;

namespace Auth.Api.Features.GoogleSignIn;

/// <summary>
/// Request rules of the Google sign-in: both fields are required, the token is at most 4096 characters and the nonce
/// verifier is exactly 43 base64url characters (32 random bytes). A message never repeats a value, so a <c>400</c> cannot
/// echo a token.
/// </summary>
internal sealed partial class GoogleSignInRequestValidator : AbstractValidator<GoogleSignInRequest>
{
    /// <summary>The length of a base64url encoded 32-byte verifier.</summary>
    internal const int NonceVerifierLength = 43;

    [GeneratedRegex(@"^[A-Za-z0-9_-]{43}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex NonceVerifierPattern();

    public GoogleSignInRequestValidator()
    {
        RuleFor(request => request.IdToken)
            .NotEmpty().WithMessage("IdToken is required.")
            .MaximumLength(GoogleIdTokenValidator.MaxTokenLength).WithMessage("IdToken must be at most 4096 characters.");

        RuleFor(request => request.NonceVerifier)
            .NotEmpty().WithMessage("NonceVerifier is required.")
            .Must(verifier => verifier is null || verifier.Length == 0 || NonceVerifierPattern().IsMatch(verifier))
            .WithMessage("NonceVerifier must be exactly 43 base64url characters (32 random bytes).");
    }
}
