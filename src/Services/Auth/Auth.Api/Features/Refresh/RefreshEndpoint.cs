using Auth.Api.Features.Login;
using Auth.Api.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace Auth.Api.Features.Refresh;

internal static class RefreshEndpoint
{
    public const string Route = "/refresh";
    public const string Name = "Refresh";

    private const string Description =
        "Exchanges a valid refresh token for a new access token and a new refresh token; the old refresh token stops " +
        "working (rotation, single use). The session ends 14 days after login whatever the activity. Presenting a token that " +
        "was already exchanged is treated as theft: the whole session is revoked and the call returns 401. Unknown, empty, " +
        "expired or revoked tokens also return 401. Call this endpoint one request at a time. Limited to 30 requests per " +
        "minute per client IP (429). The response is sent with Cache-Control: no-store.";

    public static RouteGroupBuilder MapRefresh(this RouteGroupBuilder group)
    {
        // AllowAnonymous: there is no access token to present (it may have expired); the refresh token in the body is the credential.
        group.MapPost(Route, (RefreshRequest? request, [FromServices] RefreshHandler handler, CancellationToken cancellationToken) =>
                handler.HandleAsync(request, cancellationToken))
            .WithName(Name)
            .WithSummary("Exchange a refresh token for new tokens")
            .WithDescription(Description)
            .Produces<TokenResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Refresh)
            .WithNoStore();

        return group;
    }
}
