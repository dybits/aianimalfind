using AiAnalysis.Application.Chain;
using AiAnalysis.Application.Matching;
using AiAnalysis.Application.Projection;
using AiAnalysis.Application.Abstractions;
using AiAnalysis.UnitTests.Application;
using AiAnalysis.UnitTests.TestSupport;
using Microsoft.Extensions.Options;

namespace AiAnalysis.UnitTests.Matching;

/// <summary>FEAT-032 review S3: a result document carries the scoring fingerprint only after the sweep for the current settings finished.</summary>
public sealed class ScoringStampTests : IDisposable
{
    private readonly ChainHarness _h = new();
    private readonly FakeScoringControlStore _control = new();

    public void Dispose() => _h.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Fingerprint => ScoringFingerprint.Compute(_h.Matching, EmbeddingText.EmbeddingId(_h.Embeddings.Object.ModelId));

    private ScoringStamp Stamp() => new(_control, _h.Embeddings.Object, Options.Create(_h.Matching), _h.Time);

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S4")]
    public async Task NoStateOrAnOtherFingerprintOrAnOpenSweep_GiveNoStamp()
    {
        var stamp = Stamp();
        (await stamp.CurrentAsync(Ct)).ShouldBeNull();

        _h.Time.Advance(TimeSpan.FromMinutes(6));
        _control.State = new ScoringControlState("other", 2, null, true, ChainHarness.Now);
        (await stamp.CurrentAsync(Ct)).ShouldBeNull();

        _h.Time.Advance(TimeSpan.FromMinutes(6));
        _control.State = new ScoringControlState(Fingerprint, 2, null, false, ChainHarness.Now);
        (await stamp.CurrentAsync(Ct)).ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S4")]
    public async Task ACompletedSweep_GivesTheFingerprint_AndItIsRememberedWithoutReadingAgain()
    {
        _control.State = new ScoringControlState(Fingerprint, 2, null, true, ChainHarness.Now);
        var stamp = Stamp();

        (await stamp.CurrentAsync(Ct)).ShouldBe(Fingerprint);
        var reads = _control.Reads;
        (await stamp.CurrentAsync(Ct)).ShouldBe(Fingerprint);

        _control.Reads.ShouldBe(reads);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S4")]
    public async Task ANegativeAnswer_IsReadAgainOnlyAfterFiveMinutes()
    {
        var stamp = Stamp();
        (await stamp.CurrentAsync(Ct)).ShouldBeNull();
        var reads = _control.Reads;
        _control.State = new ScoringControlState(Fingerprint, 2, null, true, ChainHarness.Now);

        (await stamp.CurrentAsync(Ct)).ShouldBeNull();
        _control.Reads.ShouldBe(reads);

        _h.Time.Advance(TimeSpan.FromMinutes(6));
        (await stamp.CurrentAsync(Ct)).ShouldBe(Fingerprint);
    }

    [Fact]
    [Trait("AC", "FEAT-032/US-3/S4")]
    public async Task TheProjector_WritesTheStampOnlyWhenTheSweepIsDone()
    {
        var seeded = _h.SeedListing(1);
        var projector = new ResultProjector(_h.Results.Object, _h.MatchRepo, Options.Create(_h.Matching), _h.Time, _h.Metrics, _h.ProjectorLogger, Stamp());

        await projector.WriteAsync(seeded, Ct);
        _h.Written.Last().Scoring.ShouldBeNull();

        _control.State = new ScoringControlState(Fingerprint, 2, null, true, ChainHarness.Now);
        _h.Time.Advance(TimeSpan.FromMinutes(6));
        await projector.WriteAsync(seeded, Ct);
        await projector.WriteCounterpartsAsync([seeded.ListingId], Ct);

        _h.Written.Count.ShouldBe(3);
        _h.Written.Skip(1).ShouldAllBe(document => document.Scoring == Fingerprint);
    }
}
