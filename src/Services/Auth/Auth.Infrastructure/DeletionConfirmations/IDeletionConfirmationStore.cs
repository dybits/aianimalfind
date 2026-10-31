namespace Auth.Infrastructure.DeletionConfirmations;

/// <summary>
/// The rows of <c>auth.DeletionConfirmations</c> as the dispatcher uses them (FEAT-012, ADR-0024). Every write is one conditional statement,
/// so a repeat or a crash in the middle is harmless.
/// </summary>
public interface IDeletionConfirmationStore
{
    /// <summary>
    /// Start-up repair: makes due every confirmation whose erasure is already confirmed (<c>UserErasures.MainErasedAt</c> set) but that was not
    /// made due, which would only happen if the two completion writes were ever split. The completion time shown in the mail stays the true one.
    /// Returns how many rows were repaired.
    /// </summary>
    Task<int> RepairCompletedAsync(DateTimeOffset now, CancellationToken cancellationToken);
}
