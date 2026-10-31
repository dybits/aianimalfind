using System.Threading.Channels;

namespace Auth.Infrastructure.DeletionConfirmations;

/// <summary>
/// An in-process wake-up for the deletion confirmation dispatcher (FEAT-012): a bounded channel of one that drops further writes, so
/// <see cref="Notify"/> never blocks and many signals before the dispatcher wakes are one pass.
/// </summary>
public sealed class DeletionConfirmationSignal : IDeletionConfirmationSignal
{
    private readonly Channel<bool> _channel = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropWrite,
        SingleReader = true,
    });

    /// <inheritdoc/>
    public void Notify() => _channel.Writer.TryWrite(true);

    /// <summary>Completes when a signal is waiting (and consumes it).</summary>
    public async Task WaitAsync(CancellationToken cancellationToken) => _ = await _channel.Reader.ReadAsync(cancellationToken);
}
