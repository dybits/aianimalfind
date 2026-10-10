namespace Auth.Infrastructure.Roles;

/// <summary>Grants and revokes the roles Moderator and Admin (ADR-0010). The endpoint validates the role name and audits the result.</summary>
public interface IRoleManagementService
{
    /// <summary>
    /// Grants <paramref name="role"/> to the target in one transaction under the role lock: the caller must still hold Admin, the
    /// target must exist and be eligible (Google login from an authoritative email). Granting a held role is a no-op.
    /// </summary>
    /// <param name="actorId">The caller (from the access token). Re-checked against the database inside the lock.</param>
    /// <param name="targetId">The account that receives the role.</param>
    /// <param name="role">Exactly <c>Moderator</c> or <c>Admin</c>; anything else throws <see cref="ArgumentException"/>.</param>
    /// <param name="cancellationToken">Cancels the database calls.</param>
    Task<RoleChangeResult> GrantAsync(Guid actorId, Guid targetId, string role, CancellationToken cancellationToken);

    /// <summary>
    /// Revokes <paramref name="role"/> from the target in one transaction under the role lock. Revoking a role the target does not
    /// hold is a no-op; revoking the last Admin is refused. An applied revoke also changes the target's security stamp and ends all
    /// their refresh sessions.
    /// </summary>
    /// <param name="actorId">The caller (from the access token). Re-checked against the database inside the lock.</param>
    /// <param name="targetId">The account that loses the role (may be the caller).</param>
    /// <param name="role">Exactly <c>Moderator</c> or <c>Admin</c>; anything else throws <see cref="ArgumentException"/>.</param>
    /// <param name="cancellationToken">Cancels the database calls.</param>
    Task<RoleChangeResult> RevokeAsync(Guid actorId, Guid targetId, string role, CancellationToken cancellationToken);
}
