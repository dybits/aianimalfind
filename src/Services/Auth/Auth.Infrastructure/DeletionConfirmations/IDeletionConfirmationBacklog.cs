namespace Auth.Infrastructure.DeletionConfirmations;

/// <summary>
/// Tells the verification mail whether an account-deletion confirmation e-mail is due and waiting for the send budget (FEAT-013, ADR-0025).
/// While it is, verification mail leaves the last send of the hour to the deletion mail, which nobody can request again. In-memory, per process.
/// </summary>
public interface IDeletionConfirmationBacklog
{
    /// <summary><see langword="true"/> while a deletion confirmation is due and has not been sent yet.</summary>
    bool WaitingForBudget { get; }

    /// <summary>Set by the deletion pass at the end of each pass.</summary>
    void SetWaitingForBudget(bool waiting);
}
