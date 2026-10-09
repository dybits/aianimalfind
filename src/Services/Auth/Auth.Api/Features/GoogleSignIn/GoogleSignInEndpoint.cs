using Auth.Api.Features.Login;
using Auth.Api.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace Auth.Api.Features.GoogleSignIn;

internal static class GoogleSignInEndpoint
{
    public const string Route = "/google";
    public const string Name = "GoogleSignIn";

    private const string Description =
        "Signs in with a Google ID token and returns the same token pair as the password login. The client uses Google " +
        "Identity Services with a nonce that is the base64url SHA-256 hash of a random secret (the nonce verifier) and posts " +
        "{ idToken, nonceVerifier } here. The token is checked offline (RS256 signature against Google's published keys, issuer, " +
        "audience, expiry, not older than Authentication:Google:MaxTokenAge (5 minutes by default), a verified email, the nonce) and can be used once. A first-time Google user gets " +
        "an account with the role User and no password. A Google email that matches a password account links the Google identity " +
        "to it (Gmail addresses and Google Workspace domains only): the password is removed and every refresh session of the " +
        "account is revoked. Any invalid proof is 401 'Google sign-in failed.'; an unverified email is 401 'Your Google email " +
        "address is not verified.'; a different Google identity on the same email, or an email that may not be linked " +
        "automatically, is 409. 503 with Retry-After means Google's keys cannot be reached; password login keeps working. " +
        "Rate limited per client IP (RateLimiting:Google, 20 requests per minute by default; 429 with Retry-After). The response is sent with Cache-Control: no-store.";

    public static RouteGroupBuilder MapGoogleSignIn(this RouteGroupBuilder group)
    {
        // AllowAnonymous (BR-3): the Google ID token is the credential, like the password of the login. Rate limited per IP.
        group.MapPost(Route, (GoogleSignInRequest request, [FromServices] GoogleSignInHandler handler, CancellationToken cancellationToken) =>
                handler.HandleAsync(request, cancellationToken))
            .WithName(Name)
            .WithSummary("Sign in with Google")
            .WithDescription(Description)
            .Produces<TokenResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Google)
            .WithNoStore()
            .WithBodyValidation<RouteHandlerBuilder, GoogleSignInRequest>();

        return group;
    }
}
