using System.Security.Claims;
using Auth.Infrastructure.Audit;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Auth.Api.Features.Users;

/// <summary>Grants Moderator or Admin to an account (US-5). The route and the caller's token decide who acts on whom; the body only names the role.</summary>
internal sealed class GrantRoleHandler(RoleChangeProcessor processor)
{
    public Task<Results<Ok<UserRolesResponse>, ValidationProblem, ProblemHttpResult>> HandleAsync(
        ClaimsPrincipal caller,
        Guid userId,
        GrantRoleRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return processor.ExecuteAsync(RoleOperation.Grant, caller, userId, request.Role, cancellationToken);
    }
}
