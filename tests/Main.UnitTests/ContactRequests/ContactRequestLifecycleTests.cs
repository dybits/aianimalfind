using Main.Application.Abstractions;
using Main.Application.ContactRequests;
using Main.Domain.ContactRequests;
using Main.Domain.Email;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Moq;

namespace Main.UnitTests.ContactRequests;

/// <summary>The cancellation hook (FEAT-011 T16, BR-6, BR-8, BR-16, A9): what happens to requests when a listing leaves Active.</summary>
public sealed class ContactRequestLifecycleTests : IDisposable
{
    private static readonly Guid _leaving = Guid.Parse("22222222-0000-0000-0000-0000000000f1");
    private static readonly Guid _other = Guid.Parse("22222222-0000-0000-0000-0000000000f2");

    private readonly ContactFixture _fixture = new();
    private readonly FakeLogger<ContactRequestLifecycle> _logger = new();

    public ContactRequestLifecycleTests()
    {
        _fixture.WithTransaction();
        _fixture.Requests.Setup(r => r.GetOpenForTargetAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _fixture.Requests.Setup(r => r.GetOpenWithAttachmentAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _fixture.Requests.Setup(r => r.DeleteAcceptedForTargetAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(0);
    }

    public void Dispose() => _fixture.Dispose();

    private ContactRequestLifecycle Lifecycle() => new(
        _fixture.UnitOfWork.Object,
        _fixture.Requests.Object,
        _fixture.Queries.Object,
        _fixture.Mails.Object,
        _fixture.Signal.Object,
        _fixture.Metrics,
        _logger);

    private static ContactRequest Request(Guid target, Guid[] attached, TimeSpan? age = null) =>
        ContactRequest.Create(
            Guid.NewGuid(), ContactRequestOrigin.ListingContact, target, ContactFixture.Author, ContactFixture.Requester, attached, 1,
            ContactFixture.Now - (age ?? TimeSpan.FromHours(3)), TimeSpan.FromDays(7));

    private void ActiveAmongOthers(params Guid[] active)
    {
        _fixture.Queries.Setup(q => q.GetAvailableListingIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(active.ToHashSet());
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-6")]
    public async Task TargetLeavesActive_CancelsTheOpenRequest_AndMailsTheRequesterOnce()
    {
        var request = Request(_leaving, [ContactFixture.Own1]);
        _fixture.Requests.Setup(r => r.GetOpenForTargetAsync(_leaving, It.IsAny<CancellationToken>())).ReturnsAsync([request]);

        var outcome = await Lifecycle().OnListingLeftActiveAsync(_leaving, ContactFixture.Now, ownerDeleted: false, TestContext.Current.CancellationToken);

        request.Status.ShouldBe(ContactRequestStatus.Cancelled);
        request.CancelReason.ShouldBe(CancelReason.TargetUnavailable);
        request.ClosedAt.ShouldBe(ContactFixture.Now);
        _fixture.Queued.ShouldHaveSingleItem().ShouldBe((EmailKind.ContactNotAccepted, ContactFixture.Requester, null, request.Id, ContactFixture.Now));
        outcome.ShouldBe(new ContactLifecycleOutcome(_leaving, 1, 0, 0, 1));
        _fixture.Requests.Verify(r => r.DeleteAcceptedForTargetAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-6")]
    public async Task TargetLeavesActive_AnOverdueRequestIsStoredAsExpiredInstead_WithTheSameMail()
    {
        var overdue = Request(_leaving, [ContactFixture.Own1], age: TimeSpan.FromDays(9));
        _fixture.Requests.Setup(r => r.GetOpenForTargetAsync(_leaving, It.IsAny<CancellationToken>())).ReturnsAsync([overdue]);

        var outcome = await Lifecycle().OnListingLeftActiveAsync(_leaving, ContactFixture.Now, false, TestContext.Current.CancellationToken);

        overdue.Status.ShouldBe(ContactRequestStatus.Expired);
        outcome.CancelledAsTarget.ShouldBe(0);
        outcome.MailsQueued.ShouldBe(1);
        _fixture.Queued.ShouldHaveSingleItem().Kind.ShouldBe(EmailKind.ContactNotAccepted);
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-16")]
    public async Task OneOfTwoAttachmentsLeaves_TheRequestStaysOpen_AndNobodyIsMailed()
    {
        var request = Request(ContactFixture.Target, [_leaving, _other]);
        _fixture.Requests.Setup(r => r.GetOpenWithAttachmentAsync(_leaving, It.IsAny<CancellationToken>())).ReturnsAsync([request]);
        ActiveAmongOthers(_other);

        var outcome = await Lifecycle().OnListingLeftActiveAsync(_leaving, ContactFixture.Now, false, TestContext.Current.CancellationToken);

        request.Status.ShouldBe(ContactRequestStatus.Open);
        _fixture.Queued.ShouldBeEmpty();
        outcome.MailsQueued.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-16")]
    public async Task TheLastActiveAttachmentLeaves_TheRequestIsCancelledAndTheRequesterMailed()
    {
        var request = Request(ContactFixture.Target, [_leaving, _other]);
        _fixture.Requests.Setup(r => r.GetOpenWithAttachmentAsync(_leaving, It.IsAny<CancellationToken>())).ReturnsAsync([request]);
        ActiveAmongOthers();

        var outcome = await Lifecycle().OnListingLeftActiveAsync(_leaving, ContactFixture.Now, false, TestContext.Current.CancellationToken);

        request.Status.ShouldBe(ContactRequestStatus.Cancelled);
        request.CancelReason.ShouldBe(CancelReason.AttachmentsUnavailable);
        _fixture.Queued.ShouldHaveSingleItem().ShouldBe((EmailKind.ContactNotAccepted, ContactFixture.Requester, null, request.Id, ContactFixture.Now));
        outcome.ShouldBe(new ContactLifecycleOutcome(_leaving, 0, 1, 0, 1));
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-16")]
    public async Task ASingleAttachmentLeaves_TheRequestIsCancelled_WithoutAskingWhichOthersAreActive()
    {
        var request = Request(ContactFixture.Target, [_leaving]);
        _fixture.Requests.Setup(r => r.GetOpenWithAttachmentAsync(_leaving, It.IsAny<CancellationToken>())).ReturnsAsync([request]);

        await Lifecycle().OnListingLeftActiveAsync(_leaving, ContactFixture.Now, false, TestContext.Current.CancellationToken);

        request.Status.ShouldBe(ContactRequestStatus.Cancelled);
        _fixture.Queries.Verify(q => q.GetAvailableListingIdsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-16")]
    public async Task TheLeavingListingIsNeverCountedAsStillActive_EvenIfTheDatabaseStillSaysSo()
    {
        var request = Request(ContactFixture.Target, [_leaving, _other]);
        _fixture.Requests.Setup(r => r.GetOpenWithAttachmentAsync(_leaving, It.IsAny<CancellationToken>())).ReturnsAsync([request]);
        ActiveAmongOthers(_leaving);

        await Lifecycle().OnListingLeftActiveAsync(_leaving, ContactFixture.Now, false, TestContext.Current.CancellationToken);

        request.Status.ShouldBe(ContactRequestStatus.Cancelled);
        _fixture.Queries.Verify(
            q => q.GetAvailableListingIdsAsync(It.Is<IReadOnlyCollection<Guid>>(ids => !ids.Contains(_leaving)), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-8")]
    public async Task OwnerDelete_AlsoRemovesTheAcceptedRequests()
    {
        _fixture.Requests.Setup(r => r.DeleteAcceptedForTargetAsync(_leaving, It.IsAny<CancellationToken>())).ReturnsAsync(2);

        var outcome = await Lifecycle().OnListingLeftActiveAsync(_leaving, ContactFixture.Now, ownerDeleted: true, TestContext.Current.CancellationToken);

        outcome.AcceptedRemoved.ShouldBe(2);
        _fixture.Requests.Verify(r => r.DeleteAcceptedForTargetAsync(_leaving, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task NothingToCancel_QueuesNothing()
    {
        var outcome = await Lifecycle().OnListingLeftActiveAsync(_leaving, ContactFixture.Now, false, TestContext.Current.CancellationToken);

        outcome.ShouldBe(new ContactLifecycleOutcome(_leaving, 0, 0, 0, 0));
        _fixture.Queued.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-6")]
    public async Task TheAuthorIsNeverMailed_OnlyRequesters()
    {
        var asTarget = Request(_leaving, [ContactFixture.Own1]);
        var asAttachment = Request(ContactFixture.Target, [_leaving]);
        _fixture.Requests.Setup(r => r.GetOpenForTargetAsync(_leaving, It.IsAny<CancellationToken>())).ReturnsAsync([asTarget]);
        _fixture.Requests.Setup(r => r.GetOpenWithAttachmentAsync(_leaving, It.IsAny<CancellationToken>())).ReturnsAsync([asAttachment]);

        await Lifecycle().OnListingLeftActiveAsync(_leaving, ContactFixture.Now, false, TestContext.Current.CancellationToken);

        _fixture.Queued.ShouldAllBe(mail => mail.Recipient == ContactFixture.Requester && mail.Kind == EmailKind.ContactNotAccepted);
        _fixture.Queued.Count.ShouldBe(2);
    }

    [Fact]
    public void TheInterface_HasNoWayToReviveARequest()
    {
        typeof(IContactRequestLifecycle).GetMethods().Select(method => method.Name).ShouldBe(["OnListingLeftActiveAsync", "Committed"], ignoreOrder: true);
    }

    [Fact]
    public void Committed_WakesTheDispatcherOnlyWhenMailWasQueued_AndCountsAndLogsTheCancellations()
    {
        using var cancelled = new Microsoft.Extensions.Diagnostics.Metrics.Testing.MetricCollector<long>(_fixture.Meters, "AIAnimalFind.Main", "main.contact_requests.cancelled");

        Lifecycle().Committed(new ContactLifecycleOutcome(_leaving, 0, 0, 0, 0));
        _fixture.Notifications.ShouldBe(0);

        Lifecycle().Committed(new ContactLifecycleOutcome(_leaving, 2, 1, 3, 3));

        _fixture.Notifications.ShouldBe(1);
        cancelled.GetMeasurementSnapshot().Select(m => (m.Tags["reason"], m.Value)).ShouldBe([("TargetUnavailable", 2L), ("AttachmentsUnavailable", 1L)], ignoreOrder: true);
        _logger.Collector.GetSnapshot().Select(record => record.Id.Id).ShouldBe([8816, 8816, 8817]);
        string.Join('\n', _logger.Collector.GetSnapshot().Select(record => record.Message)).ShouldNotContain("@");
    }

    [Fact]
    public async Task ARequestWithTheWrongOrder_RunsTargetsFirstThenAttachmentsThenTheDelete()
    {
        var journal = new List<string>();
        _fixture.Requests.Setup(r => r.GetOpenForTargetAsync(_leaving, It.IsAny<CancellationToken>())).Callback(() => journal.Add("target")).ReturnsAsync([]);
        _fixture.Requests.Setup(r => r.GetOpenWithAttachmentAsync(_leaving, It.IsAny<CancellationToken>())).Callback(() => journal.Add("attached")).ReturnsAsync([]);
        _fixture.Requests.Setup(r => r.DeleteAcceptedForTargetAsync(_leaving, It.IsAny<CancellationToken>())).Callback(() => journal.Add("delete")).ReturnsAsync(0);

        await Lifecycle().OnListingLeftActiveAsync(_leaving, ContactFixture.Now, true, TestContext.Current.CancellationToken);

        journal.ShouldBe(["target", "attached", "delete"]);
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-6")]
    public async Task TheListingLock_IsTakenBeforeAnythingIsReadOrCancelled()
    {
        var journal = new List<string>();
        _fixture.UnitOfWork.Setup(u => u.AcquireListingContactLockAsync(_leaving, It.IsAny<CancellationToken>())).Callback(() => journal.Add("lock")).ReturnsAsync(true);
        _fixture.Requests.Setup(r => r.GetOpenForTargetAsync(_leaving, It.IsAny<CancellationToken>())).Callback(() => journal.Add("target")).ReturnsAsync([]);

        await Lifecycle().OnListingLeftActiveAsync(_leaving, ContactFixture.Now, false, TestContext.Current.CancellationToken);

        journal.ShouldBe(["lock", "target"]);
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-6")]
    public async Task WhenTheListingLockIsNotGranted_NothingIsCancelled_AndTheCallerGetsTheRetryableConflict()
    {
        _fixture.UnitOfWork.Setup(u => u.AcquireListingContactLockAsync(_leaving, It.IsAny<CancellationToken>())).ReturnsAsync(false);

        await Should.ThrowAsync<ListingConcurrencyException>(() => Lifecycle().OnListingLeftActiveAsync(_leaving, ContactFixture.Now, false, TestContext.Current.CancellationToken));

        _fixture.Requests.Verify(r => r.GetOpenForTargetAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        _fixture.Queued.ShouldBeEmpty();
    }
}
