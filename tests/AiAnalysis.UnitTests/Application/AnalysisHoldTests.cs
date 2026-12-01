using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Reconcile;
using AiAnalysis.Domain;
using AiAnalysis.UnitTests.TestSupport;
using AIAnimalFind.Contracts.Ai;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace AiAnalysis.UnitTests.Application;

/// <summary>FEAT-017 T15: <c>analysisHold</c> (ADR-0027): a listing with a live chip match makes no model, context or embedding call and keeps its vector.</summary>
public sealed class AnalysisHoldTests : IDisposable
{
    private static readonly DateTimeOffset _nextRun = new(2026, 10, 21, 0, 15, 0, TimeSpan.Zero);
    private static readonly AuthorText _text = new("brown dog", "Beagle", "tricolour", AnimalSize.Medium, CollarState.Yes);
    private static readonly string _name = ChainHarness.ListingId.ToString("N") + ".json";

    private readonly ChainHarness _h = new();

    public void Dispose() => _h.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private AiListing Seed(int photos = 2, AuthorText? text = null)
    {
        var listing = _h.SeedListing(photos);
        if (text is not null)
        {
            listing.ApplyAuthorText(text);
        }

        return listing;
    }

    /// <summary>A new state document: a higher version, the hold flag, the author text (null = none, as Main omits it while held).</summary>
    private void Document(AiListing listing, long version, bool held, AuthorText? text)
    {
        listing.ApplyState(version, AiListingStatus.Active, listing.StatusSince, listing.ListingType, listing.Species, listing.OccurredOn, listing.Location, listing.AuthorRef);
        listing.SetAnalysisHold(held);
        listing.ApplyAuthorText(text);
        _h.Repo.RequestVersionAsync(listing.ListingId, version, Ct).GetAwaiter().GetResult();
    }

