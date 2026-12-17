using System.Security.Claims;
using Auth.Api.Hosting;
using Microsoft.AspNetCore.Mvc;

namespace Auth.Api.Features.CurrentUser;

internal static class MeEndpoint
{
    public const string Route = "/me";
    public const string Name = "GetMe";

    private const string Description =
        "Returns the account of the caller: id, email, roles, registration date and whether the email address is verified (emailVerified), and, for an unverified password account only, the moment after which the account is deleted when the address is still not verified (accountRemovalDueAt, otherwise null). The account is identified by the " +
        "access token only; there is no way to ask for another user. A missing, malformed, expired or wrongly signed token, " +
        "or a token whose account no longer exists, returns 401 with a WWW-Authenticate: Bearer header. " +
        "The response is sent with Cache-Control: no-store.";

    public static RouteGroupBuilder MapMe(this RouteGroupBuilder group)
    {
        group.MapGet(Route, (ClaimsPrincipal user, [FromServices] MeHandler handler, CancellationToken cancellationToken) =>
                handler.HandleAsync(user, cancellationToken))
            .WithName(Name)
            .WithSummary("Get my account")
            .WithDescription(Description)
            .Produces<MeResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .RequireAuthorization(AuthPolicies.Authenticated)
            .WithNoStore();

        return group;
    }
}
