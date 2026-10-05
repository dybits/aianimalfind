namespace Auth.Infrastructure.Identity;

/// <summary>The outcome of spending one login attempt from an account's budget.</summary>
/// <param name="UserId">The account.</param>
/// <param name="Granted">
/// <see langword="true"/> when the attempt may verify the password. <see langword="false"/> means the account is locked or
/// its whole budget is already spent (also by parallel requests): the caller treats the account as locked.
/// </param>
/// <param name="LockedByThisAttempt">This attempt used the last attempt of the budget and set the lockout.</param>
/// <param name="LockoutEnd">The lockout end this attempt set (only when <paramref name="LockedByThisAttempt"/>).</param>
public sealed record AttemptReservation(Guid UserId, bool Granted, bool LockedByThisAttempt, DateTimeOffset? LockoutEnd)
{
    /// <summary>The reservation of an attempt that is not allowed.</summary>
    public static AttemptReservation Refused(Guid userId) => new(userId, false, false, null);
}

/// <summary>
/// Makes the failed-login budget of an account atomic. An attempt is spent <b>before</b> the password is verified, with a
/// single conditional database statement, so a burst of parallel guesses can never verify more passwords than the budget
/// allows, whichever request loaded the account first, and it also holds across several instances.
/// </summary>
public interface ILoginAttemptGate
{
    /// <summary>
    /// Spends one attempt. Granted while the account is not locked and fewer than the allowed number of failed attempts
    /// are used; the attempt that uses the last one locks the account (count reset, lockout end set) in the same statement.
    /// </summary>
    Task<AttemptReservation> TryReserveAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Called after a correct password: resets the failure count (and removes the lock this very attempt set, if any).
    /// Returns <see langword="false"/> when the account is locked by another request in the meantime; the caller must then
    /// answer like for a locked account.
    /// </summary>
    Task<bool> TryClearAsync(AttemptReservation reservation, DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>Stops tracking an account entity so that nothing modified or stale is saved by a later save in the same scope.</summary>
public interface IUserEntryDetacher
{
    /// <summary>Detaches the entity from the change tracker.</summary>
    void Detach(AppUser user);
}
