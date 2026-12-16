using Main.Application.Abstractions;
using Main.Application.ContactRequests;
using Main.Application.Listings.ChipMatching;
using Main.Application.Listings.Matches;
using Main.Application.Observability;
using Main.Application.Results;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Matches;

/// <summary>FEAT-031 US-1: a listing without a photo reports <c>NoPhoto</c> and Main never reads the AI result document for it.</summary>
public sealed class NoPhotoMatchesTests : IDisposable
{
    private static readonly Guid _chipCounterpart = Guid.Parse("44444444-0000-0000-0000-000000000001");
    private static readonly Guid _aiCounterpart = Guid.Parse("44444444-0000-0000-0000-000000000002");

    private readonly TestMeterFactory _meters = new();
    private readonly Mock<IListingQueries> _queries = new();
    private readonly Mock<IChipMatchQueries> _chip = new();
    private readonly Mock<IAiResultsReader> _results = new();
    private readonly Mock<IMatchSeen> _seen = new();
    private readonly Mock<IMatchDismissals> _dismissals = new();

    public NoPhotoMatchesTests()
    {
        _chip.Setup(c => c.FindDismissedForListingAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _chip.Setup(c => c.FindForListingAsync(It.IsAny<Guid>(), 5, It.IsAny<CancellationToken>())).ReturnsAsync(ChipCounterpartRows.Empty);
        _chip.Setup(c => c.FindForStaffAsync(It.IsAny<Guid>(), 5, It.IsAny<CancellationToken>())).ReturnsAsync(ChipCounterpartRows.Empty);
        _chip.Setup(c => c.FilterLiveChipMatchesAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HashSet<Guid>());
        _chip.Setup(c => c.GetCounterpartCardsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, ListingType _, Guid _, CancellationToken _) => [.. ids.Select(Card)]);
        _results.Setup(r => r.ReadMatchesAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AiResultsRead(AiResultsStatus.Read, new AiMatchesDocument("Analysed", "a notice", [new AiMatchItem(_aiCounterpart, 0.85, "Under1Km", 2, ["SameSpecies"])])));
        _dismissals.Setup(d => d.GetDismissedAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HashSet<Guid>());
        _seen.Setup(s => s.MarkSeenAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
    }

    public void Dispose() => _meters.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private MainMetrics Metrics => field ??= new MainMetrics(_meters);

    private static ChipCounterpartRow Card(Guid id) =>
        new(id, "Found cat - Antakalnis", ListingType.Found, Species.Cat, new DateOnly(2026, 10, 15), "Antakalnis", 54.7, 25.3, Guid.NewGuid(), null);

    private Listing Given(int photos, ListingStatus? status = null)
    {
        var listing = ManageListingFixture.StoredListing(ListingType.Lost, photos);
        var row = ManageListingFixture.RowOf(listing);
        _queries.Setup(q => q.GetPublicAsync(listing.Id, It.IsAny<CancellationToken>())).ReturnsAsync(status is null ? row : row with { Status = status.Value });
        return listing;
    }

    private void WithChipMatch()
    {
        _chip.Setup(c => c.FindForListingAsync(It.IsAny<Guid>(), 5, It.IsAny<CancellationToken>())).ReturnsAsync(new ChipCounterpartRows([Card(_chipCounterpart)], false));
        _chip.Setup(c => c.FindForStaffAsync(It.IsAny<Guid>(), 5, It.IsAny<CancellationToken>())).ReturnsAsync(new ChipCounterpartRows([Card(_chipCounterpart)], false));
    }

    private GetListingMatchesHandler Author() => new(
        _queries.Object, _chip.Object, _results.Object, _seen.Object, _dismissals.Object, MatchContactStubs.NoConfirmations(), MatchContactStubs.NoRequests(),
        Options.Create(new ContactRequestsOptions()), Options.Create(new ChipMatchingOptions()), Options.Create(new MatchDisplayOptions()), new FakeTimeProvider(ListingBuilder.Now), Metrics, new FakeLogger<GetListingMatchesHandler>());

    private GetStaffMatchesHandler Staff() => new(
        _queries.Object, _chip.Object, _results.Object, Options.Create(new ChipMatchingOptions()), Options.Create(new MatchDisplayOptions()), Metrics, new FakeLogger<GetStaffMatchesHandler>());

    [Fact]
    [Trait("AC", "FEAT-031/US-1/S1")]
    public async Task Author_NoPhoto_IsNoPhoto_NoAiRead_NoAiItems()
    {
        var listing = Given(photos: 0);

        var view = (await Author().HandleAsync(ListingBuilder.AuthorId, listing.Id, 0, Ct)).Value;

        view.AnalysisState.ShouldBe("NoPhoto");
        view.Items.ShouldBeEmpty();
        view.HiddenCount.ShouldBe(0);
        view.NextTier.ShouldBeNull();
        view.Notice.ShouldBeNull();
        _results.Verify(r => r.ReadMatchesAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _seen.Verify(s => s.MarkSeenAsync(listing.Id, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-031/US-1/S2")]
    public async Task Author_NoPhoto_WithAChipMatch_StillReturnsTheChipCard()
    {
        var listing = Given(photos: 0);
        WithChipMatch();

        var view = (await Author().HandleAsync(ListingBuilder.AuthorId, listing.Id, 0, Ct)).Value;

        view.AnalysisState.ShouldBe("NoPhoto");
        view.ChipItems.ShouldHaveSingleItem().ListingId.ShouldBe(_chipCounterpart);
        view.Items.ShouldBeEmpty();
        _results.Verify(r => r.ReadMatchesAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-031/US-1/S3")]
    public async Task Author_WithAPhoto_ReadsTheDocumentAsBefore()
    {
        var listing = Given(photos: 1);

        var view = (await Author().HandleAsync(ListingBuilder.AuthorId, listing.Id, 0, Ct)).Value;

        view.AnalysisState.ShouldBe("Analysed");
        view.Items.ShouldHaveSingleItem().ListingId.ShouldBe(_aiCounterpart);
        _results.Verify(r => r.ReadMatchesAsync(listing.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-031/US-1/S1")]
    public async Task Author_NotTheOwner_IsNotFound_NoStateLeak()
    {
        var listing = Given(photos: 0);

        var result = await Author().HandleAsync(Guid.NewGuid(), listing.Id, 0, Ct);

        result.Status.ShouldBe(ResultStatus.NotFound);
        _results.Verify(r => r.ReadMatchesAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-031/US-1/S1")]
    public async Task Author_NoPhoto_ButNotActive_IsConflict()
    {
        var listing = Given(photos: 0, ListingStatus.Closed);

        var result = await Author().HandleAsync(ListingBuilder.AuthorId, listing.Id, 0, Ct);

        result.Status.ShouldBe(ResultStatus.Conflict);
    }

    [Fact]
    [Trait("AC", "FEAT-031/US-1/S4")]
    public async Task Staff_NoPhoto_IsNoPhoto_NoAiRead_ChipItemsKept()
    {
        var listing = Given(photos: 0);
        WithChipMatch();

        var view = (await Staff().HandleAsync(listing.Id, Ct)).Value;

        view.AnalysisState.ShouldBe("NoPhoto");
        view.Items.ShouldBeEmpty();
        view.ChipItems.ShouldHaveSingleItem().ListingId.ShouldBe(_chipCounterpart);
        _results.Verify(r => r.ReadMatchesAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-031/US-1/S3")]
    public async Task Staff_WithAPhoto_ReadsTheDocument()
    {
        var listing = Given(photos: 2);

        var view = (await Staff().HandleAsync(listing.Id, Ct)).Value;

        view.AnalysisState.ShouldBe("Analysed");
        _results.Verify(r => r.ReadMatchesAsync(listing.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-031/US-1/S1")]
    public async Task Staff_UnknownListing_IsNotFound()
    {
        _queries.Setup(q => q.GetPublicAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((PublicListingRow?)null);

        var result = await Staff().HandleAsync(Guid.NewGuid(), Ct);

        result.Status.ShouldBe(ResultStatus.NotFound);
    }
}
