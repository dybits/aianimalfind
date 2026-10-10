using System.Security.Claims;
using Auth.Api.Hosting;
using Auth.Infrastructure.Audit;
using Microsoft.AspNetCore.Mvc;

namespace Auth.Api.Features.Users;

internal static class RevokeRoleEndpoint
{
    public const string Route = UsersEndpoints.UsersRoute + "/{userId:guid}/roles/{role}";
    public const string Name = "RevokeRole";

    private const string Description =
        "Admin only. Revokes Moderator or Admin from an account; revoking a role the account does not hold is a no-op (200, nothing audited " +
        "as revoked). The last Admin can never be removed, not even by themselves (409 'The last Admin cannot be removed.'), also when two " +
        "Admins act at the same moment. The baseline role User cannot be revoked (400). An applied revoke also changes the account's " +
        "security stamp and revokes all its refresh sessions, so the next sign-in carries only the roles it still holds. The caller's current " +
        "roles are read from the database and checked again under the role lock; a non-Admin gets 403 whether or not the user id exists. " +
        UsersEndpoints.TokenWindowText + " " +
        "Rate limited per caller (RateLimiting:RoleManagement, 30 requests per minute by default; 429 with Retry-After). " +
        "The response is sent with Cache-Control: no-store.";

    public static RouteGroupBuilder MapRevokeRole(this RouteGroupBuilder group)
    {
        group.MapDelete(Route, (ClaimsPrincipal caller, Guid userId, string role, [FromServices] RevokeRoleHandler handler, CancellationToken cancellationToken) =>
                handler.HandleAsync(caller, userId, role, cancellationToken))
            .WithName(Name)
            .WithSummary("Revoke a role")
            .WithDescription(Description)
            .Produces<UserRolesResponse>(StatusCodes.Status200OK)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithMetadata(new RoleManagementAuditMetadata(RoleOperation.Revoke));

        return group;
    }
}
