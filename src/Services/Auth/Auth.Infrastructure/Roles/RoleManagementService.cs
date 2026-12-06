using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.Tokens;

namespace Auth.Infrastructure.Roles;

/// <summary>
/// The grant and revoke rules of design section 2.5 / ADR-0010, each call in one transaction (and so inside the connection's retry
/// strategy). The order matters and every step after the lock is a plain read under that lock:
/// <list type="number">
/// <item>take the role lock (timeout: <see cref="RoleChangeOutcome.LockTimeout"/>);</item>
/// <item>the caller still holds Admin in the database, else <see cref="RoleChangeOutcome.Forbidden"/> (closes the gap between the policy check and this write);</item>
/// <item>the target exists, else <see cref="RoleChangeOutcome.NotFound"/>;</item>
/// <item>idempotence: granting a held role or revoking a missing one is a no-op, nothing is written;</item>
/// <item>revoking Admin while only one Admin exists is <see cref="RoleChangeOutcome.LastAdmin"/> (also for the Admin themselves);</item>
/// <item>granting needs a target with a proven email (ADR-0041), else <see cref="RoleChangeOutcome.NotEligible"/>;</item>
/// <item>apply: a grant adds the role only; a revoke removes it, changes the target's security stamp and revokes every active session of the target.</item>
/// </list>
/// The commit happens only for an applied change. Auditing is the caller's job and happens after the commit, so a failing audit sink
/// can never undo or block a role change. The roles in the result are read after the commit.
/// </summary>
public sealed class RoleManagementService(
    IRoleMembershipRepository roles,
    IRefreshSessionRepository sessions,
    ITransactionRunner transactions,
    TimeProvider timeProvider) : IRoleManagementService
{
    public Task<RoleChangeResult> GrantAsync(Guid actorId, Guid targetId, string role, CancellationToken cancellationToken) =>
        ChangeAsync(grant: true, actorId, targetId, role, cancellationToken);

    public Task<RoleChangeResult> RevokeAsync(Guid actorId, Guid targetId, string role, CancellationToken cancellationToken) =>
        ChangeAsync(grant: false, actorId, targetId, role, cancellationToken);

    private async Task<RoleChangeResult> ChangeAsync(bool grant, Guid actorId, Guid targetId, string role, CancellationToken cancellationToken)
    {
        if (!RoleNames.IsGrantable(role))
        {
            throw new ArgumentException("Only the roles Moderator and Admin can be granted or revoked.", nameof(role));
        }

        RoleChangeResult? result = null;
        await transactions.RunAsync(
            async operationToken =>
            {
                result = await ApplyAsync(grant, actorId, targetId, role, operationToken);
                return result.Changed;
            },
            cancellationToken);

        var outcome = result ?? throw new InvalidOperationException("The role change did not run.");
        if (outcome.Outcome is RoleChangeOutcome.Applied or RoleChangeOutcome.NoOp)
        {
            // After the commit: what the target holds now, including a role granted a moment ago by someone else.
            outcome = outcome.WithRoles(await roles.GetRolesAsync(targetId, cancellationToken));
        }

        return outcome;
    }

    private async Task<RoleChangeResult> ApplyAsync(bool grant, Guid actorId, Guid targetId, string role, CancellationToken cancellationToken)
    {
        if (!await roles.AcquireRoleLockAsync(cancellationToken))
        {
            return RoleChangeResult.LockTimeout();
        }

        var actorRoles = await roles.GetRolesAsync(actorId, cancellationToken);
        if (!actorRoles.Contains(RoleNames.Admin, StringComparer.Ordinal))
        {
            return RoleChangeResult.Forbidden();
        }

        var target = await roles.FindMemberAsync(targetId, cancellationToken);
        if (target is null)
        {
            return RoleChangeResult.NotFound();
        }

        var holds = (await roles.GetRolesAsync(targetId, cancellationToken)).Contains(role, StringComparer.Ordinal);
        if (holds == grant)
        {
            return RoleChangeResult.NoOp(target.Email);
        }

        if (grant)
        {
            var eligibility = await roles.GetStaffEligibilityAsync(targetId, cancellationToken);
            if (eligibility != StaffEligibility.Eligible)
            {
                return RoleChangeResult.NotEligible(target.Email, eligibility);
            }

            await roles.AddToRoleAsync(targetId, role, cancellationToken);
            return RoleChangeResult.Applied(target.Email);
        }

        if (string.Equals(role, RoleNames.Admin, StringComparison.Ordinal) && await roles.CountUsersInRoleAsync(RoleNames.Admin, cancellationToken) <= 1)
        {
            return RoleChangeResult.LastAdmin(target.Email);
        }

        await roles.RemoveFromRoleAsync(targetId, role, cancellationToken);
        await roles.UpdateSecurityStampAsync(targetId, cancellationToken);
        var revoked = await sessions.RevokeAllActiveSessionsAsync(targetId, RevocationReason.RoleRevoked, timeProvider.GetUtcNow(), cancellationToken);
        return RoleChangeResult.Applied(target.Email, revoked);
    }
}
