namespace Main.Application.Abstractions;

/// <summary>
/// Wakes the listing state dispatcher after a change was committed (ADR-0016). There is no timer and no poller: a handler calls
/// <see cref="Notify"/> once its transaction has been saved, and the dispatcher also sweeps once at start-up.
/// </summary>
public interface IListingStateSignal
{
    /// <summary>Tells the dispatcher that outbox rows are waiting. Never throws and never blocks.</summary>
    void Notify();
}
