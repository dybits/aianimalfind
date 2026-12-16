using System.Text.Json;
using Main.Application.Abstractions;
using Main.Application.Listings.ChipMatching;
using Main.Application.Listings.Matches;
using Main.Application.Observability;
using Main.Application.Results;
using Main.Domain.Listings;
using Main.Infrastructure.Persistence;
using Main.UnitTests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Moq;

namespace Main.UnitTests.Application;

/// <summary>FEAT-017 T27: the AI suggestions in the matches of a listing, the staff view and the dismissal of a suggestion.</summary>
public sealed class VectorMatchesTests : IDisposable
{
    private readonly TestMeterFactory _meters = new();
    private readonly Mock<IListingQueries> _queries = new();
    private readonly Mock<IChipMatchQueries> _chip = new();
    private readonly Mock<IAiResultsReader> _results = new();
    private readonly Mock<IMatchSeen> _seen = new();
    private readonly Mock<IMatchDismissals> _dismissals = new();
    private readonly Mock<IUnitOfWork> _unitOfWork = new();
    private readonly Listing _own = ManageListingFixture.StoredListing(ListingType.Lost, photos: 1, chip: "981020000123456");

    public VectorMatchesTests()
    {
        _chip.Setup(c => c.FindDismissedForListingAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _queries.Setup(q => q.GetPublicAsync(_own.Id, It.IsAny<CancellationToken>())).ReturnsAsync(ManageListingFixture.RowOf(_own));
        _chip.Setup(c => c.FindForListingAsync(_own.Id, 5, It.IsAny<CancellationToken>())).ReturnsAsync(ChipCounterpartRows.Empty);
        _chip.Setup(c => c.FindForStaffAsync(_own.Id, 5, It.IsAny<CancellationToken>())).ReturnsAsync(ChipCounterpartRows.Empty);
        _chip.Setup(c => c.FilterLiveChipMatchesAsync(_own.Id, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HashSet<Guid>());
        _chip.Setup(c => c.GetCounterpartCardsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, ListingType _, Guid _, CancellationToken _) => [.. ids.Select(id => Card(id))]);
        _dismissals.Setup(d => d.GetDismissedAsync(_own.Id, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HashSet<Guid>());
        _seen.Setup(s => s.MarkSeenAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _unitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>((operation, token) => operation(token));
        _unitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _unitOfWork.Setup(u => u.AcquireUserQuotaLockAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _dismissals.Setup(d => d.AddAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
    }

    public void Dispose() => _meters.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private MainMetrics Metrics => field ??= new MainMetrics(_meters);

    private static ChipCounterpartRow Card(Guid id) =>
        new(id, "Found cat - Antakalnis", ListingType.Found, Species.Cat, new DateOnly(2026, 10, 15), "Antakalnis", 54.7, 25.3, Guid.NewGuid(), null);

    private static AiMatchItem Item(Guid id, double score = 0.8, string band = "Under1Km", int days = 2, params string[] reasons) =>
        new(id, score, band, days, reasons.Length == 0 ? ["SameSpecies", "Nearby"] : reasons);

    private void Document(params AiMatchItem[] items) =>
        _results.Setup(r => r.ReadMatchesAsync(_own.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AiResultsRead(AiResultsStatus.Read, new AiMatchesDocument("Analysed", null, [.. items])));

    private GetListingMatchesHandler Handler() => new(
        _queries.Object, _chip.Object, _results.Object, _seen.Object, _dismissals.Object, MatchContactStubs.NoConfirmations(), MatchContactStubs.NoRequests(), Options.Create(new Main.Application.ContactRequests.ContactRequestsOptions()), Options.Create(new ChipMatchingOptions()), Options.Create(new MatchDisplayOptions()), TimeProvider.System, Metrics, new FakeLogger<GetListingMatchesHandler>());

    private GetStaffMatchesHandler StaffHandler() => new(
        _queries.Object, _chip.Object, _results.Object, Options.Create(new ChipMatchingOptions()), Options.Create(new MatchDisplayOptions()), Metrics, new FakeLogger<GetStaffMatchesHandler>());

    private DismissMatchHandler DismissHandler() => new(
        _queries.Object,
        _chip.Object,
        _dismissals.Object,
        MatchContactStubs.NoConfirmations(),
        _results.Object,
        new ChipFanOut(_chip.Object, Mock.Of<IOutbox>(), Mock.Of<IAiSignals>(), Options.Create(new ChipMatchingOptions()), Metrics, new FakeLogger<ChipFanOut>()),
        _unitOfWork.Object,
        Mock.Of<IListingStateSignal>(),
        TimeProvider.System,
        Metrics,
        new FakeLogger<DismissMatchHandler>());

    private async Task<ListingMatchesView> Read() => (await Handler().HandleAsync(ListingBuilder.AuthorId, _own.Id, 0, Ct)).Value;

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S6")]
    [Trait("AC", "FEAT-017/US-11/S1")]
    public async Task Vector_ClosedOrDeletedCounterparts_Vanish()
    {
        var alive = Guid.NewGuid();
        var gone = Guid.NewGuid();
        Document(Item(alive), Item(gone, 0.9));
        _chip.Setup(c => c.GetCounterpartCardsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([Card(alive)]);

        var view = await Read();

        view.Items.Select(i => i.ListingId).ShouldBe([alive]);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-4/S5")]
    public async Task Vector_ChipDuplicate_ShownOnceAsChip()
    {
        var duplicate = Guid.NewGuid();
        var other = Guid.NewGuid();
        Document(Item(duplicate, 0.95), Item(other, 0.7));
        _chip.Setup(c => c.FilterLiveChipMatchesAsync(_own.Id, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HashSet<Guid> { duplicate });
        _chip.Setup(c => c.FindForListingAsync(_own.Id, 5, It.IsAny<CancellationToken>())).ReturnsAsync(new ChipCounterpartRows([Card(duplicate)], false));

        var view = await Read();

        view.ChipItems.Select(i => i.ListingId).ShouldBe([duplicate]);
        view.Items.Select(i => i.ListingId).ShouldBe([other]);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S2")]
    public async Task Vector_Dismissed_Hidden()
    {
        var dismissed = Guid.NewGuid();
        var other = Guid.NewGuid();
        Document(Item(dismissed, 0.95), Item(other, 0.7));
        _dismissals.Setup(d => d.GetDismissedAsync(_own.Id, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HashSet<Guid> { dismissed });

        (await Read()).Items.Select(i => i.ListingId).ShouldBe([other]);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-10/S1")]
    public async Task Vector_ManyEntries_ShownBestFirst_UpToMaxItems()
    {
        var ids = Enumerable.Range(0, 15).Select(_ => Guid.NewGuid()).ToList();
        Document([.. ids.Select((id, i) => Item(id, 0.5 + (i * 0.02)))]);

        var view = await Read();

        view.Items.Count.ShouldBe(15);
        view.Items[0].ListingId.ShouldBe(ids[14]);
        view.Items.Select(i => i.ScorePercent).ShouldBe(view.Items.Select(i => i.ScorePercent).OrderByDescending(p => p));
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-10/S1")]
    public void Vector_DocumentEntries_AreCappedAtTheHighestMaxStored()
    {
        // S-1 (FEAT-022): the counterpart lookup never takes more than the highest accepted Matching:MaxStored entries of one document.
        VectorMatches.MaxDocumentEntries.ShouldBe(100);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S1")]
    public async Task Vector_UnknownReasonOrBand_Dropped()
    {
        var ok = Guid.NewGuid();
        Document(Item(ok), Item(Guid.NewGuid(), reasons: ["Telepathy"]), Item(Guid.NewGuid(), band: "Nearby"), Item(Guid.NewGuid(), score: 1.5));

        (await Read()).Items.Select(i => i.ListingId).ShouldBe([ok]);
    }

    [Theory]
    [Trait("AC", "FEAT-017/US-10/S1")]
    [InlineData(0.824, 82)]
    [InlineData(0.825, 83)]
    [InlineData(1.0, 100)]
    [InlineData(0.5, 50)]
    public async Task Vector_Percent_Rounded(double score, int percent)
    {
        Document(Item(Guid.NewGuid(), score));

        var item = (await Read()).Items.Single();

        item.ScorePercent.ShouldBe(percent);
        item.Kind.ShouldBe(MatchKind.Vector);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S1")]
    public async Task Vector_DocumentOlderThanStatus_StillFilteredByLiveStatus()
    {
        // The document names a listing that was closed after the document was written: Main's own query says it is not Active, so it is not shown.
        var closed = Guid.NewGuid();
        Document(Item(closed));
        _chip.Setup(c => c.GetCounterpartCardsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);

        (await Read()).Items.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-4/S4")]
    public async Task Vector_MatchedListingWithoutVectorNeverAppears()
    {
        // Main never invents a suggestion: with no entry in the document there is none.
        Document();

        var view = await Read();

        view.Items.ShouldBeEmpty();
        _chip.Verify(c => c.GetCounterpartCardsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-7/S3")]
    public async Task Vector_Cards_NeverCarryChipExactPointOrAuthor()
    {
        Document(Item(Guid.NewGuid()));

        var json = JsonSerializer.Serialize(await Read());

        json.ShouldNotContain("981020000123456");
        json.ShouldNotContain(ListingBuilder.AuthorId.ToString());
        typeof(MatchCardView).GetProperties().Select(p => p.Name).ShouldNotContain(n => n.Contains("Chip", StringComparison.Ordinal) || n.Contains("Author", StringComparison.Ordinal));
    }

    // ---- dismissal ----

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S2")]
    public async Task Dismiss_VectorCounterpartInDocument_Stored_NoSignal()
    {
        var suggested = Guid.NewGuid();
        Document(Item(suggested));
        _chip.Setup(c => c.IsLiveChipMatchAsync(_own.Id, suggested, It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var result = await DismissHandler().HandleAsync(ListingBuilder.AuthorId, _own.Id, suggested, Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        _dismissals.Verify(d => d.AddAsync(_own.Id, suggested, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S3")]
    public async Task Dismiss_NotInDocumentNotChip_MatchNotFound()
    {
        Document(Item(Guid.NewGuid()));
        var stranger = Guid.NewGuid();
        _chip.Setup(c => c.IsLiveChipMatchAsync(_own.Id, stranger, It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var result = await DismissHandler().HandleAsync(ListingBuilder.AuthorId, _own.Id, stranger, Ct);

        result.Status.ShouldBe(ResultStatus.NotFound);
        result.Code.ShouldBe(ResultCodes.MatchNotFound);
        _dismissals.Verify(d => d.AddAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S3")]
    public async Task Dismiss_UnreadableDocumentAndNotChip_MatchNotFound()
    {
        _results.Setup(r => r.ReadMatchesAsync(_own.Id, It.IsAny<CancellationToken>())).ReturnsAsync(AiResultsRead.Unreadable);
        var other = Guid.NewGuid();
        _chip.Setup(c => c.IsLiveChipMatchAsync(_own.Id, other, It.IsAny<CancellationToken>())).ReturnsAsync(false);

        (await DismissHandler().HandleAsync(ListingBuilder.AuthorId, _own.Id, other, Ct)).Code.ShouldBe(ResultCodes.MatchNotFound);
    }

    // ---- staff ----

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S4")]
    public async Task Staff_AnyStatus_NoSeenNoDismissalFilter()
    {
        var closed = ManageListingFixture.StoredListing(ListingType.Lost, photos: 1, chip: "981020000123456");
        closed.Close(CloseReason.Reunited, ListingBuilder.Now);
        _queries.Setup(q => q.GetPublicAsync(closed.Id, It.IsAny<CancellationToken>())).ReturnsAsync(ManageListingFixture.RowOf(closed));
        var counterpart = Guid.NewGuid();
        _chip.Setup(c => c.FindForStaffAsync(closed.Id, 5, It.IsAny<CancellationToken>())).ReturnsAsync(new ChipCounterpartRows([Card(counterpart)], false));
        _chip.Setup(c => c.FilterLiveChipMatchesAsync(closed.Id, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HashSet<Guid>());
        _results.Setup(r => r.ReadMatchesAsync(closed.Id, It.IsAny<CancellationToken>())).ReturnsAsync(AiResultsRead.NotFound);

        var result = await StaffHandler().HandleAsync(closed.Id, Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.ChipItems.Single().ListingId.ShouldBe(counterpart);
        _seen.Verify(s => s.MarkSeenAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        _dismissals.Verify(d => d.GetDismissedAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
        _chip.Verify(c => c.FindForListingAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S4")]
    public async Task Staff_ShowsAiSuggestionsEvenWhenTheAuthorDismissedThem()
    {
        var dismissedByAuthor = Guid.NewGuid();
        Document(Item(dismissedByAuthor));

        var view = (await StaffHandler().HandleAsync(_own.Id, Ct)).Value;

        view.Items.Select(i => i.ListingId).ShouldBe([dismissedByAuthor]);
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S12")]
    public async Task Staff_SeeEveryPairFromFivePercentAtOnce_BestFirst_NoRevealFields()
    {
        var ids = Enumerable.Range(0, 6).Select(_ => Guid.NewGuid()).ToList();
        Document(Item(ids[0], 0.07), Item(ids[1], 0.85), Item(ids[2], 0.049), Item(ids[3], 0.15), Item(ids[4], 0.40), Item(ids[5], 0.25));

        var view = (await StaffHandler().HandleAsync(_own.Id, Ct)).Value;

        view.Items.Select(i => i.ScorePercent).ShouldBe([85, 40, 25, 15, 7]);
        (view.ShownTier, view.HiddenCount, view.NextTier).ShouldBe((3, 0, null));
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S4")]
    public async Task Staff_UnknownOrDeleted_NotFound()
    {
        var deleted = ManageListingFixture.StoredListing(chip: "981020000123456");
        deleted.Delete(ListingBuilder.Now);
        _queries.Setup(q => q.GetPublicAsync(deleted.Id, It.IsAny<CancellationToken>())).ReturnsAsync(ManageListingFixture.RowOf(deleted));
        var unknown = Guid.NewGuid();
        _queries.Setup(q => q.GetPublicAsync(unknown, It.IsAny<CancellationToken>())).ReturnsAsync((PublicListingRow?)null);

        (await StaffHandler().HandleAsync(deleted.Id, Ct)).Status.ShouldBe(ResultStatus.NotFound);
        (await StaffHandler().HandleAsync(unknown, Ct)).Status.ShouldBe(ResultStatus.NotFound);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-7/S3")]
    public async Task Staff_Response_NeverHasChip()
    {
        _chip.Setup(c => c.FindForStaffAsync(_own.Id, 5, It.IsAny<CancellationToken>())).ReturnsAsync(new ChipCounterpartRows([Card(Guid.NewGuid())], false));
        Document(Item(Guid.NewGuid()));

        JsonSerializer.Serialize((await StaffHandler().HandleAsync(_own.Id, Ct)).Value).ShouldNotContain("981020000123456");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S6")]
    public async Task Vector_AsksForOppositeTypeAndAnotherAuthor_OfTheOwnListing()
    {
        Document(Item(Guid.NewGuid()));

        await Read();

        _chip.Verify(c => c.GetCounterpartCardsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), ListingType.Lost, ListingBuilder.AuthorId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S6")]
    public async Task Staff_AsksForOppositeTypeAndAnotherAuthor_Too()
    {
        Document(Item(Guid.NewGuid()));

        await StaffHandler().HandleAsync(_own.Id, Ct);

        _chip.Verify(c => c.GetCounterpartCardsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), ListingType.Lost, ListingBuilder.AuthorId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S6")]
    public async Task Vector_EntryOfTheSameTypeOrTheSameAuthor_IsDropped_NormalEntryStays()
    {
        // The port answers only what the query lets through; a same-type or same-author entry is simply not among the cards.
        var good = Guid.NewGuid();
        var sameType = Guid.NewGuid();
        var sameAuthor = Guid.NewGuid();
        Document(Item(good, 0.9), Item(sameType, 0.95), Item(sameAuthor, 0.97));
        _chip.Setup(c => c.GetCounterpartCardsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([Card(good)]);

        (await Read()).Items.Select(i => i.ListingId).ShouldBe([good]);
    }

    // ---- query shapes ----

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S6")]
    public void CardsQuery_FiltersActiveNotDeleted_SelectsNoChipAndNoExactPoint()
    {
        using var db = new DesignTimeMainDbContextFactory().CreateDbContext([]);

        var sql = new EfChipMatchQueries(db, Options.Create(new ChipMatchingOptions())).CardsQuery([Guid.NewGuid(), Guid.NewGuid()], ListingType.Lost, Guid.NewGuid()).ToQueryString();

        sql.ShouldContain("[l].[Status] = CAST(1 AS tinyint)");
        sql.ShouldContain("[l].[IsDeleted] = CAST(0 AS bit)");
        sql.ShouldContain("[l].[Type] <> @ownType");
        sql.ShouldContain("[l].[AuthorId] <> @ownAuthorId");
        sql.ShouldContain("[l].[Id] IN (");
        var select = sql[sql.IndexOf("SELECT", StringComparison.Ordinal)..sql.IndexOf("FROM [main].[Listings]", StringComparison.Ordinal)];
        select.ShouldNotContain("ChipNumber");
        select.ShouldNotContain("[l].[Location]");
        select.ShouldNotContain("AuthorId");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S4")]
    public void StaffCounterparts_HaveNoDismissalFilter()
    {
        using var db = new DesignTimeMainDbContextFactory().CreateDbContext([]);
        var queries = new EfChipMatchQueries(db, Options.Create(new ChipMatchingOptions()));

        queries.Counterparts(Guid.NewGuid(), includeDismissed: true).ToQueryString().ShouldNotContain("MatchDismissals");
        queries.Counterparts(Guid.NewGuid()).ToQueryString().ShouldContain("MatchDismissals");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S5")]
    public void Constants_EqualTheContractLists()
    {
        MatchReasons.All.ShouldBe(AIAnimalFind.Contracts.Ai.MatchReasonCodes.All);
        DistanceBands.All.ShouldBe(AIAnimalFind.Contracts.Ai.MatchDistanceBands.All);
    }

    // ---- FEAT-035: the removed matches (dismissedItems)

    private void Dismissals(params Guid[] ids) =>
        _dismissals.Setup(d => d.GetDismissedAsync(_own.Id, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, IReadOnlyCollection<Guid> asked, CancellationToken _) => asked.Where(ids.Contains).ToHashSet());

    private void DismissedChip(params Guid[] ids) =>
        _chip.Setup(c => c.FindDismissedForListingAsync(_own.Id, It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([.. ids.Select(Card)]);

    [Theory]
    [Trait("AC", "FEAT-035/US-4")]
    [InlineData(0)]
    [InlineData(3)]
    public async Task Dismissed_ChipFirst_ThenAiByScore_WhateverTheTier_WithoutContact_AndNotCounted(int tier)
    {
        var chip = Guid.NewGuid();
        var strong = Guid.NewGuid();
        var weak = Guid.NewGuid();
        var belowFloor = Guid.NewGuid();
        var shown = Guid.NewGuid();
        Document(Item(weak, 0.12), Item(strong, 0.95), Item(belowFloor, 0.03), Item(shown, 0.7));
        Dismissals(strong, weak, belowFloor);
        DismissedChip(chip);

        var view = (await Handler().HandleAsync(ListingBuilder.AuthorId, _own.Id, tier, Ct)).Value;

        view.DismissedItems.ShouldNotBeNull().Select(card => card.ListingId).ShouldBe([chip, strong, weak]);
        view.DismissedItems[0].Kind.ShouldBe(MatchKind.Chip);
        view.DismissedItems[1].ScorePercent.ShouldBe(95);
        view.DismissedItems.ShouldAllBe(card => card.Contact == null);
        view.Items.Select(card => card.ListingId).ShouldBe([shown]);
        view.HiddenCount.ShouldBe(0);
        view.MoreChipMatches.ShouldBe(0);
        view.ChipItems.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-4")]
    public async Task Dismissed_ACounterpartInBothLists_IsListedOnce_AsChip()
    {
        var both = Guid.NewGuid();
        Document(Item(both, 0.9));
        Dismissals(both);
        DismissedChip(both);

        var view = (await Handler().HandleAsync(ListingBuilder.AuthorId, _own.Id, 0, Ct)).Value;

        view.DismissedItems.ShouldNotBeNull().Select(card => (card.ListingId, card.Kind)).ShouldBe([(both, MatchKind.Chip)]);
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-4")]
    public async Task Dismissed_ClosedOrDeletedCounterpart_IsLeftOut_ItCannotBePutBackToAnything()
    {
        var alive = Guid.NewGuid();
        var closed = Guid.NewGuid();
        Document(Item(alive, 0.9), Item(closed, 0.8));
        Dismissals(alive, closed);
        _chip.Setup(c => c.GetCounterpartCardsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([Card(alive)]);

        var view = (await Handler().HandleAsync(ListingBuilder.AuthorId, _own.Id, 0, Ct)).Value;

        view.DismissedItems.ShouldNotBeNull().Select(card => card.ListingId).ShouldBe([alive]);
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-4")]
    public async Task Dismissed_AreCappedAtMaxItemsInTotal_ChipFirst()
    {
        var chip = Guid.NewGuid();
        var ai = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToList();
        Document([.. ai.Select((id, i) => Item(id, 0.9 - (i * 0.05)))]);
        Dismissals([.. ai]);
        DismissedChip(chip);
        var handler = new GetListingMatchesHandler(
            _queries.Object, _chip.Object, _results.Object, _seen.Object, _dismissals.Object, MatchContactStubs.NoConfirmations(), MatchContactStubs.NoRequests(), Options.Create(new Main.Application.ContactRequests.ContactRequestsOptions()), Options.Create(new ChipMatchingOptions()), Options.Create(new MatchDisplayOptions { MaxItems = 3 }), TimeProvider.System, Metrics, new FakeLogger<GetListingMatchesHandler>());

        var view = (await handler.HandleAsync(ListingBuilder.AuthorId, _own.Id, 0, Ct)).Value;

        view.DismissedItems.ShouldNotBeNull().Select(card => card.ListingId).ShouldBe([chip, ai[0], ai[1]]);
        _chip.Verify(c => c.FindDismissedForListingAsync(_own.Id, 3, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-4")]
    public async Task Dismissed_WithAnUnreadableDocument_AreTheChipOnes_AndEmptyWhenThereAreNone()
    {
        var chip = Guid.NewGuid();
        _results.Setup(r => r.ReadMatchesAsync(_own.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new AiResultsRead(AiResultsStatus.Unreadable, null));
        DismissedChip(chip);

        (await Handler().HandleAsync(ListingBuilder.AuthorId, _own.Id, 0, Ct)).Value.DismissedItems.ShouldNotBeNull().Select(card => card.ListingId).ShouldBe([chip]);

        DismissedChip();
        (await Handler().HandleAsync(ListingBuilder.AuthorId, _own.Id, 0, Ct)).Value.DismissedItems.ShouldNotBeNull().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-4")]
    public async Task Dismissed_AreNotPartOfTheStaffView_AndTheStaffHandlerNeverAsksForThem()
    {
        var dismissed = Guid.NewGuid();
        Document(Item(dismissed, 0.9));
        Dismissals(dismissed);

        var view = (await StaffHandler().HandleAsync(_own.Id, Ct)).Value;

        view.DismissedItems.ShouldBeNull();
        _chip.Verify(c => c.FindDismissedForListingAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
