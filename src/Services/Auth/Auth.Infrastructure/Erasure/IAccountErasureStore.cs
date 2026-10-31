namespace Auth.Infrastructure.Erasure;

/// <summary>
/// Persistence port of the account erasure: the pending record and the user delete. Both run on the caller's scoped context, so
/// inside <c>ITransactionRunner.RunAsync</c> they are part of its transaction.
/// </summary>
public interface IAccountErasureStore
{
    /// <summary>Whether an erasure record exists for the former user id (the account was deleted).</summary>
    Task<bool> ExistsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Adds the pending record and saves it. Returns <see langword="false"/> when a record with this id exists already (primary key
    /// violation: a parallel request deleted the account first); the caller then rolls back.
    /// </summary>
    Task<bool> TryAddPendingAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Copies the confirmed e-mail address of the user into <c>DeletionConfirmations</c> (FEAT-012, ADR-0024) and saves it. Must run after
    /// <see cref="TryAddPendingAsync"/> (the foreign key) and before <see cref="DeleteUserAsync"/> (the address is gone afterwards), on the
    /// same scoped context, so it is part of the deletion transaction. Returns <see langword="false"/> and writes nothing when the user has
    /// no confirmed, non-empty address (or does not exist).
    /// </summary>
    Task<bool> TryAddConfirmationAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>Deletes the user row with one <c>DELETE</c>; the database cascades remove roles, logins, claims, tokens and sessions.</summary>
    Task DeleteUserAsync(Guid userId, CancellationToken cancellationToken);
}
