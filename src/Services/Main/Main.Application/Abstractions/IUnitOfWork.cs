namespace Main.Application.Abstractions;

/// <summary>
/// One atomic unit of work inside the connection's retry strategy (serverless database resume, transient faults). The operation
/// may run more than once, so it must build its entities itself on every attempt; nothing that is not repeatable (blob uploads)
/// belongs inside it.
/// </summary>
public interface IUnitOfWork
{
    /// <summary>
    /// Runs the operation in a transaction. It is committed when the operation returns <see langword="true"/> and rolled back when
    /// it returns <see langword="false"/> or throws. A transient failure runs the whole operation again on an empty change tracker.
    /// </summary>
    Task RunAsync(Func<CancellationToken, Task<bool>> operation, CancellationToken cancellationToken);

    /// <summary>
    /// Takes the per-user application lock that serialises the quota checks of one user's writes (create, reopen). Held until the
    /// transaction ends. Returns <see langword="false"/> when another request of the same user holds it for more than five seconds.
    /// </summary>
    /// <exception cref="InvalidOperationException">No transaction is open (the lock is owned by the transaction).</exception>
    Task<bool> AcquireUserQuotaLockAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Writes the tracked changes inside the current transaction.</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}

/// <summary>
/// A save found the row changed by someone else since it was read (the row version no longer matches). Carries no database message.
/// </summary>
public sealed class ListingConcurrencyException : Exception
{
    public ListingConcurrencyException()
        : base("The listing was changed by someone else.")
    {
    }

    public ListingConcurrencyException(string message)
        : base(message)
    {
    }

    public ListingConcurrencyException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
