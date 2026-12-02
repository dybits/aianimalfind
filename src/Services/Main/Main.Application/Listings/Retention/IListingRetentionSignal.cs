namespace Main.Application.Listings.Retention;

/// <summary>
/// Wakes the purge and retention worker (FEAT-028): called after a listing was soft-deleted and committed. Never blocks and never throws; many signals before the worker
/// wakes are one pass. There is no endpoint that triggers the worker (US-2, authorization): only in-process code signals it.
/// </summary>
public interface IListingRetentionSignal
{
    /// <summary>Asks the worker to run a pass as soon as it can.</summary>
    void Notify();
}
