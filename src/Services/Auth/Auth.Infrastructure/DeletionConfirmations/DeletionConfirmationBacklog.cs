namespace Auth.Infrastructure.DeletionConfirmations;

/// <summary>The singleton flag behind <see cref="IDeletionConfirmationBacklog"/>. Not persisted: after a restart the reserve is missing for at most one pass.</summary>
public sealed class DeletionConfirmationBacklog : IDeletionConfirmationBacklog
{
    private volatile bool _waiting;

    /// <inheritdoc/>
    public bool WaitingForBudget => _waiting;

    /// <inheritdoc/>
    public void SetWaitingForBudget(bool waiting) => _waiting = waiting;
}
