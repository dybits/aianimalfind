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

    /// <summary>
    /// FEAT-040: reads the account again <b>with an update lock</b> (the lock lives until the surrounding transaction ends), with its logins and
    /// roles, for the removal rule. <see langword="null"/> when the user does not exist. Runs inside the transaction of the removal.
    /// </summary>
    Task<RemovalRow?> LoadForRemovalAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// FEAT-040: like <see cref="TryAddPendingAsync"/> but with <c>Origin = Unverified</c>. <see langword="false"/> when the record exists
    /// already (own deletion or another replica won).
    /// </summary>
    Task<bool> TryAddPendingForRemovalAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// FEAT-040: deletes the user row only while every protection still holds in the statement itself (address not confirmed, not kept, a
    /// password, no external login, no role but User, a stored moment that is not later than <paramref name="now"/>). Returns the number of
    /// rows deleted; the caller rolls back unless it is exactly one.
    /// </summary>
    Task<int> DeleteUnverifiedUserAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>
/// The facts the removal rule needs, read under an update lock (FEAT-040). Holds no address and no hash: only flags, a count, a moment and role names.
/// </summary>
/// <param name="EmailConfirmed">The address is confirmed.</param>
/// <param name="HasPassword">The account has a password hash.</param>
/// <param name="RemovalKept">Main protects this account for good.</param>
/// <param name="RemovalDueAt">The stored moment; <see langword="null"/> means never removed.</param>
/// <param name="ExternalLogins">How many external logins (Google) the account has.</param>
/// <param name="Roles">The role names of the account.</param>
public sealed record RemovalRow(
    bool EmailConfirmed, bool HasPassword, bool RemovalKept, DateTimeOffset? RemovalDueAt, int ExternalLogins, IReadOnlyList<string> Roles);
