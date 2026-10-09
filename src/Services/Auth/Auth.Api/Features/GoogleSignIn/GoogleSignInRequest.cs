namespace Auth.Api.Features.GoogleSignIn;

/// <summary>
/// Google sign-in request: the ID token the client received from Google Identity Services and the secret it hashed into
/// the <c>nonce</c> of that Google request. Any other field is ignored; a client can never name a role.
/// </summary>
/// <param name="IdToken">The Google ID token (a compact JWS of at most 4096 characters). Sent once, in the body only; never put it in a URL.</param>
/// <param name="NonceVerifier">
/// The random secret (32 random bytes, base64url, 43 characters) whose SHA-256 hash, base64url encoded, was the <c>nonce</c> of
/// the Google sign-in. It proves that the caller started this sign-in and makes the token single use.
/// </param>
public sealed record GoogleSignInRequest(string? IdToken, string? NonceVerifier);
