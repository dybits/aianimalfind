using System.Security.Claims;
using Auth.Api.Hosting;
using Auth.Infrastructure.Audit;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Auth.Api.Features.Users;

internal static class ListUsersEndpoint
{
    public const string Route = UsersEndpoints.UsersRoute;
    public const string Name = "ListUsers";

    private const string Description =
        "Admin only. Looks users up by email prefix (3 to 254 characters, case-insensitive, matched from the start of the address) " +
        "and/or by role, and returns one page (default 20, at most 50) ordered by email, with id, email, roles, " +
        "staffEligibility (Eligible: the email is proven - verified with our link, by an operator, or by a Google sign-in from Gmail or the account's own Workspace domain, so Moderator or Admin can be granted; EmailNotVerified; GoogleEmailNotAuthoritative: created with Google from an address Google does not vouch for), " +
        "the sign-in methods (password, google) and the creation date. With no filter all users are listed, paged. The response never " +
        "contains a password hash, security stamp, lockout data or token. Every lookup is audited (who, which kind of filter, how many " +
        "results; never the term or the list). The caller's current roles are read from the database, so a demoted Admin gets 403 at once. " +
        "Rate limited per caller (RateLimiting:RoleManagement, 30 requests per minute by default; 429 with Retry-After). " +
        "The response is sent with Cache-Control: no-store.";

    public static RouteGroupBuilder MapListUsers(this RouteGroupBuilder group)
    {
        group.MapGet(Route, (ClaimsPrincipal caller, [AsParameters] ListUsersRequest request, [FromServices] ListUsersHandler handler, CancellationToken cancellationToken) =>
                handler.HandleAsync(caller, request, cancellationToken))
            .WithName(Name)
            .WithSummary("Find users")
            .WithDescription(Description)
            .Produces<UserPageResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithMetadata(new RoleManagementAuditMetadata(RoleOperation.Lookup))
            .WithBodyValidation<RouteHandlerBuilder, ListUsersRequest>();

        return group;
    }
}
