namespace Auth.Infrastructure.Erasure;

/// <summary>
/// Deletes the caller's own account (FEAT-010, ADR-0021). The user id always comes from the token; there is no way to name another account.
/// </summary>
public interface IAccountDeletionService
{
    /// <summary>Tells which re-authentication the account needs and whether the last-Admin rule blocks deletion. Changes nothing.</summary>
    Task<DeletionInfoOutcome> GetInfoAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Re-authenticates the caller, then (under the role lock) records the erasure and deletes the account in one transaction; after the
    /// commit it asks Main to erase its data once, bounded by <c>Erasure:MainCallTimeout</c>. Exactly one of <paramref name="password"/>
    /// and <paramref name="confirmationWord"/> is meaningful for an account; the other one is treated as a failed re-authentication.
    /// </summary>
    Task<AccountDeletionOutcome> DeleteAsync(Guid userId, string? password, string? confirmationWord, CancellationToken cancellationToken);
}
