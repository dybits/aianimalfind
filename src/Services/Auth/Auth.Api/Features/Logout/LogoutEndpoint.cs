using System.Security.Claims;
using Auth.Api.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace Auth.Api.Features.Logout;

internal static class LogoutEndpoint
{
    public const string Route = "/logout";
    public const string Name = "Logout";

    private const string Description =
        "Revokes the session of the given refresh token. Requires a valid access token; a refresh token that belongs to " +
        "another user is ignored. Always returns 204 for an authenticated caller, also for unknown or empty tokens. The " +
        "access token stays valid until it expires (at most 15 minutes). Limited to 30 requests per minute per client IP (429).";

    public static RouteGroupBuilder MapLogout(this RouteGroupBuilder group)
    {
        group.MapPost(Route, (LogoutRequest? request, ClaimsPrincipal user, [FromServices] LogoutHandler handler, CancellationToken cancellationToken) =>
                handler.HandleAsync(request, user, cancellationToken))
            .WithName(Name)
            .WithSummary("Log out (revoke a refresh token)")
            .WithDescription(Description)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .RequireAuthorization(AuthPolicies.Authenticated)
            .RequireRateLimiting(RateLimitPolicies.Refresh);

        return group;
    }
}