    private void NoCallsOfAnyKind()
    {
        _h.Requests.ShouldBeEmpty();
        _h.ContextRequests.ShouldBeEmpty();
        _h.Embeddings.Verify(e => e.EmbedAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _h.Extractor.Verify(e => e.ExtractAsync(It.IsAny<ExtractionRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        _h.ContextExtractor.Verify(e => e.ExtractAsync(It.IsAny<ContextExtractionRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        _h.Photos.Verify(p => p.ReadAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S1")]
    public async Task Held_NoExtractorNoContextNoEmbeddingCalls()
    {
        var listing = Seed(2, _text);
        listing.SetAnalysisHold(true);

        await _h.RunAsync();

        NoCallsOfAnyKind();
        _h.Repo.ClaudeCalls.ShouldBeEmpty();
        _h.Repo.EmbeddingCalls.ShouldBeEmpty();
        _h.Repo.Processed.ShouldContainKey(listing.ListingId);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S1")]
    public async Task Held_NoVector_ReportsHeld()
    {
        var listing = Seed(2);
        listing.SetAnalysisHold(true);

        await _h.RunAsync();

        listing.AnalysisState.ShouldBe(AnalysisState.Held);
        listing.Embedding.ShouldBeNull();
        _h.Written.ShouldHaveSingleItem().AnalysisState.ShouldBe("Held");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S5")]
    public async Task Held_WithExistingVector_KeepsItAndReportsAnalysed()
    {
        var listing = Seed(2, _text);
        await _h.RunAsync();
        var calls = _h.Calls;
        var embedded = _h.EmbeddedTexts.Count;
        var vector = listing.Embedding.ShouldNotBeNull().Vector;
        var context = listing.Context.ShouldNotBeNull();

        Document(listing, 2, held: true, text: null);
        await _h.RunAsync();

        _h.Calls.ShouldBe(calls);
        _h.ContextRequests.Count.ShouldBe(1);
        _h.EmbeddedTexts.Count.ShouldBe(embedded);
        listing.Embedding!.Vector.ShouldBe(vector);
        listing.Context.ShouldBeSameAs(context);
        listing.AnalysisState.ShouldBe(AnalysisState.Analysed);
        _h.Written.Last().AnalysisState.ShouldBe("Analysed");
        listing.AuthorText.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S6")]
    public async Task Held_NewPhotos_StoredButNotAnalysed_VectorKept()
    {
        var listing = Seed(2);
        await _h.RunAsync();
        var calls = _h.Calls;
        var traits = listing.Traits.ShouldNotBeNull().TraitsHash.ToArray();

        _h.ChangePhotos(listing, 2, 1, 2, 3);
        listing.SetAnalysisHold(true);
        await _h.RunAsync();

        _h.Calls.ShouldBe(calls);
        listing.Photos.Count.ShouldBe(3);
        listing.Photos.Single(photo => photo.PhotoId == ChainHarness.PhotoId(3)).State.ShouldBe(PhotoState.Pending);
        listing.Embedding.ShouldNotBeNull();
        listing.Traits!.TraitsHash.ShouldBe(traits);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S2")]
    public async Task HoldLifted_RunsNormalChain_ReusesContextRow_ZeroContextCalls()
    {
        var listing = Seed(2, _text);
        await _h.RunAsync();
        var photoCalls = _h.Calls;
        Document(listing, 2, held: true, text: null);
        await _h.RunAsync();

        Document(listing, 3, held: false, text: _text);
        await _h.RunAsync();

        _h.ContextRequests.Count.ShouldBe(1);
        _h.Calls.ShouldBe(photoCalls);
        _h.EmbeddedTexts.Count.ShouldBe(1);
        listing.AnalysisHeld.ShouldBeFalse();
        listing.AuthorText.ShouldBe(_text);
        listing.AnalysisState.ShouldBe(AnalysisState.Analysed);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S2")]
    public async Task HoldLifted_FirstAnalysisStartsNormally()
    {
        var listing = Seed(2);
        listing.SetAnalysisHold(true);
        await _h.RunAsync();
        NoCallsOfAnyKind();

        Document(listing, 2, held: false, text: null);
        await _h.RunAsync();

        _h.Calls.ShouldBe(2);
        listing.Embedding.ShouldNotBeNull();
        listing.AnalysisState.ShouldBe(AnalysisState.Analysed);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S7")]
    public async Task HoldLifted_CapsAndKillSwitchStillApply()
    {
        var listing = Seed(2);
        listing.SetAnalysisHold(true);
        await _h.RunAsync();
        _h.Ai.DailyClaudeCallCap = 0;

        Document(listing, 2, held: false, text: null);
        await _h.RunAsync();

        _h.Calls.ShouldBe(0);
        listing.OrderedPhotos.First().State.ShouldBe(PhotoState.Deferred);
        listing.AnalysisState.ShouldBe(AnalysisState.Pending);

        using var off = new ChainHarness(enabled: false);
        var other = off.SeedListing(2);
        other.SetAnalysisHold(true);
        await off.RunAsync();
        other.SetAnalysisHold(false);
        await off.RunAsync();
        off.Calls.ShouldBe(0);
        other.AnalysisState.ShouldBe(AnalysisState.Disabled);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S8")]
    public async Task HoldLifted_ContextDeferredBecauseOfCap_RetriedByDailyRun()
    {
        var listing = Seed(2);
        await _h.RunAsync();
        Document(listing, 2, held: true, text: null);
        await _h.RunAsync();
        _h.Ai.DailyClaudeCallCap = 2;

        Document(listing, 3, held: false, text: _text);
        await _h.RunAsync();

        listing.ContextDueAt.ShouldBe(_nextRun);
        listing.Embedding.ShouldNotBeNull();
        _h.ContextRequests.ShouldBeEmpty();

        _h.Ai.DailyClaudeCallCap = 200;
        _h.Time.SetUtcNow(_nextRun.AddMinutes(5));
        (await _h.Repo.GetResumableAsync(_h.Time.GetUtcNow(), Ct)).ShouldBe([listing.ListingId]);
        await _h.RunAsync();

        _h.ContextRequests.Count.ShouldBe(1);
        listing.ContextDueAt.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S4")]
    public void Hold_OnAClosedDocument_Ignored()
    {
        foreach (var status in new[] { "Closed", "Removed", ListingStateV1.DeletedStatus })
        {
            StateDocumentRules.AnalysisHoldOf(new ListingStateV1 { SchemaVersion = 1, ListingId = ChainHarness.ListingId, Version = 1, ChangedAt = ChainHarness.Now, Status = status, AnalysisHold = true })
                .ShouldBeFalse(status);
        }

        StateDocumentRules.AnalysisHoldOf(new ListingStateV1 { SchemaVersion = 1, ListingId = ChainHarness.ListingId, Version = 1, ChangedAt = ChainHarness.Now, Status = "Active", AnalysisHold = true }).ShouldBeTrue();
        StateDocumentRules.AnalysisHoldOf(new ListingStateV1 { SchemaVersion = 1, ListingId = ChainHarness.ListingId, Version = 1, ChangedAt = ChainHarness.Now, Status = "Active" }).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S1")]
    public void HeldDocument_NeverGivesAuthorText()
    {
        var document = Doc(2, hold: true) with { AuthorText = new ListingStateAuthorTextV1 { Description = "brown dog" } };

        StateDocumentRules.AuthorTextOf(document).ShouldBeNull();
        StateDocumentRules.AuthorTextOf(document with { AnalysisHold = null }).ShouldNotBeNull();
    }

    // ---- reconcile ----

    private static ListingStateV1 Doc(long version, bool? hold = null) => new()
    {
        SchemaVersion = 1,
        ListingId = ChainHarness.ListingId,
        Version = version,
        ChangedAt = ChainHarness.Now,
        Status = "Active",
        StatusSince = ChainHarness.Now,
        ListingType = "Lost",
        Species = "Dog",
        OccurredOn = new DateOnly(2026, 10, 19),
        PublicLocation = new ListingStatePointV1(54.7, 25.3),
        AuthorRef = new string('a', 64),
        Photos = [.. Enumerable.Range(1, 2).Select(number => new ListingStatePhotoV1(ChainHarness.PhotoId(number), number - 1, StateDocumentRules.PhotoBlobName(ChainHarness.ListingId, ChainHarness.PhotoId(number))))],
        AnalysisHold = hold,
    };

    private ReconcileListingHandler Reconcile(ListingStateV1 document)
    {
        var reader = new Mock<IListingStateReader>();
        reader.Setup(r => r.ReadAsync(_name, It.IsAny<CancellationToken>())).ReturnsAsync(new StateDocumentRead(StateReadStatus.Read, document));
        var results = new Mock<IAiResultsWriter>();
        results.Setup(r => r.DeleteResultsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var marker = new Mock<IMaintenanceMarker>();
        marker.Setup(m => m.SetNextDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        return new ReconcileListingHandler(reader.Object, _h.Repo, _h.Repo, results.Object, marker.Object, _h.Runner, _h.MatchRepo, _h.Projector, _h.EraserFor(results.Object), _h.ErasureGuard, new FakeLogger<ReconcileListingHandler>());
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S1")]
    public async Task Reconcile_StoresTheFlag_AndClearsAuthorText()
    {
        var stored = Seed(2, _text);

        await Reconcile(Doc(5, hold: true) with { AuthorText = new ListingStateAuthorTextV1 { Description = "brown dog" } }).HandleAsync(_name, Ct);

        stored.AnalysisHeld.ShouldBeTrue();
        stored.AuthorText.ShouldBeNull();
        NoCallsOfAnyKind();
        stored.AnalysisState.ShouldBe(AnalysisState.Held);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S3")]
    public async Task Reconcile_TwoHoldDocuments_SecondNotNewer_NoWrite()
    {
        var stored = Seed(2);
        await Reconcile(Doc(5, hold: true)).HandleAsync(_name, Ct);
        var written = _h.Written.Count;

        await Reconcile(Doc(5, hold: true)).HandleAsync(_name, Ct);

        stored.AnalysisHeld.ShouldBeTrue();
        stored.SourceVersion.ShouldBe(5);
        _h.Written.Count.ShouldBe(written);
        NoCallsOfAnyKind();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S2")]
    public async Task Reconcile_HoldFlagFlipOnNewerVersion_Applied()
    {
        var stored = Seed(2);
        await Reconcile(Doc(5, hold: true)).HandleAsync(_name, Ct);
        NoCallsOfAnyKind();

        await Reconcile(Doc(6)).HandleAsync(_name, Ct);

        stored.AnalysisHeld.ShouldBeFalse();
        _h.Calls.ShouldBe(2);
        stored.AnalysisState.ShouldBe(AnalysisState.Analysed);
    }

    [Fact]
    [Trait("AC", "FEAT-017/NFR-Compat")]
    public async Task NoHold_Document_BehavesAsToday()
    {
        var stored = Seed(2);

        await Reconcile(Doc(5)).HandleAsync(_name, Ct);

        stored.AnalysisHeld.ShouldBeFalse();
        _h.Calls.ShouldBe(2);
        stored.AnalysisState.ShouldBe(AnalysisState.Analysed);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S6")]
    public async Task Held_DailyMaintenance_DoesNotPickUpHeldPendingPhotos()
    {
        var listing = Seed(2);
        listing.SetAnalysisHold(true);
        await _h.RunAsync();

        (await _h.Repo.GetResumableAsync(_h.Time.GetUtcNow(), Ct)).ShouldBeEmpty();
        (await _h.Repo.GetNextDueAsync(Ct)).ShouldBeNull();

        listing.SetAnalysisHold(false);
        (await _h.Repo.GetResumableAsync(_h.Time.GetUtcNow(), Ct)).ShouldBe([listing.ListingId]);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S6")]
    public async Task ResultProjector_Held_WritesStateHeldAndEmptyMatches()
    {
        var listing = Seed(1);
        listing.SetAnalysisHold(true);

        await _h.RunAsync();

        var document = _h.Written.ShouldHaveSingleItem();
        document.AnalysisState.ShouldBe("Held");
        document.Matches.ShouldBeEmpty();
        document.ModelId.ShouldBeNull();
    }
}
