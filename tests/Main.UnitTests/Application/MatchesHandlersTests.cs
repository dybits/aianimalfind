using System.Text.Json;
using Main.Application.Abstractions;
using Main.Application.ContactRequests;
using Main.Application.Listings.ChipMatching;
using Main.Application.Listings.Matches;
using Main.Application.Observability;
using Main.Application.Results;
using Main.Domain;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Application;

/// <summary>FEAT-017 T10: chip matches, the matches list, dismissal and undo (Moq collaborators, called as methods).</summary>
public sealed class MatchesHandlersTests : IDisposable
{
    private const string Chip = "981020000123456";

    private static readonly Guid _stranger = Guid.Parse("99999999-9999-9999-9999-999999999999");

    private readonly TestMeterFactory _meters = new();
    private readonly Mock<IListingQueries> _queries = new(MockBehavior.Strict);
    private readonly Mock<IChipMatchQueries> _chip = new(MockBehavior.Strict);
    private readonly Mock<IAiResultsReader> _results = new(MockBehavior.Strict);
    private readonly Mock<IMatchSeen> _seen = new(MockBehavior.Strict);
    private readonly Mock<IMatchDismissals> _dismissals = new(MockBehavior.Strict);
    private readonly Mock<IMatchConfirmations> _confirmations = new();
    private readonly Mock<IContactRequestQueries> _contactQueries = new();
    private readonly Mock<IUnitOfWork> _unitOfWork = new(MockBehavior.Strict);
    private readonly Mock<IListingStateSignal> _signal = new();
    private readonly Mock<IOutbox> _outbox = new(MockBehavior.Strict);
    private readonly Mock<IAiSignals> _signals = new(MockBehavior.Strict);
    private readonly FakeTimeProvider _time = new(ListingBuilder.Now);
    private readonly FakeLogger<GetListingMatchesHandler> _logger = new();
    private readonly List<string> _journal = [];

