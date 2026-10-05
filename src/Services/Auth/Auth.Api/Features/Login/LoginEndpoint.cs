using Auth.Api.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace Auth.Api.Features.Login;

internal static class LoginEndpoint
{
    public const string Route = "/login";
    public const string Name = "Login";

    private const string Description =
        "Exchanges email and password for a 15-minute JWT access token and a refresh token (14-day session). The email is " +
        "case-insensitive. A wrong password, an unknown email and a locked account give the identical 401 'Invalid email or " +
        "password.'. Five consecutive failures lock the account for 15 minutes. Limited to 20 requests per minute per client IP (429). " +
        "The response is sent with Cache-Control: no-store.";

    public static RouteGroupBuilder MapLogin(this RouteGroupBuilder group)
    {
        // AllowAnonymous (BR-3): signing in is how a caller obtains a token in the first place.
        group.MapPost(Route, (LoginRequest request, [FromServices] LoginHandler handler, CancellationToken cancellationToken) =>
                handler.HandleAsync(request, cancellationToken))
            .WithName(Name)
            .WithSummary("Log in with email and password")
            .WithDescription(Description)
            .Produces<TokenResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Login)
            .WithNoStore()
            .WithBodyValidation<RouteHandlerBuilder, LoginRequest>();

        return group;
    }
}
