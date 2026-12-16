using Main.Application.ContactRequests;
using Main.Application.ContactRequests.Queries;
using Main.Application.Results;
using Main.Domain.ContactRequests;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Moq;

namespace Main.UnitTests.ContactRequests;

/// <summary>Eligibility, lists, detail and summary (FEAT-011 T14): button states, box and page validation, viewer shapes, identical 404.</summary>
public sealed class QueryHandlerTests
{
    private static readonly DateTimeOffset _now = ContactFixture.Now;
    private static readonly Guid _requestId = Guid.Parse("cccccccc-0000-0000-0000-000000000001");

    private readonly Mock<IContactRequestQueries> _queries = new();
    private readonly Microsoft.Extensions.Time.Testing.FakeTimeProvider _time = new(_now);
    private readonly ContactRequestsOptions _options = new();

    private GetContactEligibilityHandler Eligibility() => new(_queries.Object, _time, Options.Create(_options), new FakeLogger<GetContactEligibilityHandler>());

    private ListMyContactRequestsHandler List() => new(_queries.Object, _time, new FakeLogger<ListMyContactRequestsHandler>());

    private GetContactRequestHandler Detail() => new(_queries.Object, _time, new FakeLogger<GetContactRequestHandler>());

    private GetContactSummaryHandler Summary() => new(_queries.Object, _time, new FakeLogger<GetContactSummaryHandler>());

