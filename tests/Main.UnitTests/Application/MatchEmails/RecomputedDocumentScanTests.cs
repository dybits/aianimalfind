using Main.Application.MatchEmails;
using Main.Domain.MatchNotices;
using Main.UnitTests.TestSupport;

namespace Main.UnitTests.Application.MatchEmails;

/// <summary>FEAT-032 T9: a result document the AI service rewrote after a scoring change is recorded without any e-mail.</summary>
public sealed class RecomputedDocumentScanTests : IDisposable
{
    private static readonly Guid _a = MatchWorld.Listing(1);
    private static readonly Guid _b = MatchWorld.Listing(2);
    private static readonly Guid _c = MatchWorld.Listing(3);

    private readonly MatchWorld _world = new();

    public void Dispose() => _world.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private void Baselined()
    {
        _world.Store.Cursor = MatchNoticeCursor.Start(MatchWorld.Start.AddDays(-1));
        _world.State.Initialised = true;
        _world.State.Baselined = true;
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S4")]
    public async Task RecomputedDocument_WithStrongPairs_QueuesNothing_AndRecordsThemAsSkippedBaseline()
    {
        Baselined();
        _world.Document(_a, MatchWorld.Start, true, (_b, 0.9), (_c, 0.85));

        var result = await _world.Scan.RunAsync(false, Ct);

        result.Detected.Pending.ShouldBe(0);
        result.Detected.Skipped.ShouldBe(2);
        _world.Store.Notices.ShouldAllBe(n => n.State != MatchNoticeState.Pending && n.SkipReason == MatchSkipReason.Baseline);
        _world.Store.Notices.Count.ShouldBe(2);
        _world.Store.Cursor.ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S4")]
    public async Task RecomputedDocument_StillLapsesAPendingNoticeThatFellBelowTheLine_AndKeepsTheOthers()
    {
        Baselined();
        _world.Document(_a, MatchWorld.Start, (_b, 0.9), (_c, 0.85));
        await _world.Scan.RunAsync(false, Ct);
        _world.Store.Notices.ShouldAllBe(n => n.State == MatchNoticeState.Pending);

        _world.Document(_a, MatchWorld.Start.AddMinutes(5), true, (_b, 0.20), (_c, 0.88));
        await _world.Scan.RunAsync(false, Ct);

        _world.Store.Notices.Single(n => n.CounterpartListingId == _b).SkipReason.ShouldBe(MatchSkipReason.NoLongerStrong);
        var kept = _world.Store.Notices.Single(n => n.CounterpartListingId == _c);
        kept.State.ShouldBe(MatchNoticeState.Pending);
        kept.ScorePercent.ShouldBe(88);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S4")]
    public async Task NormalDocumentAfterARecomputedOne_DoesNotMailThePairsAgain()
    {
        Baselined();
        _world.Document(_a, MatchWorld.Start, true, (_b, 0.9));
        await _world.Scan.RunAsync(false, Ct);

        _world.Document(_a, MatchWorld.Start.AddMinutes(10), (_b, 0.95));
        var again = await _world.Scan.RunAsync(false, Ct);

        again.Detected.Pending.ShouldBe(0);
        _world.Store.Notices.ShouldAllBe(n => n.State != MatchNoticeState.Pending);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S4")]
    public async Task NormalDocument_WithANewStrongPair_StillMailsAsToday()
    {
        Baselined();
        _world.Document(_a, MatchWorld.Start, true, (_b, 0.9));
        await _world.Scan.RunAsync(false, Ct);

        _world.Document(_a, MatchWorld.Start.AddMinutes(10), (_b, 0.9), (_c, 0.9));
        var again = await _world.Scan.RunAsync(false, Ct);

        again.Detected.Pending.ShouldBe(1);
        _world.Store.Notices.Single(n => n.State == MatchNoticeState.Pending).CounterpartListingId.ShouldBe(_c);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S4")]
    public async Task OldScaleDocument_At72Percent_WithoutTheScoringFingerprint_QueuesNothing()
    {
        Baselined();
        _world.DocumentWithoutScoring(_a, MatchWorld.Start, (_b, 0.72));

        var result = await _world.Scan.RunAsync(false, Ct);

        result.Detected.Pending.ShouldBe(0);
        result.Detected.Skipped.ShouldBe(1);
        _world.Store.Notices.ShouldAllBe(n => n.State != MatchNoticeState.Pending && n.SkipReason == MatchSkipReason.Baseline);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S4")]
    public async Task NewScaleDocument_At72Percent_WithTheScoringFingerprint_MailsAsToday()
    {
        Baselined();
        _world.Document(_a, MatchWorld.Start, (_b, 0.72));

        var result = await _world.Scan.RunAsync(false, Ct);

        result.Detected.Pending.ShouldBe(1);
        _world.Store.Notices.Single().ScorePercent.ShouldBe(72);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S4")]
    public async Task AnOldScalePairBaselinedBeforeTheFingerprintArrived_IsNeverMailedLater()
    {
        Baselined();
        _world.DocumentWithoutScoring(_a, MatchWorld.Start, (_b, 0.72));
        await _world.Scan.RunAsync(false, Ct);

        _world.Document(_a, MatchWorld.Start.AddMinutes(10), (_b, 0.72));
        var again = await _world.Scan.RunAsync(false, Ct);

        again.Detected.Pending.ShouldBe(0);
    }
}
