using Main.Application.ContactRequests;
using Main.Application.ContactRequests.Expiry;
using Main.Domain.ContactRequests;
using Main.Domain.Email;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Moq;

namespace Main.UnitTests.ContactRequests;

/// <summary>The expiry pass (FEAT-011 T25, BR-5, Gate 2 Q3): expiry stored exactly at the expiry time, one mail each, batches, purge, next wake-up.</summary>
public sealed class ContactRequestExpiryServiceTests : IDisposable
{
    private static readonly Guid _requester = ContactFixture.Requester;

    private readonly ContactFixture _fixture = new();
    private readonly Mock<IContactRequestExpiryStore> _store = new(MockBehavior.Strict);
    private readonly List<OpenRequest> _open = [];
    private readonly List<DateTimeOffset> _purgeCutoffs = [];
    private readonly List<DateTimeOffset> _failedCutoffs = [];
    private readonly FakeLogger<ContactRequestExpiryService> _logger = new();
    private DateTimeOffset? _oldestPurgeable;
    private int _purged;
    private int _purgedMails;

    public ContactRequestExpiryServiceTests()
    {
        _fixture.WithTransaction();
        _store.Setup(s => s.GetDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Returns<DateTimeOffset, int, CancellationToken>((now, max, _) =>
                Task.FromResult<IReadOnlyList<DueRequest>>([.. _open.Where(r => r.Status == ContactRequestStatus.Open && r.ExpiresAt <= now).OrderBy(r => r.ExpiresAt).Take(max).Select(r => new DueRequest(r.Id, r.RequesterId))]));
        _store.Setup(s => s.GetEarliestOpenExpiryAsync(It.IsAny<CancellationToken>()))
            .Returns(() => Task.FromResult(_open.Where(r => r.Status == ContactRequestStatus.Open).Select(r => (DateTimeOffset?)r.ExpiresAt).Min()));
        _store.Setup(s => s.GetOldestPurgeableAsync(It.IsAny<CancellationToken>())).Returns(() => Task.FromResult(_oldestPurgeable));
        _store.Setup(s => s.PurgeFinishedAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Returns<DateTimeOffset, CancellationToken>((cutoff, _) =>
            {
                _purgeCutoffs.Add(cutoff);
                return Task.FromResult(_purged);
            });
        _store.Setup(s => s.PurgeFailedMailsAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Returns<DateTimeOffset, CancellationToken>((cutoff, _) =>
            {
                _failedCutoffs.Add(cutoff);
                return Task.FromResult(_purgedMails);
            });
        _fixture.Requests.Setup(r => r.TryExpireAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Returns<Guid, DateTimeOffset, CancellationToken>((id, now, _) =>
            {
                var request = _open.SingleOrDefault(r => r.Id == id);
                if (request is null || request.Status != ContactRequestStatus.Open || request.ExpiresAt > now)
                {
                    return Task.FromResult(false);
                }

                request.Status = ContactRequestStatus.Expired;
                return Task.FromResult(true);
            });
    }

    public void Dispose() => _fixture.Dispose();

    private sealed class OpenRequest(Guid id, DateTimeOffset expiresAt)
    {
        public Guid Id { get; } = id;

        public Guid RequesterId { get; } = _requester;

        public DateTimeOffset ExpiresAt { get; } = expiresAt;

        public ContactRequestStatus Status { get; set; } = ContactRequestStatus.Open;
    }

    private OpenRequest Add(TimeSpan expiresIn)
    {
        var request = new OpenRequest(Guid.NewGuid(), ContactFixture.Now + expiresIn);
        _open.Add(request);
        return request;
    }

    private ContactRequestExpiryService Service() => new(
        _store.Object,
        _fixture.UnitOfWork.Object,
        _fixture.Requests.Object,
        _fixture.Mails.Object,
        _fixture.Signal.Object,
        Options.Create(_fixture.Options),
        _fixture.Time,
        _fixture.Metrics,
        _logger);

    private Task<DateTimeOffset?> PassAsync() => Service().RunPassAsync(TestContext.Current.CancellationToken);

    [Fact]
    [Trait("AC", "FEAT-011/BR-5")]
    public async Task ARequest_IsStoredAsExpired_ExactlyAtItsExpiryTime_AndNotATickBefore()
    {
        var request = Add(TimeSpan.FromMinutes(5));

        _fixture.Time.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromTicks(1));
        await PassAsync();
        request.Status.ShouldBe(ContactRequestStatus.Open);
        _fixture.Queued.ShouldBeEmpty();

        _fixture.Time.Advance(TimeSpan.FromTicks(1));
        await PassAsync();
        request.Status.ShouldBe(ContactRequestStatus.Expired);
        _fixture.Queued.Count.ShouldBe(1);
        _fixture.Queued[0].Kind.ShouldBe(EmailKind.ContactNotAccepted);
        _fixture.Queued[0].Request.ShouldBe(request.Id);
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-7")]
    public async Task EveryExpiry_QueuesExactlyOneNotAcceptedMail_AndWakesTheDispatcher()
    {
        Add(-TimeSpan.FromMinutes(1));
        Add(-TimeSpan.FromHours(2));

        await PassAsync();

        _fixture.Queued.Count.ShouldBe(2);
        _fixture.Queued.ShouldAllBe(mail => mail.Kind == EmailKind.ContactNotAccepted && mail.Recipient == _requester && mail.Counterpart == null);
        _fixture.Notifications.ShouldBe(1);
        _fixture.Commits.ShouldBe(1);
        _fixture.Journal.ShouldBe(["mail:ContactNotAccepted", "mail:ContactNotAccepted", "save", "commit"]);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public async Task ARequestAnsweredMeanwhile_IsSkipped_NoMail_NoCommit()
    {
        var request = Add(-TimeSpan.FromMinutes(1));
        _store.Setup(s => s.GetDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new DueRequest(request.Id, request.RequesterId)]);
        request.Status = ContactRequestStatus.Accepted;

        var next = await PassAsync();

        _fixture.Queued.ShouldBeEmpty();
        _fixture.Commits.ShouldBe(0);
        _fixture.Notifications.ShouldBe(0);
        next.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-5")]
    public async Task AnAlreadyExpiredRequest_IsNeverMailedAgain()
    {
        Add(-TimeSpan.FromMinutes(1));
        await PassAsync();
        _fixture.Queued.Count.ShouldBe(1);

        await PassAsync();

        _fixture.Queued.Count.ShouldBe(1);
        _fixture.Commits.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-5")]
    public async Task ManyDueRequests_AreStoredInBatchesOfAHundred_EachInItsOwnTransaction()
    {
        for (var i = 0; i < 250; i++)
        {
            Add(-TimeSpan.FromMinutes(1 + i));
        }

        await PassAsync();

        _fixture.Queued.Count.ShouldBe(250);
        _fixture.Commits.ShouldBe(3);
        _store.Verify(s => s.GetDueAsync(It.IsAny<DateTimeOffset>(), 100, It.IsAny<CancellationToken>()), Times.Exactly(3));
        _open.ShouldAllBe(request => request.Status == ContactRequestStatus.Expired);
    }

    [Fact]
    public async Task ABatchThatStoresNothing_EndsThePass_InsteadOfLooping()
    {
        var ids = Enumerable.Range(0, 100).Select(_ => new DueRequest(Guid.NewGuid(), _requester)).ToList();
        _store.Setup(s => s.GetDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(ids);

        await PassAsync();

        _store.Verify(s => s.GetDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Once);
        _fixture.Commits.ShouldBe(0);
    }

    // ---- purge ----

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public async Task EveryPass_PurgesFinishedNotAcceptedRequests_ClosedMoreThanThirtyDaysAgo()
    {
        _purged = 4;
        _purgedMails = 2;

        await PassAsync();

        _purgeCutoffs.ShouldBe([ContactFixture.Now.AddDays(-30)]);
        _failedCutoffs.ShouldBe([ContactFixture.Now.AddDays(-30)]);
        _logger.Collector.GetSnapshot().ShouldContain(record => record.Id.Id == 8823);
    }

    [Fact]
    public async Task ThePurgeAge_FollowsTheConfiguredRetention()
    {
        _fixture.Options.RetentionDays = 10;

        await PassAsync();

        _purgeCutoffs.ShouldBe([ContactFixture.Now.AddDays(-10)]);
    }

    [Fact]
    public async Task ThePurge_RunsAfterTheExpiries_AndNothingIsLoggedWhenNothingWasPurged()
    {
        Add(-TimeSpan.FromMinutes(1));

        await PassAsync();

        _store.Invocations.Select(i => i.Method.Name).ToList()
            .ShouldBe(["GetDueAsync", "PurgeFinishedAsync", "PurgeFailedMailsAsync", "GetEarliestOpenExpiryAsync", "GetOldestPurgeableAsync"]);
        _logger.Collector.GetSnapshot().ShouldNotContain(record => record.Id.Id == 8823);
        _logger.Collector.GetSnapshot().ShouldContain(record => record.Id.Id == 8822);
    }

    // ---- next wake-up ----

    [Fact]
    [Trait("AC", "FEAT-011/NFR-cost")]
    public async Task NoOpenRequest_MeansNoNextWakeUp_SoNoTimerRuns()
    {
        (await PassAsync()).ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-cost")]
    public async Task TheNextWakeUp_IsTheEarliestExpiryPlusTheBatchDelay()
    {
        Add(TimeSpan.FromDays(3));
        Add(TimeSpan.FromHours(30));

        (await PassAsync()).ShouldBe(ContactFixture.Now.AddHours(30) + _fixture.Options.ExpiryBatchDelay);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-cost")]
    public async Task ExpiriesCloserThanTheBatchDelay_AreOneWakeUp()
    {
        var first = Add(TimeSpan.FromHours(2));
        var second = Add(TimeSpan.FromHours(2) + TimeSpan.FromMinutes(10));

        var wake = (await PassAsync())!.Value;
        _fixture.Time.SetUtcNow(wake);
        var next = await PassAsync();

        first.Status.ShouldBe(ContactRequestStatus.Expired);
        second.Status.ShouldBe(ContactRequestStatus.Expired);
        next.ShouldBeNull();
        _fixture.Commits.ShouldBe(1);
    }

    [Fact]
    public async Task TheNextWakeUp_IsNeverInThePast()
    {
        _store.Setup(s => s.GetEarliestOpenExpiryAsync(It.IsAny<CancellationToken>())).ReturnsAsync((DateTimeOffset?)(ContactFixture.Now - TimeSpan.FromDays(1)));

        (await PassAsync()).ShouldBe(ContactFixture.Now);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public async Task AQuietSystem_WithOnlyPurgeableRows_WakesWhenTheOldestPassesRetention()
    {
        _oldestPurgeable = ContactFixture.Now.AddDays(-10);

        (await PassAsync()).ShouldBe(ContactFixture.Now.AddDays(20));
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public async Task TheNextWakeUp_IsTheEarlierOfTheExpiryAndThePurge()
    {
        Add(TimeSpan.FromDays(3));
        _oldestPurgeable = ContactFixture.Now.AddDays(-29);
        (await PassAsync()).ShouldBe(ContactFixture.Now.AddDays(1));

        _oldestPurgeable = ContactFixture.Now.AddDays(-1);
        (await PassAsync()).ShouldBe(ContactFixture.Now.AddDays(3) + _fixture.Options.ExpiryBatchDelay);
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-cost")]
    public async Task NothingOpenAndNothingPurgeable_MeansNoTimer()
    {
        (await PassAsync()).ShouldBeNull();
    }

    // ---- failures and metrics ----

    [Fact]
    public async Task ADatabaseFailure_Propagates_SoTheWorkerCanBackOff()
    {
        _store.Setup(s => s.GetDueAsync(It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("boom"));

        await Should.ThrowAsync<InvalidOperationException>(PassAsync);
    }

    [Fact]
    public async Task Metrics_CountTheExpiredRequests()
    {
        using var listener = new System.Diagnostics.Metrics.MeterListener();
        long total = 0;
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Name == "main.contact_requests.expired")
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, value, _, _) => total += value);
        listener.Start();
        Add(-TimeSpan.FromMinutes(1));
        Add(-TimeSpan.FromMinutes(2));

        await PassAsync();

        total.ShouldBe(2);
    }
}
