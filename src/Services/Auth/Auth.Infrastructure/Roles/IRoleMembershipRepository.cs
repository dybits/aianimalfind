namespace Auth.Infrastructure.Roles;

/// <summary>An account as the role rules see it: its id and the email for the masked audit entry.</summary>
/// <param name="Id">The account id.</param>
/// <param name="Email">The stored email (null only for a corrupt row).</param>
public sealed record RoleMember(Guid Id, string? Email);

/// <summary>
/// Persistence port of the role rules (ADR-0010). The EF Core implementation holds the SQL, including the application lock; the
/// rules live in <see cref="RoleManagementService"/> and the bootstrap rule and are tested against a mock of this interface.
/// Every member runs on the caller's scoped context, so inside <c>ITransactionRunner.RunAsync</c> it is part of the transaction.
/// </summary>
public interface IRoleMembershipRepository
{
    /// <summary>
    /// Takes the exclusive, transaction-owned application lock <c>auth.role-membership</c> (waits at most 5 seconds): every role
    /// change, the bootstrap included, is serialised by it, which is what makes "the last Admin cannot be removed" hold under any
    /// concurrency. Must be called inside a transaction; the lock is released at its end.
    /// </summary>
    /// <returns><see langword="true"/> when the lock is held, <see langword="false"/> when it timed out (or was refused).</returns>
    Task<bool> AcquireRoleLockAsync(CancellationToken cancellationToken);

    /// <summary>The account, or <see langword="null"/> when it does not exist.</summary>
    Task<RoleMember?> FindMemberAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>The role names the user holds in the database (empty for no roles or an unknown user).</summary>
    Task<IReadOnlyList<string>> GetRolesAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>How many accounts hold the role.</summary>
    Task<int> CountUsersInRoleAsync(string role, CancellationToken cancellationToken);

    /// <summary>
    /// Whether the account may be granted Moderator or Admin (ADR-0041): its email is proven, i.e. confirmed and, when it has a
    /// Google login, that login came from an authoritative email. A missing account is <see cref="StaffEligibility.EmailNotVerified"/>
    /// (fail closed).
    /// </summary>
    Task<StaffEligibility> GetStaffEligibilityAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Adds the role to the account. The caller has checked that the account does not hold it.</summary>
    Task AddToRoleAsync(Guid userId, string role, CancellationToken cancellationToken);

    /// <summary>Removes the role from the account (no-op when it does not hold it).</summary>
    Task RemoveFromRoleAsync(Guid userId, string role, CancellationToken cancellationToken);

    /// <summary>Changes the security stamp (and concurrency stamp) of the account, so sessions created under the old stamp can no longer rotate.</summary>
    Task UpdateSecurityStampAsync(Guid userId, CancellationToken cancellationToken);
}
