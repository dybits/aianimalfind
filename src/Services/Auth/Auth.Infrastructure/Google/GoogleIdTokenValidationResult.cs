namespace Auth.Infrastructure.Google;

/// <summary>What the validator decided about a Google ID token.</summary>
public enum GoogleIdTokenOutcome
{
    /// <summary>Every check passed.</summary>
    Valid,

    /// <summary>The proof is not acceptable (see <see cref="GoogleIdTokenValidationResult.Reason"/>).</summary>
    Invalid,

    /// <summary>The proof is genuine but Google did not verify the email address. Only told for an otherwise valid token.</summary>
    EmailNotVerified,

    /// <summary>Google's signing keys cannot be obtained and none are cached: nothing can be verified.</summary>
    Unavailable,
}

/// <summary>
/// The outcome of validating a Google ID token. It carries only what the sign-in needs: never the token, the nonce
/// verifier, the profile claims or any exception text (those can contain claims).
/// </summary>
public sealed record GoogleIdTokenValidationResult
{
    private GoogleIdTokenValidationResult(GoogleIdTokenOutcome outcome)
    {
        Outcome = outcome;
    }

    /// <summary>The decision.</summary>
    public GoogleIdTokenOutcome Outcome { get; }

    /// <summary>The reason category (only for <see cref="GoogleIdTokenOutcome.Invalid"/> and <see cref="GoogleIdTokenOutcome.EmailNotVerified"/>).</summary>
    public GoogleRejectionReason? Reason { get; private init; }

    /// <summary>The stable Google account id (<c>sub</c>) (only when valid or when the email is not verified).</summary>
    public string? Subject { get; private init; }

    /// <summary>The email, normalised like every account email (only when valid or when the email is not verified).</summary>
    public string? Email { get; private init; }

    /// <summary>
    /// True when Google is the authority for this email: a <c>@gmail.com</c> / <c>@googlemail.com</c> address, or a Google
    /// Workspace address whose <c>hd</c> claim equals the domain (DQ1). Only these may be linked to a password account or
    /// bootstrap an Admin.
    /// </summary>
    public bool EmailAuthoritative { get; private init; }

    /// <summary>SHA-256 of the nonce verifier (32 bytes): the key of the replay ledger (only when valid).</summary>
    public byte[]? NonceHash { get; private init; }

    /// <summary>Until when the redemption row must be kept (only when valid).</summary>
    public DateTimeOffset RedeemUntil { get; private init; }

    /// <summary>True when <see cref="Outcome"/> is <see cref="GoogleIdTokenOutcome.Valid"/>.</summary>
    public bool IsValid => Outcome == GoogleIdTokenOutcome.Valid;

    /// <summary>A valid proof.</summary>
    public static GoogleIdTokenValidationResult Valid(string subject, string email, bool emailAuthoritative, byte[] nonceHash, DateTimeOffset redeemUntil) =>
        new(GoogleIdTokenOutcome.Valid)
        {
            Subject = subject,
            Email = email,
            EmailAuthoritative = emailAuthoritative,
            NonceHash = nonceHash,
            RedeemUntil = redeemUntil,
        };

    /// <summary>An unacceptable proof.</summary>
    public static GoogleIdTokenValidationResult Invalid(GoogleRejectionReason reason) =>
        new(GoogleIdTokenOutcome.Invalid) { Reason = reason };

    /// <summary>A genuine proof for an email Google did not verify.</summary>
    public static GoogleIdTokenValidationResult EmailNotVerified(string subject, string email) =>
        new(GoogleIdTokenOutcome.EmailNotVerified)
        {
            Reason = GoogleRejectionReason.UnverifiedEmail,
            Subject = subject,
            Email = email,
        };

    /// <summary>Google's keys are unavailable.</summary>
    public static GoogleIdTokenValidationResult Unavailable() => new(GoogleIdTokenOutcome.Unavailable);
}
