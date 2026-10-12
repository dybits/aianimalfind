namespace AIAnimalFind.Web.Auth;

/// <summary>
/// The calls Web makes to the Auth API, one method per Auth operation (design section 3.3). Each returns a typed
/// <see cref="AuthResult{T}"/>; no exception text, body or token leaves the implementation, and nothing is retried.
/// </summary>
internal interface IAuthApiClient
{
    /// <summary><c>POST /api/auth/register</c>: success is 201.</summary>
    Task<AuthResult<AuthUnit>> RegisterAsync(string email, string password, CancellationToken cancellationToken);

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
}
