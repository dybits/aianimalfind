namespace Auth.Infrastructure.Persistence;

/// <summary>
/// Runs several saves as one atomic unit inside the connection's retry strategy. Used where Identity needs more than one
/// call (the registration creates the account and assigns its role) and a half-finished result must never stay behind.
/// </summary>
public interface ITransactionRunner
{
    /// <summary>
    /// Runs the operation in a transaction. The transaction is committed when the operation returns
    /// <see langword="true"/> and rolled back when it returns <see langword="false"/> or throws. A transient failure
    /// runs the whole operation again on an empty change tracker, so the operation must build its entities itself.
    /// </summary>
    Task RunAsync(Func<CancellationToken, Task<bool>> operation, CancellationToken cancellationToken);
}
