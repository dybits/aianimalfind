namespace Auth.Infrastructure.Email;

/// <summary>
/// The restore gate of Auth's shared e-mail send budget (FEAT-018, SEC-013-04). Nothing is sent before the persisted send times and the deletion
/// reserve are back in memory (fail closed). Recording a send is <see cref="IEmailSendLog.RecordAsync"/>, in the caller's own scope and transaction.
/// </summary>
internal interface IAuthSendBudget
{
    /// <summary>
    /// <see langword="true"/> when the budget is restored. The first call (and a call 30 seconds after a failed one) reads the store; it never throws
    /// for a store failure and never runs at host start (only on the first send attempt).
    /// </summary>
    Task<bool> EnsureRestoredAsync(CancellationToken cancellationToken);
}
