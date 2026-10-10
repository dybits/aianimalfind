using System.Security.Claims;
using Auth.Infrastructure.Audit;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Auth.Api.Features.Users;

/// <summary>Revokes Moderator or Admin from an account (US-6). The last Admin can never be removed; <c>User</c> is not a revocable role.</summary>
internal sealed class RevokeRoleHandler(RoleChangeProcessor processor)
{
    public Task<Results<Ok<UserRolesResponse>, ValidationProblem, ProblemHttpResult>> HandleAsync(
        ClaimsPrincipal caller,
        Guid userId,
        string? role,
        CancellationToken cancellationToken) =>
        processor.ExecuteAsync(RoleOperation.Revoke, caller, userId, role, cancellationToken);
}
