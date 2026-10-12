using System.Text.RegularExpressions;

namespace AIAnimalFind.Web.Auth;

/// <summary>
/// The JSON body that the Google button posts to <c>/account/google</c>. Any other member is ignored: the browser can never name
/// a role. It contains the Google ID token and the nonce verifier, so it is never logged and <see cref="ToString"/> is redacted.
/// </summary>
/// <param name="IdToken">The Google ID token (a compact JWS, at most 4096 characters).</param>
/// <param name="NonceVerifier">The verifier of this attempt: exactly 43 base64url characters (32 random bytes).</param>
/// <param name="ReturnUrl">The page the person wanted (at most 2048 characters); only used after <see cref="ReturnUrlPolicy"/> accepts it.</param>
internal sealed partial record GoogleSignInRequest(string? IdToken, string? NonceVerifier, string? ReturnUrl)
{
    /// <summary>The longest ID token accepted (the same limit as Auth).</summary>
    public const int MaxIdTokenLength = 4096;

    /// <summary>The length of a base64url encoded 32-byte verifier.</summary>
    public const int NonceVerifierLength = 43;

    [GeneratedRegex(@"^[A-Za-z0-9_-]{43}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex NonceVerifierPattern();

    /// <summary>True when the three members have the shape Web is willing to forward or use. Auth stays the authority on the token itself.</summary>
    public bool IsWellFormed =>
        !string.IsNullOrEmpty(IdToken)
        && IdToken.Length <= MaxIdTokenLength
        && !string.IsNullOrEmpty(NonceVerifier)
        && NonceVerifierPattern().IsMatch(NonceVerifier)
        && (ReturnUrl is null || ReturnUrl.Length <= ReturnUrlPolicy.MaxLength);

    // Secret: the ID token and the verifier must never reach a log through string formatting.
    public override string ToString() => "[redacted]";
}
