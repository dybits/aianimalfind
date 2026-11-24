namespace Auth.Infrastructure.DeletionConfirmations;

/// <summary>The singleton flag behind <see cref="IDeletionConfirmationBacklog"/>. Not persisted itself: after a restart it is restored from the store before the first send (<c>AuthSendBudget</c>, FEAT-018, SEC-013-04) and set again when an erasure completes.</summary>
public sealed class DeletionConfirmationBacklog : IDeletionConfirmationBacklog
{
    private volatile bool _waiting;

    /// <inheritdoc/>
    public bool WaitingForBudget => _waiting;

    /// <inheritdoc/>
    public void SetWaitingForBudget(bool waiting) => _waiting = waiting;
}
