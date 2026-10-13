using Main.Infrastructure.Imaging;

namespace Main.UnitTests.Imaging;

public sealed class ImageProcessingGateTests
{
    [Fact]
    [Trait("AC", "FEAT-005/NFR-Security")]
    public async Task EnterAsync_ThirdCallerWaitsUntilASlotIsReleased()
    {
        using var gate = new ImageProcessingGate();
        var first = await gate.EnterAsync(TestContext.Current.CancellationToken);
        var second = await gate.EnterAsync(TestContext.Current.CancellationToken);
        gate.Available.ShouldBe(0);

        var third = gate.EnterAsync(TestContext.Current.CancellationToken);
        third.IsCompleted.ShouldBeFalse();

        first.Dispose();
        using var thirdLease = await third;

        gate.Available.ShouldBe(0);
        second.Dispose();
        gate.Available.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Security")]
    public async Task EnterAsync_CancelledWhileWaiting_ThrowsAndHoldsNoSlot()
    {
        using var gate = new ImageProcessingGate(1);
        using var held = await gate.EnterAsync(TestContext.Current.CancellationToken);
        using var cancellation = new CancellationTokenSource();

        var waiting = gate.EnterAsync(cancellation.Token);
        await cancellation.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => waiting);

        held.Dispose();
        gate.Available.ShouldBe(1);
    }

    [Fact]
    public async Task Lease_DisposedTwice_ReleasesOnlyOnce()
    {
        using var gate = new ImageProcessingGate(1);
        var lease = await gate.EnterAsync(TestContext.Current.CancellationToken);

        lease.Dispose();
        lease.Dispose();

        gate.Available.ShouldBe(1);
    }

    [Fact]
    public void Constructor_DefaultAllowsTwoAndNonPositiveIsRejected()
    {
        using var gate = new ImageProcessingGate();

        gate.Available.ShouldBe(2);
        Should.Throw<ArgumentOutOfRangeException>(() => new ImageProcessingGate(0));
    }
}
