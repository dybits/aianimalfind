using AIAnimalFind.Web.Places;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace AIAnimalFind.Web.UnitTests.Places;

public sealed class GeocodeGateTests : IDisposable
{
    private static readonly TimeSpan _wait = TimeSpan.FromSeconds(2);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 25, 12, 0, 0, TimeSpan.Zero));
    private readonly GeocodeGate _gate;

    public GeocodeGateTests()
    {
        _gate = new GeocodeGate(_time, Options.Create(new GeocodingOptions { MinInterval = TimeSpan.FromSeconds(1) }));
    }

    public void Dispose() => _gate.Dispose();

    /// <summary>Lets continuations that are ready run (the fake clock never moves by itself).</summary>
    private static async Task SettleAsync()
    {
        for (var i = 0; i < 25; i++)
        {
            await Task.Yield();
        }
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public async Task Enter_WhenNobodyUsedItBefore_ReturnsALeaseAtOnce()
    {
        using var lease = await _gate.EnterAsync(_wait, CancellationToken.None);

        lease.ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public async Task Enter_TheNextRequestStartsAtLeastOneSecondAfterTheLastEnded()
    {
        (await _gate.EnterAsync(_wait, CancellationToken.None))!.Dispose();

        var second = _gate.EnterAsync(_wait, CancellationToken.None);
        await SettleAsync();
        second.IsCompleted.ShouldBeFalse();

        _time.Advance(TimeSpan.FromMilliseconds(999));
        await SettleAsync();
        second.IsCompleted.ShouldBeFalse();

        _time.Advance(TimeSpan.FromMilliseconds(1));
        using var lease = await second;
        lease.ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public async Task Enter_OnlyOneCallerIsInsideAtATime_TheNextWaitsForTheLeaseToEnd()
    {
        var first = await _gate.EnterAsync(_wait, CancellationToken.None);
        var second = _gate.EnterAsync(_wait, CancellationToken.None);

        _time.Advance(TimeSpan.FromMilliseconds(1500));
        await SettleAsync();
        second.IsCompleted.ShouldBeFalse();

        first!.Dispose();

        // The waiter continues on another thread after the release: it either sees the 1 s spacing and starts its delay, or it has not run yet.
        // Advancing until it finishes covers both orders without guessing how long the continuation takes (no real-time sleep).
        for (var step = 0; step < 100 && !second.IsCompleted; step++)
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            await Task.Yield();
        }

        second.IsCompleted.ShouldBeTrue();
        using var lease = await second;
        lease.ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S5")]
    public async Task Enter_WaitingLongerThanTheLimit_GivesBusy()
    {
        using var held = await _gate.EnterAsync(_wait, CancellationToken.None);
        var second = _gate.EnterAsync(_wait, CancellationToken.None);
        await SettleAsync();

        _time.Advance(TimeSpan.FromMilliseconds(1999));
        await SettleAsync();
        second.IsCompleted.ShouldBeFalse();

        _time.Advance(TimeSpan.FromMilliseconds(1));
        (await second).ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S5")]
    public async Task Enter_WhenTheSpacingAloneWouldExceedTheLimit_GivesBusyAtOnce()
    {
        (await _gate.EnterAsync(_wait, CancellationToken.None))!.Dispose();

        var lease = await _gate.EnterAsync(TimeSpan.FromMilliseconds(500), CancellationToken.None);

        lease.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S5")]
    public async Task Enter_MoreThanFourWaiters_AreRefusedAtOnce_AndTheGateRecovers()
    {
        var holder = await _gate.EnterAsync(_wait, CancellationToken.None);
        var waiters = Enumerable.Range(0, GeocodeGate.MaxWaiters).Select(_ => _gate.EnterAsync(_wait, CancellationToken.None)).ToList();
        await SettleAsync();

        var fifth = await _gate.EnterAsync(_wait, CancellationToken.None);
        fifth.ShouldBeNull();
        waiters.ShouldAllBe(w => !w.IsCompleted);

        // The waiters time out; the holder leaves; the gate is usable again.
        _time.Advance(_wait);
        foreach (var waiter in waiters)
        {
            (await waiter).ShouldBeNull();
        }

        holder!.Dispose();
        _time.Advance(TimeSpan.FromSeconds(1));
        using var again = await _gate.EnterAsync(_wait, CancellationToken.None);
        again.ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public async Task Enter_ADisposedLeaseCannotReleaseTwice()
    {
        var first = await _gate.EnterAsync(_wait, CancellationToken.None);
        first!.Dispose();
        first.Dispose();
        _time.Advance(TimeSpan.FromSeconds(1));

        using var second = await _gate.EnterAsync(_wait, CancellationToken.None);
        var third = _gate.EnterAsync(_wait, CancellationToken.None);
        await SettleAsync();

        third.IsCompleted.ShouldBeFalse("a double dispose must not let a second caller in");
        second.ShouldNotBeNull();
        _time.Advance(_wait);
        (await third).ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S5")]
    public async Task Enter_WhenTheCallerLeaves_TheCancellationPropagates_AndTheGateStaysUsable()
    {
        var holder = await _gate.EnterAsync(_wait, CancellationToken.None);
        using var cts = new CancellationTokenSource();
        var waiting = _gate.EnterAsync(_wait, cts.Token);
        await SettleAsync();

        await cts.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(async () => await waiting);

        holder!.Dispose();
        _time.Advance(TimeSpan.FromSeconds(1));
        using var lease = await _gate.EnterAsync(_wait, CancellationToken.None);
        lease.ShouldNotBeNull();
    }
}
