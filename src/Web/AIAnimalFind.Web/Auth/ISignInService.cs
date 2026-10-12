namespace AIAnimalFind.Web.Auth;

/// <summary>Signs a person in by talking to Auth and setting the session cookie (design section 6.1).</summary>
internal interface ISignInService
{
    /// <summary>Checks the input, logs in at Auth, reads the account and sets the session cookie.</summary>
    Task<SignInOutcome> SignInWithPasswordAsync(HttpContext httpContext, string? email, string? password, string? returnUrl, CancellationToken cancellationToken);

    /// <summary>Checks the input, registers at Auth, then signs in with the same values.</summary>
    Task<SignInOutcome> RegisterAndSignInAsync(HttpContext httpContext, string? email, string? password, string? returnUrl, CancellationToken cancellationToken);

    /// <summary>
    /// Signs in with a Google ID token and the nonce verifier of the same attempt (the caller has checked their shape). Neither
    /// value is kept, logged or part of an outcome; no role is ever sent, the roles are what Auth returns.
    /// </summary>
    Task<SignInOutcome> SignInWithGoogleAsync(HttpContext httpContext, string idToken, string nonceVerifier, string? returnUrl, CancellationToken cancellationToken);
}
