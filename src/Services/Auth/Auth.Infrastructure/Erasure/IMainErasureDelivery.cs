namespace Auth.Infrastructure.Erasure;

/// <summary>
/// Tells Main to erase the data of a deleted account, once, and records the result on the <c>UserErasures</c> row (success sets
/// <c>MainErasedAt</c>; failure counts the attempt and schedules the next one). Used by the deletion request (inline) and by the retrier.
/// </summary>
public interface IMainErasureDelivery
{
    /// <summary>
    /// One attempt, bounded by <c>Erasure:MainCallTimeout</c>. Never throws for a delivery problem (timeout, unreachable, refused, bad status);
    /// <see cref="OperationCanceledException"/> from <paramref name="cancellationToken"/> still propagates.
    /// </summary>
    /// <returns><see langword="true"/> when Main confirmed and the row is marked done.</returns>
    Task<bool> TryDeliverAsync(Guid userId, CancellationToken cancellationToken);
}

/// <summary>Wakes the delivery retrier after a failed inline call. Nothing else wakes it besides its own timer.</summary>
public interface IErasureDeliverySignal
{
    /// <summary>Tells the retrier that a row is pending. Never blocks and never throws.</summary>
    void Notify();
}
