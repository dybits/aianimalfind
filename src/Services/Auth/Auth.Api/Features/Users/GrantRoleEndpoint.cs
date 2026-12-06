using System.Security.Claims;
using Auth.Api.Hosting;
using Auth.Infrastructure.Audit;
using Microsoft.AspNetCore.Mvc;

namespace Auth.Api.Features.Users;

internal static class GrantRoleEndpoint
{
    public const string Route = UsersEndpoints.UsersRoute + "/{userId:guid}/roles";
    public const string Name = "GrantRole";

    private const string Description =
        "Admin only. Grants Moderator or Admin to an account; granting a role the account already holds is a no-op (200, nothing audited " +
        "as granted). Only an account whose email address is proven (verified with our link, confirmed by an operator, or from a Google " +
        "sign-in that Google vouches for) can receive a staff role: otherwise 409. The role User is the baseline and cannot be granted (400). " +
        "The caller's current roles are read from the database and checked again under the role lock, so a demoted Admin gets 403 even with " +
        "an unexpired token; a non-Admin gets 403 whether or not the user id exists. Two role changes never run at the same time; if another " +
        "one holds the lock for more than 5 seconds the answer is 409 (try again). " + UsersEndpoints.TokenWindowText + " " +
        "Rate limited per caller (RateLimiting:RoleManagement, 30 requests per minute by default; 429 with Retry-After). " +
        "The response is sent with Cache-Control: no-store.";

    public static RouteGroupBuilder MapGrantRole(this RouteGroupBuilder group)
    {
        group.MapPost(Route, (ClaimsPrincipal caller, Guid userId, GrantRoleRequest request, [FromServices] GrantRoleHandler handler, CancellationToken cancellationToken) =>
                handler.HandleAsync(caller, userId, request, cancellationToken))
            .WithName(Name)
            .WithSummary("Grant a role")
            .WithDescription(Description)
            .Produces<UserRolesResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithMetadata(new RoleManagementAuditMetadata(RoleOperation.Grant));

        return group;
    }
}
