using Main.Application.Abstractions;
using Main.Application.ContactRequests;
using Main.Application.Listings.ChipMatching;
using Main.Application.Listings.Matches;
using Main.Application.Observability;
using Main.Application.Results;
using Main.Domain.ContactRequests;
using Main.Domain.Listings;
using Main.Domain.Matching;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.Matches;

/// <summary>FEAT-029 T5: the contact state on the cards of <c>GET /matches</c> and the dismissal that refuses a confirmed pair.</summary>
public sealed class MatchContactStateHandlersTests : IDisposable
{
    private static readonly DateTimeOffset _now = ListingBuilder.Now;
    private static readonly Guid _chipCounterpart = Guid.Parse("33333333-0000-0000-0000-000000000001");
    private static readonly Guid _aiCounterpart = Guid.Parse("33333333-0000-0000-0000-000000000002");

    private readonly TestMeterFactory _meters = new();
    private readonly Mock<IListingQueries> _queries = new();
    private readonly Mock<IChipMatchQueries> _chip = new();
    private readonly Mock<IAiResultsReader> _results = new();
    private readonly Mock<IMatchSeen> _seen = new();
    private readonly Mock<IMatchDismissals> _dismissals = new();
    private readonly Mock<IMatchConfirmations> _confirmations = new();
    private readonly Mock<IContactRequestQueries> _contact = new();
    private readonly Mock<IUnitOfWork> _unitOfWork = new();
    private readonly Mock<IOutbox> _outbox = new();
    private readonly Mock<IAiSignals> _signals = new();
    private readonly Listing _own = ManageListingFixture.StoredListing(ListingType.Lost, photos: 1, chip: "981020000123456");
    private readonly Dictionary<Guid, MatchContactFacts> _facts = [];
    private readonly Dictionary<Guid, DateTimeOffset> _confirmed = [];
    private readonly List<string> _journal = [];

