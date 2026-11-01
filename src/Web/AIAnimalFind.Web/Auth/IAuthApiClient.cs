namespace AIAnimalFind.Web.Auth;

/// <summary>
/// The calls Web makes to the Auth API, one method per Auth operation (design section 3.3). Each returns a typed
/// <see cref="AuthResult{T}"/>; no exception text, body or token leaves the implementation, and nothing is retried.
/// </summary>
internal interface IAuthApiClient
{
    /// <summary><c>POST /api/auth/register</c>: success is 201; the answer says whether the verification e-mail was sent (FEAT-013).</summary>
    Task<AuthResult<RegisterResult>> RegisterAsync(string email, string password, CancellationToken cancellationToken);

    /// <summary><c>POST /api/auth/login</c>.</summary>
    Task<AuthResult<AuthTokenPair>> LoginAsync(string email, string password, CancellationToken cancellationToken);

    /// <summary>
    /// <c>POST /api/auth/google</c> with the Google ID token and the nonce verifier of the same attempt. No Bearer token and no
    /// role: the answer is the same token pair as the password login.
    /// </summary>
    Task<AuthResult<AuthTokenPair>> GoogleSignInAsync(string idToken, string nonceVerifier, CancellationToken cancellationToken);

    /// <summary><c>POST /api/auth/refresh</c>: the refresh token is single use.</summary>
    Task<AuthResult<AuthTokenPair>> RefreshAsync(string refreshToken, CancellationToken cancellationToken);

    /// <summary><c>GET /api/auth/me</c> with the access token as Bearer.</summary>
    Task<AuthResult<AuthMe>> MeAsync(string accessToken, CancellationToken cancellationToken);

    /// <summary><c>POST /api/auth/logout</c> with the access token as Bearer: success is 204. Uses <c>AuthApi:LogoutTimeout</c>.</summary>
    Task<AuthResult<AuthUnit>> LogoutAsync(string accessToken, string refreshToken, CancellationToken cancellationToken);

    /// <summary>
    /// <c>POST /api/auth/email-verification/confirm</c> (anonymous): opens a verification link. The <paramref name="token"/> is sent only in the JSON
    /// body, never in a URL or a header, and is never logged.
    /// </summary>
    Task<AuthResult<VerificationConfirmed>> ConfirmEmailAsync(string token, CancellationToken cancellationToken);

    /// <summary><c>POST /api/auth/me/email-verification</c> with the access token as Bearer: asks for a new link (202) or learns the address is verified (200).</summary>
    Task<AuthResult<VerificationRequested>> ResendVerificationAsync(string accessToken, CancellationToken cancellationToken);
}
