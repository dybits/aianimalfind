namespace Auth.Infrastructure.Google;

/// <summary>Validates a Google ID token offline against Google's cached signing keys (ADR-0009).</summary>
public interface IGoogleIdTokenValidator
{
    /// <summary>
    /// Checks signature, algorithm, issuer, audience, lifetime, age, the required claims and the nonce, and finally whether
    /// Google verified the email. Never throws for a bad token; the result carries a reason category only.
    /// </summary>
    /// <param name="idToken">The compact JWS the client received from Google. Never log it.</param>
    /// <param name="nonceVerifier">The secret the client hashed into the <c>nonce</c> of its Google request. Never log it.</param>
    /// <param name="cancellationToken">Cancels the key fetch.</param>
    Task<GoogleIdTokenValidationResult> ValidateAsync(string? idToken, string? nonceVerifier, CancellationToken cancellationToken);
}