    public MatchContactStateHandlersTests()
    {
        _chip.Setup(c => c.FindDismissedForListingAsync(It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _queries.Setup(q => q.GetPublicAsync(_own.Id, It.IsAny<CancellationToken>())).ReturnsAsync(ManageListingFixture.RowOf(_own));
        _chip.Setup(c => c.FindForListingAsync(_own.Id, 5, It.IsAny<CancellationToken>())).ReturnsAsync(new ChipCounterpartRows([Card(_chipCounterpart)], false));
        _chip.Setup(c => c.FindForStaffAsync(_own.Id, 5, It.IsAny<CancellationToken>())).ReturnsAsync(new ChipCounterpartRows([Card(_chipCounterpart)], false));
        _chip.Setup(c => c.FilterLiveChipMatchesAsync(_own.Id, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HashSet<Guid>());
        _chip.Setup(c => c.GetCounterpartCardsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, ListingType _, Guid _, CancellationToken _) => [.. ids.Select(Card)]);
        _results.Setup(r => r.ReadMatchesAsync(_own.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AiResultsRead(AiResultsStatus.Read, new AiMatchesDocument("Analysed", null, [new AiMatchItem(_aiCounterpart, 0.85, "Under1Km", 2, ["SameSpecies", "Nearby"])])));
        _dismissals.Setup(d => d.GetDismissedAsync(_own.Id, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HashSet<Guid>());
        _seen.Setup(s => s.MarkSeenAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _confirmations.Setup(c => c.GetManyAsync(_own.Id, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _confirmed.ToDictionary(pair => pair.Key, pair => pair.Value));
        _contact.Setup(q => q.GetMatchContactFactsAsync(ListingBuilder.AuthorId, _own.Id, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTimeOffset>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _facts.ToDictionary(pair => pair.Key, pair => pair.Value));
        _unitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>(async (operation, token) =>
            {
                _journal.Add("begin");
                _journal.Add(await operation(token) ? "commit" : "rollback");
            });
        _unitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).Callback(() => _journal.Add("save")).Returns(Task.CompletedTask);
        _unitOfWork.Setup(u => u.AcquireUserQuotaLockAsync(ListingBuilder.AuthorId, It.IsAny<CancellationToken>())).Callback(() => _journal.Add("lock")).ReturnsAsync(true);
        _confirmations.Setup(c => c.GetAsync(_own.Id, It.IsAny<Guid>(), It.IsAny<CancellationToken>())).Callback(() => _journal.Add("confirmation"))
            .ReturnsAsync((Guid _, Guid counterpart, CancellationToken _) => _confirmed.TryGetValue(counterpart, out var at) ? MatchConfirmation.Create(_own.Id, counterpart, MatchConfirmationKind.Chip, at) : null);
        _dismissals.Setup(d => d.AddAsync(_own.Id, It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).Callback(() => _journal.Add("dismiss")).Returns(Task.CompletedTask);
        _chip.Setup(c => c.IsLiveChipMatchAsync(_own.Id, _chipCounterpart, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _chip.Setup(c => c.IsLiveChipMatchAsync(_own.Id, _aiCounterpart, It.IsAny<CancellationToken>())).ReturnsAsync(false);
    }

    public void Dispose() => _meters.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private MainMetrics Metrics => field ??= new MainMetrics(_meters);

    private static ChipCounterpartRow Card(Guid id) =>
        new(id, "Found cat - Antakalnis", ListingType.Found, Species.Cat, new DateOnly(2026, 10, 15), "Antakalnis", 54.7, 25.3, Guid.NewGuid(), null);

    private GetListingMatchesHandler Handler() => new(
        _queries.Object, _chip.Object, _results.Object, _seen.Object, _dismissals.Object, _confirmations.Object, _contact.Object, Options.Create(new ContactRequestsOptions()), Options.Create(new ChipMatchingOptions()), Options.Create(new MatchDisplayOptions()), new FakeTimeProvider(_now), Metrics, new FakeLogger<GetListingMatchesHandler>());

    private DismissMatchHandler DismissHandler() => new(
        _queries.Object,
        _chip.Object,
        _dismissals.Object,
        _confirmations.Object,
        _results.Object,
        new ChipFanOut(_chip.Object, _outbox.Object, _signals.Object, Options.Create(new ChipMatchingOptions()), Metrics, new FakeLogger<ChipFanOut>()),
        _unitOfWork.Object,
        Mock.Of<IListingStateSignal>(),
        new FakeTimeProvider(_now),
        Metrics,
        new FakeLogger<DismissMatchHandler>());

    private async Task<ListingMatchesView> ReadAsync() => (await Handler().HandleAsync(ListingBuilder.AuthorId, _own.Id, 0, Ct)).Value;

    private static PairEntry Open() => new(ContactRequestStatus.Open, _now.AddDays(-1), _now.AddDays(6), null);

    private static PairEntry Declined(TimeSpan closedAgo) => new(ContactRequestStatus.Declined, _now.AddDays(-3), _now.AddDays(4), _now - closedAgo);

    // ---- GET /matches carries the contact state ----

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S1")]
    public async Task Get_NoRequestsAndNoConfirmation_EveryCardIsAvailable_ChipAndAi()
    {
        var view = await ReadAsync();

        var chip = view.ChipItems.ShouldHaveSingleItem().Contact.ShouldNotBeNull();
        var ai = view.Items.ShouldHaveSingleItem().Contact.ShouldNotBeNull();
        chip.ShouldBe(new MatchContactView(MatchContactState.Available, null, null, null));
        ai.ShouldBe(new MatchContactView(MatchContactState.Available, null, null, null));
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S5")]
    public async Task Get_ConfirmedWithAnOpenRequest_IsWaiting_WithTheConfirmationDate()
    {
        _confirmed[_aiCounterpart] = _now.AddDays(-1);
        _facts[_aiCounterpart] = new MatchContactFacts([Open()], []);

        var card = (await ReadAsync()).Items.Single();

        card.Contact.ShouldBe(new MatchContactView(MatchContactState.Waiting, _now.AddDays(-1), null, null));
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S13")]
    public async Task Get_AnOpenPlainRequestWithoutConfirmation_IsWaitingWithoutDate()
    {
        _facts[_chipCounterpart] = new MatchContactFacts([Open()], []);

        var card = (await ReadAsync()).ChipItems.Single();

        card.Contact.ShouldBe(new MatchContactView(MatchContactState.Waiting, null, null, null));
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S6")]
    public async Task Get_AfterADecline_IsCoolDown_WithTheTimeTheWaitEnds()
    {
        _confirmed[_chipCounterpart] = _now.AddDays(-3);
        _facts[_chipCounterpart] = new MatchContactFacts([Declined(TimeSpan.FromHours(2))], []);

        var card = (await ReadAsync()).ChipItems.Single();

        card.Contact.ShouldBe(new MatchContactView(MatchContactState.CoolDown, _now.AddDays(-3), _now.AddHours(22), null));
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S6")]
    public async Task Get_AfterTheCooldown_IsAvailableAgain_WithTheFirstConfirmationDate()
    {
        _confirmed[_chipCounterpart] = _now.AddDays(-3);
        _facts[_chipCounterpart] = new MatchContactFacts([Declined(TimeSpan.FromHours(30))], []);

        var card = (await ReadAsync()).ChipItems.Single();

        card.Contact.ShouldBe(new MatchContactView(MatchContactState.Available, _now.AddDays(-3), null, null));
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S8")]
    public async Task Get_AcceptedOnEitherSide_IsExchanged()
    {
        _facts[_chipCounterpart] = new MatchContactFacts([new PairEntry(ContactRequestStatus.Accepted, _now.AddDays(-2), _now.AddDays(5), _now.AddDays(-1))], []);
        _facts[_aiCounterpart] = new MatchContactFacts([], [new ReverseRequestFact(Guid.NewGuid(), ContactRequestStatus.Accepted, _now.AddDays(5))]);

        var view = await ReadAsync();

        view.ChipItems.Single().Contact!.State.ShouldBe(MatchContactState.Exchanged);
        view.Items.Single().Contact!.State.ShouldBe(MatchContactState.Exchanged);
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S7")]
    public async Task Get_TheOtherPersonAlreadyMarkedTheMatch_IsReceived_WithTheRequestId()
    {
        var requestId = Guid.NewGuid();
        _facts[_aiCounterpart] = new MatchContactFacts([], [new ReverseRequestFact(requestId, ContactRequestStatus.Open, _now.AddDays(3))]);

        var card = (await ReadAsync()).Items.Single();

        card.Contact.ShouldBe(new MatchContactView(MatchContactState.Received, null, null, requestId));
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S7")]
    public async Task Get_AnOverdueOpenRequest_IsEnded_NothingIsWritten()
    {
        _facts[_chipCounterpart] = new MatchContactFacts([new PairEntry(ContactRequestStatus.Open, _now.AddDays(-9), _now.AddMinutes(-5), null)], []);

        var card = (await ReadAsync()).ChipItems.Single();

        card.Contact!.State.ShouldBe(MatchContactState.CoolDown);
        _unitOfWork.Verify(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()), Times.Never);
        _confirmations.Verify(c => c.GetAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S1")]
    public async Task Get_ReadsTheContactStateOnceForAllCards()
    {
        await ReadAsync();

        _confirmations.Verify(c => c.GetManyAsync(_own.Id, It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 2 && ids.Contains(_chipCounterpart) && ids.Contains(_aiCounterpart)), It.IsAny<CancellationToken>()), Times.Once);
        _contact.Verify(q => q.GetMatchContactFactsAsync(ListingBuilder.AuthorId, _own.Id, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateTimeOffset>(), TimeSpan.FromHours(24), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S18")]
    public async Task Get_NoCards_ReadsNoContactState()
    {
        _chip.Setup(c => c.FindForListingAsync(_own.Id, 5, It.IsAny<CancellationToken>())).ReturnsAsync(ChipCounterpartRows.Empty);
        _results.Setup(r => r.ReadMatchesAsync(_own.Id, It.IsAny<CancellationToken>())).ReturnsAsync(AiResultsRead.NotFound);

        var view = await ReadAsync();

        view.ChipItems.ShouldBeEmpty();
        view.Items.ShouldBeEmpty();
        _contact.VerifyNoOtherCalls();
        _confirmations.Verify(c => c.GetManyAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S15")]
    public async Task StaffAndRedirectViews_HaveNoContactState()
    {
        var staff = new GetStaffMatchesHandler(_queries.Object, _chip.Object, _results.Object, Options.Create(new ChipMatchingOptions()), Options.Create(new MatchDisplayOptions()), Metrics, new FakeLogger<GetStaffMatchesHandler>());
        var redirect = new GetChipMatchesHandler(_queries.Object, _chip.Object, _seen.Object, Options.Create(new ChipMatchingOptions()), new FakeTimeProvider(_now), Metrics, new FakeLogger<GetChipMatchesHandler>());

        var staffView = (await staff.HandleAsync(_own.Id, Ct)).Value;
        var redirectView = (await redirect.HandleAsync(ListingBuilder.AuthorId, _own.Id, Ct)).Value;

        staffView.ChipItems.Concat(staffView.Items).ShouldAllBe(card => card.Contact == null);
        redirectView.Items.ShouldAllBe(card => card.Contact == null);
    }

    // ---- dismissal refuses a confirmed pair ----

    [Fact]
    [Trait("AC", "FEAT-029/BR-8")]
    public async Task Dismiss_ConfirmedPair_Is409MatchConfirmed_NothingIsWritten_AndTheRefusalIsCounted()
    {
        _confirmed[_chipCounterpart] = _now.AddDays(-1);
        using var collector = new MetricCollector<long>(_meters, MainMetrics.MeterName, "main.matches.dismissals");

        var result = await DismissHandler().HandleAsync(ListingBuilder.AuthorId, _own.Id, _chipCounterpart, Ct);

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Code.ShouldBe(ResultCodes.MatchConfirmed);
        _journal.ShouldBe(["begin", "lock", "confirmation", "rollback"]);
        _dismissals.Verify(d => d.AddAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        collector.GetMeasurementSnapshot().ShouldHaveSingleItem().Tags["kind"].ShouldBe("refused-confirmed");
    }

    [Fact]
    [Trait("AC", "FEAT-029/BR-8")]
    public async Task Dismiss_UnconfirmedPair_TakesTheUserLockFirst_ThenChecksThenWrites()
    {
        var result = await DismissHandler().HandleAsync(ListingBuilder.AuthorId, _own.Id, _chipCounterpart, Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        _journal.ShouldBe(["begin", "lock", "confirmation", "dismiss", "save", "commit"]);
    }

    [Fact]
    [Trait("AC", "FEAT-029/BR-8")]
    public async Task Dismiss_AiMatch_OfAConfirmedPair_IsRefusedToo()
    {
        _confirmed[_aiCounterpart] = _now.AddDays(-1);

        var result = await DismissHandler().HandleAsync(ListingBuilder.AuthorId, _own.Id, _aiCounterpart, Ct);

        result.Code.ShouldBe(ResultCodes.MatchConfirmed);
    }

    [Fact]
    [Trait("AC", "FEAT-029/NFR-Concurrency")]
    public async Task Dismiss_UserLockNotGranted_Is409TryAgain()
    {
        _unitOfWork.Setup(u => u.AcquireUserQuotaLockAsync(ListingBuilder.AuthorId, It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var result = await DismissHandler().HandleAsync(ListingBuilder.AuthorId, _own.Id, _chipCounterpart, Ct);

        result.Code.ShouldBe(ResultCodes.TryAgain);
        _dismissals.Verify(d => d.AddAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-029/BR-8")]
    public async Task Dismiss_AlreadyDismissed_StaysIdempotent_WithoutTheLock()
    {
        _dismissals.Setup(d => d.GetDismissedAsync(_own.Id, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(new HashSet<Guid> { _chipCounterpart });

        var result = await DismissHandler().HandleAsync(ListingBuilder.AuthorId, _own.Id, _chipCounterpart, Ct);

        result.Status.ShouldBe(ResultStatus.Ok);
        _journal.ShouldBeEmpty();
    }
}
