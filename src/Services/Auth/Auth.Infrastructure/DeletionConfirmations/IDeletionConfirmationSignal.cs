namespace Auth.Infrastructure.DeletionConfirmations;

/// <summary>Wakes the deletion confirmation dispatcher when a confirmation became due (the erasure completed). Nothing else wakes it besides its own timer.</summary>
public interface IDeletionConfirmationSignal
{
    /// <summary>Tells the dispatcher that a row may be due. Never blocks and never throws.</summary>
    void Notify();
}
