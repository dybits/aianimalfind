using System.Diagnostics;
using System.Security.Claims;
using Auth.Api.Hosting;
using Auth.Infrastructure.Audit;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Roles;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Auth.Api.Features.Users;

/// <summary>
/// The shared part of granting and revoking a role: validate the role name, call the role management service, audit the result
/// after the commit and map it to the response. The caller is the <c>sub</c> of the validated access token and nothing else: no
/// parameter or body member can name another actor. The role name is checked here, not in a validator, so that a refusal is
/// audited (1503 <c>InvalidRole</c>, without the text that was sent).
/// </summary>
internal sealed class RoleChangeProcessor(IRoleManagementService roles, AuthAudit audit)
{
    public async Task<Results<Ok<UserRolesResponse>, ValidationProblem, ProblemHttpResult>> ExecuteAsync(
        RoleOperation operation,
        ClaimsPrincipal caller,
        Guid targetId,
        string? role,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        cancellationToken.ThrowIfCancellationRequested();

        // The policy has already established an authenticated Admin; a subject that is not a GUID cannot be an account.
        if (!Guid.TryParse(caller.FindFirst("sub")?.Value, out var actorId))
        {
            audit.RoleManagementDenied(operation, actorId: null, targetId, role: null);
            return Problems.Forbidden();
        }

        if (!RoleNames.IsGrantable(role))
        {
            audit.RoleChangeRefused(operation, RoleRefusalReason.InvalidRole, actorId, targetId, targetEmail: null, role: null);
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["role"] = [Problems.InvalidRoleMessage] });
        }

        var result = operation == RoleOperation.Grant
            ? await roles.GrantAsync(actorId, targetId, role!, cancellationToken)
            : await roles.RevokeAsync(actorId, targetId, role!, cancellationToken);

        return Map(operation, actorId, targetId, role!, result);
    }

    private Results<Ok<UserRolesResponse>, ValidationProblem, ProblemHttpResult> Map(
        RoleOperation operation,
        Guid actorId,
        Guid targetId,
        string role,
        RoleChangeResult result)
    {
        switch (result.Outcome)
        {
            case RoleChangeOutcome.Applied:
                if (operation == RoleOperation.Grant)
                {
                    audit.RoleGranted(actorId, targetId, result.TargetEmail, role);
                }
                else
                {
                    audit.RoleRevoked(actorId, targetId, result.TargetEmail, role, result.SessionsRevoked);
                }

                return Ok(targetId, result);

            case RoleChangeOutcome.NoOp:
                audit.RoleChangeNoOp(operation);
                return Ok(targetId, result);

            case RoleChangeOutcome.Forbidden:
                audit.RoleManagementDenied(operation, actorId, targetId, role);
                return Problems.Forbidden();

            case RoleChangeOutcome.NotFound:
                return Problems.UserNotFound();

            case RoleChangeOutcome.LastAdmin:
                audit.RoleChangeRefused(operation, RoleRefusalReason.LastAdmin, actorId, targetId, result.TargetEmail, role);
                return Problems.LastAdmin();

            case RoleChangeOutcome.NotEligible:
                audit.RoleChangeRefused(operation, RoleRefusalReason.NotEligible, actorId, targetId, result.TargetEmail, role, result.Eligibility);
                return Problems.RoleNotEligible();

            case RoleChangeOutcome.LockTimeout:
                audit.RoleLockTimeout(operation);
                audit.RoleChangeRefused(operation, RoleRefusalReason.LockTimeout, actorId, targetId, targetEmail: null, role);
                return Problems.RoleChangeInProgress();

            default:
                throw new UnreachableException();
        }
    }

    private static Ok<UserRolesResponse> Ok(Guid targetId, RoleChangeResult result) =>
        TypedResults.Ok(new UserRolesResponse(targetId, RoleNames.InCanonicalOrder(result.Roles)));
}