    public MatchesHandlersTests()
    {
        _chip.Setup(c => c.FindDismissedForListingAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _confirmations.Setup(c => c.GetManyAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(new Dictionary<Guid, DateTimeOffset>());
        _contactQueries.Setup(q => q.GetMatchContactFactsAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTimeOffset>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, Main.Application.ContactRequests.MatchContactFacts>());
    }

    public void Dispose() => _meters.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private MainMetrics Metrics => field ??= new MainMetrics(_meters);

    private static IOptions<ChipMatchingOptions> Opts => Options.Create(new ChipMatchingOptions());

    private static IOptions<MatchDisplayOptions> DisplayOpts => Options.Create(new MatchDisplayOptions());

    private static Listing Own(ListingType type = ListingType.Lost, string? chip = Chip, Guid? author = null)
    {
        var listing = ManageListingFixture.StoredListing(type, photos: 1, authorId: author, chip: chip);
        return listing;
    }

    private void OwnRow(Listing listing) =>
        _queries.Setup(q => q.GetPublicAsync(listing.Id, It.IsAny<CancellationToken>())).ReturnsAsync(ManageListingFixture.RowOf(listing));

    private static ChipCounterpartRow Counterpart(Guid? id = null, double latitude = 54.7234, double longitude = 25.3321, int dayOffset = 2) =>
        new(id ?? Guid.NewGuid(), "Found cat - Antakalnis", ListingType.Found, Species.Cat, new DateOnly(2026, 10, 14).AddDays(dayOffset), "Antakalnis", latitude, longitude, Guid.NewGuid(), ListingBuilder.Now);

    private GetChipMatchesHandler ChipHandler() => new(_queries.Object, _chip.Object, _seen.Object, Opts, _time, Metrics, new FakeLogger<GetChipMatchesHandler>());

    private GetListingMatchesHandler MatchesHandler() => new(_queries.Object, _chip.Object, _results.Object, _seen.Object, _dismissals.Object, _confirmations.Object, _contactQueries.Object, Options.Create(new ContactRequestsOptions()), Opts, DisplayOpts, _time, Metrics, _logger);

    private DismissMatchHandler DismissHandler() => new(
        _queries.Object,
        _chip.Object,
        _dismissals.Object,
        _confirmations.Object,
        _results.Object,
        new ChipFanOut(_chip.Object, _outbox.Object, _signals.Object, Opts, Metrics, new FakeLogger<ChipFanOut>()),
        _unitOfWork.Object,
        _signal.Object,
        _time,
        Metrics,
        new FakeLogger<DismissMatchHandler>());

    private UndoDismissalHandler UndoHandler() => new(_queries.Object, _dismissals.Object, Metrics, new FakeLogger<UndoDismissalHandler>());

    private void Seen() => _seen.Setup(s => s.MarkSeenAsync(It.IsAny<Guid>(), ListingBuilder.Now, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

    private void Transaction() =>
        _unitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>(async (operation, token) =>
            {
                _journal.Add("begin");
                await operation(token);
                _journal.Add("commit");
            });

    // ---- chip matches ----

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S3")]
    [Trait("AC", "FEAT-017/US-5/S1")]
    public async Task Owner_ReceivesCards_NewestFirst()
    {
        var own = Own();
        OwnRow(own);
        var rows = new[] { Counterpart(), Counterpart(dayOffset: 5) };
        _chip.Setup(c => c.FindForListingAsync(own.Id, 5, It.IsAny<CancellationToken>())).ReturnsAsync(new ChipCounterpartRows(rows, false));
        Seen();

        var result = await ChipHandler().HandleAsync(ListingBuilder.AuthorId, own.Id, Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.Items.Select(i => i.ListingId).ShouldBe(rows.Select(r => r.Id));
        result.Value.MoreCount.ShouldBe(0);
        var card = result.Value.Items[0];
        card.Kind.ShouldBe(MatchKind.Chip);
        card.ScorePercent.ShouldBe(100);
        card.Reasons.ShouldBe(["SameMicrochip"]);
        card.DistanceBand.ShouldBe("Under1Km");
        card.DaysApart.ShouldBe(2);
        card.ThumbnailPhotoId.ShouldBe(rows[0].FirstPhotoId);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-5/S1")]
    public async Task MoreThanFive_ReturnsFiveAndMoreCount()
    {
        var own = Own();
        OwnRow(own);
        var five = Enumerable.Range(0, 5).Select(_ => Counterpart()).ToArray();
        _chip.Setup(c => c.FindForListingAsync(own.Id, 5, It.IsAny<CancellationToken>())).ReturnsAsync(new ChipCounterpartRows(five, true));
        _chip.Setup(c => c.CountMoreAsync(own.Id, 5, It.IsAny<CancellationToken>())).ReturnsAsync(3);
        Seen();

        var result = await ChipHandler().HandleAsync(ListingBuilder.AuthorId, own.Id, Ct);

        result.Value.Items.Count.ShouldBe(5);
        result.Value.MoreCount.ShouldBe(3);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-5/S2")]
    public async Task SameAuthorTwoListings_BothListed()
    {
        // The query excludes the own author; two listings of ANOTHER author are two cards (no collapsing by author).
        var own = Own();
        OwnRow(own);
        var rows = new[] { Counterpart(), Counterpart() };
        _chip.Setup(c => c.FindForListingAsync(own.Id, 5, It.IsAny<CancellationToken>())).ReturnsAsync(new ChipCounterpartRows(rows, false));
        Seen();

        (await ChipHandler().HandleAsync(ListingBuilder.AuthorId, own.Id, Ct)).Value.Items.Count.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-5/S3")]
    public async Task OwnType_NeverListed()
    {
        // The opposite-type rule is the query contract (EfChipMatchQueryTests pins it); the handler never asks for the own type.
        var own = Own(ListingType.Found);
        OwnRow(own);
        _chip.Setup(c => c.FindForListingAsync(own.Id, It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(ChipCounterpartRows.Empty);
        Seen();

        await ChipHandler().HandleAsync(ListingBuilder.AuthorId, own.Id, Ct);

        _chip.Verify(c => c.FindForRedirectAsync(It.IsAny<Guid>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S10")]
    [Trait("AC", "FEAT-017/US-4/S7")]
    public async Task Foreign_NotFound_SameAsUnknown()
    {
        var foreign = Own(author: _stranger);
        OwnRow(foreign);
        var unknownId = Guid.NewGuid();
        _queries.Setup(q => q.GetPublicAsync(unknownId, It.IsAny<CancellationToken>())).ReturnsAsync((PublicListingRow?)null);

        var asForeign = await ChipHandler().HandleAsync(ListingBuilder.AuthorId, foreign.Id, Ct);
        var asUnknown = await ChipHandler().HandleAsync(ListingBuilder.AuthorId, unknownId, Ct);

        asForeign.Status.ShouldBe(ResultStatus.NotFound);
        asUnknown.Status.ShouldBe(ResultStatus.NotFound);
        asForeign.Code.ShouldBe(ResultCodes.ListingNotFound);
        asUnknown.Code.ShouldBe(asForeign.Code);
        _chip.VerifyNoOtherCalls();
        _seen.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S10")]
    public async Task Deleted_NotFound()
    {
        var own = Own();
        own.Delete(ListingBuilder.Now);
        OwnRow(own);

        (await ChipHandler().HandleAsync(ListingBuilder.AuthorId, own.Id, Ct)).Status.ShouldBe(ResultStatus.NotFound);
    }

    [Theory]
    [Trait("AC", "FEAT-017/US-2/S9")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OwnClosedOrRemoved_Conflict(bool removed)
    {
        var own = Own();
        if (removed)
        {
            own.Remove("spam", ListingBuilder.Now);
        }
        else
        {
            own.Close(CloseReason.Reunited, ListingBuilder.Now);
        }

        OwnRow(own);

        var result = await ChipHandler().HandleAsync(ListingBuilder.AuthorId, own.Id, Ct);

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(DomainErrorCodes.ListingNotActive);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S9")]
    public async Task EmptyList_ReturnsEmpty_ForTheRedirectRule()
    {
        var own = Own();
        OwnRow(own);
        _chip.Setup(c => c.FindForListingAsync(own.Id, 5, It.IsAny<CancellationToken>())).ReturnsAsync(ChipCounterpartRows.Empty);
        Seen();

        var result = await ChipHandler().HandleAsync(ListingBuilder.AuthorId, own.Id, Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.Items.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-4/S2")]
    public async Task MarksSeenAfterSuccessOnly()
    {
        var own = Own();
        OwnRow(own);
        _chip.Setup(c => c.FindForListingAsync(own.Id, 5, It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException("db"));

        var result = await ChipHandler().HandleAsync(ListingBuilder.AuthorId, own.Id, Ct);

        result.Status.ShouldBe(ResultStatus.Unavailable);
        result.Code.ShouldBe(ResultCodes.DatabaseUnavailable);
        _seen.Verify(s => s.MarkSeenAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ---- matches ----

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S1")]
    public async Task ChipFirst_ThenState()
    {
        var own = Own();
        OwnRow(own);
        var row = Counterpart();
        _chip.Setup(c => c.FindForListingAsync(own.Id, 5, It.IsAny<CancellationToken>())).ReturnsAsync(new ChipCounterpartRows([row], false));
        _results.Setup(r => r.ReadMatchesAsync(own.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AiResultsRead(AiResultsStatus.Read, new AiMatchesDocument("Analysed", "DifferentAnimalPhoto", [])));
        Seen();

        var result = await MatchesHandler().HandleAsync(ListingBuilder.AuthorId, own.Id, 0, Ct);

        result.Value.ChipItems.Single().ListingId.ShouldBe(row.Id);
        result.Value.AnalysisState.ShouldBe("Analysed");
        result.Value.Notice.ShouldBe("DifferentAnimalPhoto");
        result.Value.Items.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S2")]
    public async Task NoDocument_NoChip_Pending()
    {
        var own = Own(chip: null);
        OwnRow(own);
        _chip.Setup(c => c.FindForListingAsync(own.Id, 5, It.IsAny<CancellationToken>())).ReturnsAsync(ChipCounterpartRows.Empty);
        _results.Setup(r => r.ReadMatchesAsync(own.Id, It.IsAny<CancellationToken>())).ReturnsAsync(AiResultsRead.NotFound);
        Seen();

        (await MatchesHandler().HandleAsync(ListingBuilder.AuthorId, own.Id, 0, Ct)).Value.AnalysisState.ShouldBe("Pending");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S1")]
    public async Task NoDocument_WithChip_NotStartedChipMatch()
    {
        var own = Own();
        OwnRow(own);
        _chip.Setup(c => c.FindForListingAsync(own.Id, 5, It.IsAny<CancellationToken>())).ReturnsAsync(new ChipCounterpartRows([Counterpart()], false));
        _results.Setup(r => r.ReadMatchesAsync(own.Id, It.IsAny<CancellationToken>())).ReturnsAsync(AiResultsRead.NotFound);
        Seen();

        (await MatchesHandler().HandleAsync(ListingBuilder.AuthorId, own.Id, 0, Ct)).Value.AnalysisState.ShouldBe("NotStartedChipMatch");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S2")]
    public async Task HeldDocumentNoChip_Pending()
    {
        var own = Own();
        OwnRow(own);
        _chip.Setup(c => c.FindForListingAsync(own.Id, 5, It.IsAny<CancellationToken>())).ReturnsAsync(ChipCounterpartRows.Empty);
        _results.Setup(r => r.ReadMatchesAsync(own.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AiResultsRead(AiResultsStatus.Read, new AiMatchesDocument("Held", null, [])));
        Seen();

        (await MatchesHandler().HandleAsync(ListingBuilder.AuthorId, own.Id, 0, Ct)).Value.AnalysisState.ShouldBe("Pending");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S5")]
    public async Task UnreadableDocument_Unavailable_ChipStillListed()
    {
        var own = Own();
        OwnRow(own);
        _chip.Setup(c => c.FindForListingAsync(own.Id, 5, It.IsAny<CancellationToken>())).ReturnsAsync(new ChipCounterpartRows([Counterpart()], false));
        _results.Setup(r => r.ReadMatchesAsync(own.Id, It.IsAny<CancellationToken>())).ReturnsAsync(AiResultsRead.Unreadable);
        Seen();

        var result = await MatchesHandler().HandleAsync(ListingBuilder.AuthorId, own.Id, 0, Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.AnalysisState.ShouldBe("Unavailable");
        result.Value.ChipItems.Count.ShouldBe(1);
        result.Value.Notice.ShouldBeNull();
    }

    // ---- FEAT-022: tiers ----

    [Theory]
    [Trait("AC", "FEAT-022/US-5/S13")]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(99)]
    public async Task Matches_ForeignOrUnknownListing_SameNotFoundForEveryTier(int tier)
    {
        var foreign = Own(author: _stranger);
        OwnRow(foreign);
        var unknownId = Guid.NewGuid();
        _queries.Setup(q => q.GetPublicAsync(unknownId, It.IsAny<CancellationToken>())).ReturnsAsync((PublicListingRow?)null);

        var asForeign = await MatchesHandler().HandleAsync(ListingBuilder.AuthorId, foreign.Id, tier, Ct);
        var asUnknown = await MatchesHandler().HandleAsync(ListingBuilder.AuthorId, unknownId, tier, Ct);

        (asForeign.Status, asForeign.Code).ShouldBe((ResultStatus.NotFound, ResultCodes.ListingNotFound));
        (asUnknown.Status, asUnknown.Code).ShouldBe((asForeign.Status, asForeign.Code));
        _chip.VerifyNoOtherCalls();
        _results.VerifyNoOtherCalls();
        _seen.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S13")]
    public async Task Matches_OwnClosedListing_Conflict_ForAnyTier()
    {
        var own = Own();
        own.Close(CloseReason.Reunited, ListingBuilder.Now);
        OwnRow(own);

        var result = await MatchesHandler().HandleAsync(ListingBuilder.AuthorId, own.Id, 2, Ct);

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(DomainErrorCodes.ListingNotActive);
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-5/S2")]
    public async Task Matches_TierSelectsTheShownVectorItems_ChipEntriesStayFirstAndSeenIsMarkedOnce()
    {
        var own = Own();
        OwnRow(own);
        var chipRow = Counterpart();
        var ids = Enumerable.Range(1, 3).Select(n => new Guid($"00000000-0000-0000-0000-{n:D12}")).ToList();
        _chip.Setup(c => c.FindForListingAsync(own.Id, 5, It.IsAny<CancellationToken>())).ReturnsAsync(new ChipCounterpartRows([chipRow], false));
        _chip.Setup(c => c.FilterLiveChipMatchesAsync(own.Id, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HashSet<Guid>());
        _chip.Setup(c => c.GetCounterpartCardsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), ListingType.Lost, ListingBuilder.AuthorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> wanted, ListingType _, Guid _, CancellationToken _) => [.. wanted.Select(id => Counterpart(id))]);
        _dismissals.Setup(d => d.GetDismissedAsync(own.Id, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HashSet<Guid>());
        _results.Setup(r => r.ReadMatchesAsync(own.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new AiResultsRead(
            AiResultsStatus.Read,
            new AiMatchesDocument("Analysed", null, [new AiMatchItem(ids[0], 0.9, "Under1Km", 1, ["SameSpecies"]), new AiMatchItem(ids[1], 0.25, "Under1Km", 1, ["SameSpecies"]), new AiMatchItem(ids[2], 0.08, "Under1Km", 1, ["SameSpecies"])])));
        Seen();

        var tier0 = (await MatchesHandler().HandleAsync(ListingBuilder.AuthorId, own.Id, 0, Ct)).Value;
        var tier1 = (await MatchesHandler().HandleAsync(ListingBuilder.AuthorId, own.Id, 1, Ct)).Value;

        tier0.ChipItems.Single().ListingId.ShouldBe(chipRow.Id);
        tier0.Items.Select(i => i.ListingId).ShouldBe([ids[0]]);
        (tier0.ShownTier, tier0.HiddenCount, tier0.NextTier).ShouldBe((0, 2, 1));
        tier1.ChipItems.Single().ListingId.ShouldBe(chipRow.Id);
        tier1.Items.Select(i => i.ListingId).ShouldBe([ids[0], ids[1]]);
        (tier1.ShownTier, tier1.HiddenCount, tier1.NextTier).ShouldBe((1, 1, 3));
        _seen.Verify(s => s.MarkSeenAsync(own.Id, ListingBuilder.Now, It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-7/S3")]
    public async Task Cards_NeverCarryChipExactPointOrAuthorId()
    {
        var own = Own();
        OwnRow(own);
        _chip.Setup(c => c.FindForListingAsync(own.Id, 5, It.IsAny<CancellationToken>())).ReturnsAsync(new ChipCounterpartRows([Counterpart()], false));
        _results.Setup(r => r.ReadMatchesAsync(own.Id, It.IsAny<CancellationToken>())).ReturnsAsync(AiResultsRead.NotFound);
        Seen();

        var result = await MatchesHandler().HandleAsync(ListingBuilder.AuthorId, own.Id, 0, Ct);

        var json = JsonSerializer.Serialize(result.Value);
        json.ShouldNotContain(Chip);
        json.ShouldNotContain(ListingBuilder.AuthorId.ToString());
        json.ShouldNotContain("54.7234");
        typeof(MatchCardView).GetProperties().Select(p => p.Name).ShouldNotContain(n => n.Contains("Chip", StringComparison.Ordinal) && n != "ChipItems");
    }

    // ---- dismissal ----

    private void Dismissable(Listing own, Guid counterpart, bool live = true, bool alreadyDismissed = false)
    {
        OwnRow(own);
        _dismissals.Setup(d => d.GetDismissedAsync(own.Id, It.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(counterpart)), It.IsAny<CancellationToken>()))
            .ReturnsAsync(alreadyDismissed ? new HashSet<Guid> { counterpart } : new HashSet<Guid>());
        _chip.Setup(c => c.IsLiveChipMatchAsync(own.Id, counterpart, It.IsAny<CancellationToken>())).ReturnsAsync(live);
        _results.Setup(r => r.ReadMatchesAsync(own.Id, It.IsAny<CancellationToken>())).ReturnsAsync(AiResultsRead.NotFound);
        _dismissals.Setup(d => d.AddAsync(own.Id, counterpart, ListingBuilder.Now, It.IsAny<CancellationToken>())).Callback(() => _journal.Add("dismiss")).Returns(Task.CompletedTask);
        _outbox.Setup(o => o.AddListingStateChanged(own.Id, ListingBuilder.Now)).Callback(() => _journal.Add("outbox"));
        _signals.Setup(s => s.BumpAsync(own.Id, ListingBuilder.Now, It.IsAny<CancellationToken>())).Callback(() => _journal.Add("bump")).Returns(Task.CompletedTask);
        _unitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).Callback(() => _journal.Add("save")).Returns(Task.CompletedTask);
        _unitOfWork.Setup(u => u.AcquireUserQuotaLockAsync(ListingBuilder.AuthorId, It.IsAny<CancellationToken>())).Callback(() => _journal.Add("lock")).ReturnsAsync(true);
        _confirmations.Setup(c => c.GetAsync(own.Id, counterpart, It.IsAny<CancellationToken>())).Callback(() => _journal.Add("confirmation")).ReturnsAsync((Main.Domain.Matching.MatchConfirmation?)null);
        Transaction();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S2")]
    public async Task Dismiss_LiveChipMatch_StoresAndBumpsOwn()
    {
        var own = Own();
        var counterpart = Guid.NewGuid();
        Dismissable(own, counterpart);

        var result = await DismissHandler().HandleAsync(ListingBuilder.AuthorId, own.Id, counterpart, Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        _journal.ShouldBe(["begin", "lock", "confirmation", "dismiss", "outbox", "bump", "save", "commit"]);
        _signal.Verify(s => s.Notify(), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S2")]
    public async Task Dismiss_Twice_Idempotent()
    {
        var own = Own();
        var counterpart = Guid.NewGuid();
        Dismissable(own, counterpart, live: false, alreadyDismissed: true);

        var result = await DismissHandler().HandleAsync(ListingBuilder.AuthorId, own.Id, counterpart, Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        _journal.ShouldBeEmpty();
        _signal.Verify(s => s.Notify(), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S3")]
    public async Task Dismiss_UnknownOrForeignCounterpart_MatchNotFound_SameBody()
    {
        var own = Own();
        var counterpart = Guid.NewGuid();
        Dismissable(own, counterpart, live: false);

        var result = await DismissHandler().HandleAsync(ListingBuilder.AuthorId, own.Id, counterpart, Ct);

        result.Status.ShouldBe(ResultStatus.NotFound);
        result.Code.ShouldBe(ResultCodes.MatchNotFound);
        _journal.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S4")]
    public async Task Dismiss_ForeignListing_NotFound()
    {
        var foreign = Own(author: _stranger);
        OwnRow(foreign);

        var result = await DismissHandler().HandleAsync(ListingBuilder.AuthorId, foreign.Id, Guid.NewGuid(), Ct);

        result.Status.ShouldBe(ResultStatus.NotFound);
        result.Code.ShouldBe(ResultCodes.ListingNotFound);
        _dismissals.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S2")]
    public async Task Dismiss_OwnClosed_Conflict()
    {
        var own = Own();
        own.Close(CloseReason.Reunited, ListingBuilder.Now);
        OwnRow(own);

        (await DismissHandler().HandleAsync(ListingBuilder.AuthorId, own.Id, Guid.NewGuid(), Ct)).Status.ShouldBe(ResultStatus.Conflict);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S2")]
    public async Task Dismiss_LastChipMatch_PublishesOwnListing()
    {
        var own = Own();
        var counterpart = Guid.NewGuid();
        Dismissable(own, counterpart);

        await DismissHandler().HandleAsync(ListingBuilder.AuthorId, own.Id, counterpart, Ct);

        _outbox.Verify(o => o.AddListingStateChanged(own.Id, ListingBuilder.Now), Times.Once);
        _signals.Verify(s => s.BumpAsync(own.Id, ListingBuilder.Now, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S2")]
    public async Task Undo_Idempotent_NoSignal()
    {
        var own = Own();
        OwnRow(own);
        var counterpart = Guid.NewGuid();
        _dismissals.Setup(d => d.RemoveAsync(own.Id, counterpart, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        (await UndoHandler().HandleAsync(ListingBuilder.AuthorId, own.Id, counterpart, Ct)).Status.ShouldBe(ResultStatus.Ok);
        (await UndoHandler().HandleAsync(ListingBuilder.AuthorId, own.Id, counterpart, Ct)).Status.ShouldBe(ResultStatus.Ok);

        _signal.VerifyNoOtherCalls();
        _outbox.VerifyNoOtherCalls();
        _signals.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S4")]
    public async Task Undo_ForeignListing_NotFound()
    {
        var foreign = Own(author: _stranger);
        OwnRow(foreign);

        (await UndoHandler().HandleAsync(ListingBuilder.AuthorId, foreign.Id, Guid.NewGuid(), Ct)).Status.ShouldBe(ResultStatus.NotFound);
        _dismissals.VerifyNoOtherCalls();
    }
}
