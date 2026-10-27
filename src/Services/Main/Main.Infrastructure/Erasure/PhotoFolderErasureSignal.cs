using System.Threading.Channels;
using Main.Application.Erasure;

namespace Main.Infrastructure.Erasure;

/// <summary>
/// An in-process wake-up for the photo-folder retrier (FEAT-010): a bounded channel of one that drops further writes, so
/// <see cref="Notify"/> never blocks and many signals before the retrier wakes are one pass.
/// </summary>
public sealed class PhotoFolderErasureSignal : IPhotoFolderErasureSignal
{
    private readonly Channel<bool> _channel = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropWrite,
        SingleReader = true,
    });

    public void Notify() => _channel.Writer.TryWrite(true);

    /// <summary>Completes when a signal is waiting (and consumes it).</summary>
    public async Task WaitAsync(CancellationToken cancellationToken) => _ = await _channel.Reader.ReadAsync(cancellationToken);
}
