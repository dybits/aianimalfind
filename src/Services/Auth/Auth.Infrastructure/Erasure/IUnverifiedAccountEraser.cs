namespace Auth.Infrastructure.Erasure;

/// <summary>What happened to one account the removal worker tried to erase (FEAT-040, ADR-0043). No HTTP type: no endpoint may name this.</summary>
public enum UnverifiedErasureOutcome
{
    /// <summary>The account is deleted, the erasure record is stored and the call to Main was made or handed to the retrier.</summary>
    Erased = 0,

    /// <summary>Under the lock the account was no longer due or no longer a candidate, or the delete did not touch exactly one row. Nothing changed.</summary>
    Changed = 1,

    /// <summary>The account is gone already (own deletion, a second replica). Nothing was deleted by this call.</summary>
    AlreadyGone = 2,

    /// <summary>The role lock was not granted within 5 seconds. Nothing changed.</summary>
    Busy = 3,
}

/// <summary>
/// The second entrance to the account erasure (FEAT-040, ADR-0043): the removal of an account whose e-mail address was never verified. It
/// has its <b>own interface on purpose</b>: it skips the proof of identity and the confirmation mail of "Delete my account", so no endpoint,
/// handler or other service of Auth.Api may use it. Only <c>UnverifiedRemovalPass</c> injects it (an architecture test pins this).
/// </summary>
public interface IUnverifiedAccountEraser
{
    /// <summary>
    /// Under the role lock: reads the account again with an update lock, evaluates the removal rule with the current time, adds the pending
    /// erasure record with <c>Origin = Unverified</c> (no confirmation mail), deletes the user with a predicate that repeats the protections,
    /// and commits. Only after the commit does it call Main (the existing delivery, the retrier behind it).
    /// </summary>
    Task<UnverifiedErasureOutcome> EraseAsync(Guid userId, CancellationToken cancellationToken);
}