    private void Listing(ContactListingFacts? facts)
    {
        _queries.Setup(q => q.GetListingFactsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(facts is null ? [] : [facts]);
    }

    private void Pair(params PairEntry[] entries)
    {
        _queries.Setup(q => q.GetPairEntriesAsync(ContactFixture.Requester, ContactFixture.Target, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(entries);
    }

    private void Usage(int count, DateTimeOffset? oldest = null)
    {
        _queries.Setup(q => q.GetUsageAsync(ContactFixture.Requester, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(new RequestUsage(count, oldest));
    }

    private void OwnCards(params ContactCardRow[] cards)
    {
        _queries.Setup(q => q.GetOwnActiveCardsAsync(ContactFixture.Requester, It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(cards);
    }

    private static ContactCardRow Card(Guid? id = null, bool available = true) => ContactRequestViewMapperTests.Card(id, available);

    private Task<OperationResult<ContactEligibility>> AskAsync() =>
        Eligibility().HandleAsync(ContactFixture.Requester, ContactFixture.Target, emailVerified: true, TestContext.Current.CancellationToken);

    private void Ready()
    {
        Listing(ContactFixture.Facts(ContactFixture.Target, ContactFixture.Author));
        Pair();
        Usage(0);
        OwnCards(Card());
    }

    // ---- eligibility ----

    [Fact]
    [Trait("AC", "FEAT-011/US-1/S1")]
    public async Task Eligibility_Available_ListsTheOwnActiveCards()
    {
        Ready();

        var result = await AskAsync();

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.State.ShouldBe(ContactEligibilityState.Available);
        result.Value.EligibleListings.ShouldHaveSingleItem().Available.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public async Task Eligibility_OwnListing()
    {
        Ready();
        Listing(ContactFixture.Facts(ContactFixture.Target, ContactFixture.Requester));

        (await AskAsync()).Value.State.ShouldBe(ContactEligibilityState.OwnListing);
    }

    [Theory]
    [InlineData(false, ListingStatus.Closed, false, false)]
    [InlineData(false, ListingStatus.Removed, false, false)]
    [InlineData(false, ListingStatus.Active, true, false)]
    [InlineData(false, ListingStatus.Active, false, true)]
    [InlineData(true, ListingStatus.Active, false, false)]
    [Trait("AC", "FEAT-011/US-1")]
    public async Task Eligibility_NotContactable_ForUnknownClosedDeletedOrErasedAuthor_AndNeverA404(bool unknown, ListingStatus status, bool deleted, bool erased)
    {
        Ready();
        Listing(unknown ? null : ContactFixture.Facts(ContactFixture.Target, ContactFixture.Author, status, deleted, erased));

        var result = await AskAsync();

        result.Status.ShouldBe(ResultStatus.Ok);
        result.Value.State.ShouldBe(unknown || status != ListingStatus.Active || deleted || erased ? ContactEligibilityState.NotContactable : ContactEligibilityState.Available);
        result.Value.EligibleListings.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public async Task Eligibility_NoEligibleListing_WhenThePersonHasNoActiveListing()
    {
        Ready();
        OwnCards();

        (await AskAsync()).Value.State.ShouldBe(ContactEligibilityState.NoEligibleListing);
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-3")]
    public async Task Eligibility_RequestOpen_CarriesTheSendingTime()
    {
        Ready();
        Pair(new PairEntry(ContactRequestStatus.Open, _now.AddDays(-1), _now.AddDays(6), null));

        var result = await AskAsync();

        result.Value.State.ShouldBe(ContactEligibilityState.RequestOpen);
        result.Value.OpenRequestSentAt.ShouldBe(_now.AddDays(-1));
        result.Value.EligibleListings.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public async Task Eligibility_CoolDown_CarriesTheTimeItEnds()
    {
        Ready();
        Pair(new PairEntry(ContactRequestStatus.Declined, _now.AddDays(-2), _now.AddDays(5), _now.AddHours(-3)));

        var result = await AskAsync();

        result.Value.State.ShouldBe(ContactEligibilityState.CoolDown);
        result.Value.AvailableAgainAt.ShouldBe(_now.AddHours(21));
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-3")]
    public async Task Eligibility_AlreadyShared()
    {
        Ready();
        Pair(new PairEntry(ContactRequestStatus.Accepted, _now.AddDays(-20), _now.AddDays(-13), _now.AddDays(-19)));

        (await AskAsync()).Value.State.ShouldBe(ContactEligibilityState.AlreadyShared);
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-2")]
    public async Task Eligibility_DailyLimit_CarriesTheTimeASlotFrees()
    {
        Ready();
        Usage(10, _now.AddHours(-5));

        var result = await AskAsync();

        result.Value.State.ShouldBe(ContactEligibilityState.DailyLimit);
        result.Value.AvailableAgainAt.ShouldBe(_now.AddHours(19));
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public async Task Eligibility_ByAnErasedAccount_Is401()
    {
        Ready();
        _queries.Setup(q => q.IsAccountErasedAsync(ContactFixture.Requester, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var result = await AskAsync();

        (result.Status, result.Code).ShouldBe((ResultStatus.Unauthorized, "account-deleted"));
    }

    [Fact]
    public async Task Eligibility_WhenTheDatabaseFails_Is503()
    {
        _queries.Setup(q => q.IsAccountErasedAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("server x"));

        var result = await AskAsync();

        (result.Status, result.Code).ShouldBe((ResultStatus.Unavailable, "database-unavailable"));
    }

    // ---- list ----

    private static ContactRequestRow Row(ContactRequestStatus status, CancelReason? reason = null, DateTimeOffset? closedAt = null) => new(
        _requestId, ContactFixture.Author, ContactFixture.Requester, status, reason, _now.AddDays(-1), _now.AddDays(6), closedAt, Card(), 2);

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task List_Received_ShowsStoredStatusClosedAtAndAttachedCount()
    {
        _queries.Setup(q => q.GetPageAsync(ContactFixture.Author, ContactBox.Received, 1, 20, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ContactRequestPageRows([Row(ContactRequestStatus.Declined, closedAt: _now.AddHours(-2))], 1));

        var result = await List().HandleAsync(new ListMyContactRequestsQuery(ContactFixture.Author, "received", null), TestContext.Current.CancellationToken);

        var page = result.Value;
        (page.Page, page.PageSize, page.Total).ShouldBe((1, 20, 1));
        var item = page.Items.ShouldHaveSingleItem();
        (item.Box, item.Status, item.ClosedAt, item.AttachedCount).ShouldBe(("received", ContactStatusView.Declined, _now.AddHours(-2), 2));
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task List_Sent_ShowsNotAccepted_WithoutClosedAtOrCount()
    {
        _queries.Setup(q => q.GetPageAsync(ContactFixture.Requester, ContactBox.Sent, 2, 20, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ContactRequestPageRows([Row(ContactRequestStatus.Declined, closedAt: _now.AddHours(-2))], 21));

        var result = await List().HandleAsync(new ListMyContactRequestsQuery(ContactFixture.Requester, "Sent", 2), TestContext.Current.CancellationToken);

        result.Value.Page.ShouldBe(2);
        result.Value.Total.ShouldBe(21);
        var item = result.Value.Items.ShouldHaveSingleItem();
        (item.Box, item.Status, item.ClosedAt, item.AttachedCount).ShouldBe(("sent", ContactStatusView.NotAccepted, null, null));
    }

    [Fact]
    [Trait("AC", "FEAT-037/BR-3")]
    public async Task List_GivesThePortTheSameNowTheMapperUses_SoAnOverdueOpenRowReadsAsEnded()
    {
        var overdue = Row(ContactRequestStatus.Open) with { ExpiresAt = _now.AddMinutes(-1) };
        DateTimeOffset? given = null;
        _queries.Setup(q => q.GetPageAsync(ContactFixture.Requester, ContactBox.Sent, 1, 20, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, ContactBox, int, int, DateTimeOffset, CancellationToken>((_, _, _, _, now, _) => given = now)
            .ReturnsAsync(new ContactRequestPageRows([overdue], 1));

        var result = await List().HandleAsync(new ListMyContactRequestsQuery(ContactFixture.Requester, "sent", null), TestContext.Current.CancellationToken);

        given.ShouldBe(_time.GetUtcNow());
        result.Value.Items.ShouldHaveSingleItem().Status.ShouldBe(ContactStatusView.NotAccepted);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task List_Empty_IsAnEmptyPage()
    {
        _queries.Setup(q => q.GetPageAsync(It.IsAny<Guid>(), It.IsAny<ContactBox>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ContactRequestPageRows([], 0));

        var result = await List().HandleAsync(new ListMyContactRequestsQuery(ContactFixture.Requester, "received", null), TestContext.Current.CancellationToken);

        result.Value.Items.ShouldBeEmpty();
        result.Value.Total.ShouldBe(0);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("all")]
    [InlineData("received,sent")]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task List_InvalidBox_Is400(string? box)
    {
        var result = await List().HandleAsync(new ListMyContactRequestsQuery(ContactFixture.Requester, box, 1), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ResultStatus.Invalid);
        result.Errors["box"].ShouldBe(["box.invalid"]);
        _queries.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1001)]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task List_InvalidPage_Is400(int page)
    {
        var result = await List().HandleAsync(new ListMyContactRequestsQuery(ContactFixture.Requester, "sent", page), TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ResultStatus.Invalid);
        result.Errors["page"].ShouldBe(["page.invalid"]);
    }

    [Fact]
    public async Task List_ByAnErasedAccount_Is401()
    {
        _queries.Setup(q => q.IsAccountErasedAsync(ContactFixture.Requester, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var result = await List().HandleAsync(new ListMyContactRequestsQuery(ContactFixture.Requester, "sent", 1), TestContext.Current.CancellationToken);

        (result.Status, result.Code).ShouldBe((ResultStatus.Unauthorized, "account-deleted"));
    }

    // ---- detail ----

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Detail_Author_GetsAttachedCardsAndTheClosingTime_WithNoRequesterData()
    {
        var attached = Card(available: false);
        _queries.Setup(q => q.GetDetailAsync(_requestId, ContactFixture.Author, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ContactRequestDetailRow(Row(ContactRequestStatus.Declined, closedAt: _now.AddHours(-1)), [Card(), attached]));

        var result = await Detail().HandleAsync(ContactFixture.Author, _requestId, TestContext.Current.CancellationToken);

        var detail = result.Value;
        (detail.Box, detail.Status, detail.ClosedAt).ShouldBe(("received", ContactStatusView.Declined, _now.AddHours(-1)));
        detail.Attached!.Count.ShouldBe(2);
        detail.Attached[1].ShouldBe(new ContactCardView(attached.Id, null, null, null, null, null, null, null, false));
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Detail_Requester_GetsStatusOnly()
    {
        _queries.Setup(q => q.GetDetailAsync(_requestId, ContactFixture.Requester, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ContactRequestDetailRow(Row(ContactRequestStatus.Expired, closedAt: _now.AddDays(-1)), [Card()]));

        var result = await Detail().HandleAsync(ContactFixture.Requester, _requestId, TestContext.Current.CancellationToken);

        var detail = result.Value;
        (detail.Box, detail.Status, detail.ClosedAt, detail.Attached).ShouldBe(("sent", ContactStatusView.NotAccepted, null, null));
    }

    [Theory]
    [InlineData("stranger")]
    [InlineData("moderator")]
    [InlineData("admin")]
    [InlineData("unknown-request")]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Detail_ForAnyoneWhoIsNotAParty_IsTheSame404(string who)
    {
        // The query filters by the caller, so a non-party gets no row; staff have no other path (the handler takes no role).
        _queries.Setup(q => q.GetDetailAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((ContactRequestDetailRow?)null);
        var caller = Guid.NewGuid();

        var result = await Detail().HandleAsync(caller, _requestId, TestContext.Current.CancellationToken);

        (result.Status, result.Code).ShouldBe((ResultStatus.NotFound, "contact-request-not-found"));
        who.ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Detail_IfTheQueryEverReturnedAForeignRow_TheHandlerStillAnswers404()
    {
        var foreign = Row(ContactRequestStatus.Open) with { AuthorId = Guid.NewGuid(), RequesterId = Guid.NewGuid() };
        _queries.Setup(q => q.GetDetailAsync(_requestId, ContactFixture.Stranger, It.IsAny<CancellationToken>())).ReturnsAsync(new ContactRequestDetailRow(foreign, []));

        var result = await Detail().HandleAsync(ContactFixture.Stranger, _requestId, TestContext.Current.CancellationToken);

        result.Status.ShouldBe(ResultStatus.NotFound);
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-5")]
    public async Task Detail_AnOverdueOpenRequest_IsShownAsExpiredToTheAuthorAndNotAcceptedToTheRequester()
    {
        var overdue = Row(ContactRequestStatus.Open) with { ExpiresAt = _now };
        _queries.Setup(q => q.GetDetailAsync(_requestId, ContactFixture.Author, It.IsAny<CancellationToken>())).ReturnsAsync(new ContactRequestDetailRow(overdue, []));
        _queries.Setup(q => q.GetDetailAsync(_requestId, ContactFixture.Requester, It.IsAny<CancellationToken>())).ReturnsAsync(new ContactRequestDetailRow(overdue, []));

        (await Detail().HandleAsync(ContactFixture.Author, _requestId, TestContext.Current.CancellationToken)).Value.Status.ShouldBe(ContactStatusView.Expired);
        (await Detail().HandleAsync(ContactFixture.Requester, _requestId, TestContext.Current.CancellationToken)).Value.Status.ShouldBe(ContactStatusView.NotAccepted);
    }

    [Fact]
    public async Task Detail_ByAnErasedAccount_Is401()
    {
        _queries.Setup(q => q.IsAccountErasedAsync(ContactFixture.Author, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        (await Detail().HandleAsync(ContactFixture.Author, _requestId, TestContext.Current.CancellationToken)).Status.ShouldBe(ResultStatus.Unauthorized);
    }

    // ---- summary ----

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Summary_CountsTheOpenRequestsReceived()
    {
        _queries.Setup(q => q.CountReceivedOpenAsync(ContactFixture.Author, _now, It.IsAny<CancellationToken>())).ReturnsAsync(3);

        var result = await Summary().HandleAsync(ContactFixture.Author, TestContext.Current.CancellationToken);

        result.Value.ShouldBe(new ContactSummary(3));
    }

    [Fact]
    public async Task Summary_ByAnErasedAccount_Is401_AndADatabaseFailureIs503()
    {
        _queries.Setup(q => q.IsAccountErasedAsync(ContactFixture.Author, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        (await Summary().HandleAsync(ContactFixture.Author, TestContext.Current.CancellationToken)).Status.ShouldBe(ResultStatus.Unauthorized);

        _queries.Setup(q => q.IsAccountErasedAsync(ContactFixture.Requester, It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException());
        (await Summary().HandleAsync(ContactFixture.Requester, TestContext.Current.CancellationToken)).Status.ShouldBe(ResultStatus.Unavailable);
    }

    // ---- emailDelivery (T24) and the daily limit (QA D2) ----

    private void Delivery(Guid recipient, EmailDeliveryState state) =>
        _queries.Setup(q => q.GetEmailDeliveryAsync(It.IsAny<IReadOnlyCollection<Guid>>(), recipient, It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<Guid> ids, Guid _, CancellationToken _) => ids.ToDictionary(id => id, _ => state));

    [Theory]
    [InlineData(EmailDeliveryState.Pending)]
    [InlineData(EmailDeliveryState.Sent)]
    [InlineData(EmailDeliveryState.Failed)]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task List_Accepted_CarriesTheCallersOwnDeliveryState_ForBothBoxes(EmailDeliveryState state)
    {
        Delivery(ContactFixture.Author, state);
        Delivery(ContactFixture.Requester, EmailDeliveryState.Failed == state ? EmailDeliveryState.Sent : EmailDeliveryState.Failed);
        _queries.Setup(q => q.GetPageAsync(ContactFixture.Author, ContactBox.Received, 1, 20, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ContactRequestPageRows([Row(ContactRequestStatus.Accepted, closedAt: _now.AddHours(-1))], 1));

        var result = await List().HandleAsync(new ListMyContactRequestsQuery(ContactFixture.Author, "received", null), TestContext.Current.CancellationToken);

        result.Value.Items.ShouldHaveSingleItem().EmailDelivery.ShouldBe(state);
        _queries.Verify(q => q.GetEmailDeliveryAsync(It.IsAny<IReadOnlyCollection<Guid>>(), ContactFixture.Requester, It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task List_NotAccepted_HasNoDeliveryState_AndNoLookupIsMade()
    {
        _queries.Setup(q => q.GetPageAsync(ContactFixture.Requester, ContactBox.Sent, 1, 20, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ContactRequestPageRows([Row(ContactRequestStatus.Declined, closedAt: _now.AddHours(-2)), Row(ContactRequestStatus.Open)], 2));

        var result = await List().HandleAsync(new ListMyContactRequestsQuery(ContactFixture.Requester, "sent", null), TestContext.Current.CancellationToken);

        result.Value.Items.ShouldAllBe(item => item.EmailDelivery == null);
        _queries.Verify(q => q.GetEmailDeliveryAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("author")]
    [InlineData("requester")]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Detail_Accepted_CarriesTheViewersOwnDeliveryState_NeverTheOtherPartys(string viewer)
    {
        var user = viewer == "author" ? ContactFixture.Author : ContactFixture.Requester;
        Delivery(ContactFixture.Author, EmailDeliveryState.Pending);
        Delivery(ContactFixture.Requester, EmailDeliveryState.Failed);
        _queries.Setup(q => q.GetDetailAsync(_requestId, user, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ContactRequestDetailRow(Row(ContactRequestStatus.Accepted, closedAt: _now.AddHours(-1)), [Card()]));

        var result = await Detail().HandleAsync(user, _requestId, TestContext.Current.CancellationToken);

        result.Value.EmailDelivery.ShouldBe(viewer == "author" ? EmailDeliveryState.Pending : EmailDeliveryState.Failed);
        _queries.Verify(q => q.GetEmailDeliveryAsync(It.IsAny<IReadOnlyCollection<Guid>>(), user == ContactFixture.Author ? ContactFixture.Requester : ContactFixture.Author, It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task Detail_NotAccepted_HasNoDeliveryState()
    {
        _queries.Setup(q => q.GetDetailAsync(_requestId, ContactFixture.Author, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ContactRequestDetailRow(Row(ContactRequestStatus.Open), [Card()]));

        var result = await Detail().HandleAsync(ContactFixture.Author, _requestId, TestContext.Current.CancellationToken);

        result.Value.EmailDelivery.ShouldBeNull();
        _queries.Verify(q => q.GetEmailDeliveryAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public async Task Eligibility_EveryState_CarriesTheConfiguredDailyLimit()
    {
        _options.DailyLimit = 7;
        Ready();
        (await AskAsync()).Value.DailyLimit.ShouldBe(7);

        Listing(ContactFixture.Facts(ContactFixture.Target, ContactFixture.Requester));
        (await AskAsync()).Value.DailyLimit.ShouldBe(7);

        Listing(null);
        (await AskAsync()).Value.DailyLimit.ShouldBe(7);

        Ready();
        Usage(7, _now.AddHours(-3));
        var limited = (await AskAsync()).Value;
        (limited.State, limited.DailyLimit).ShouldBe((ContactEligibilityState.DailyLimit, 7));
    }
}
