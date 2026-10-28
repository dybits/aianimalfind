using Main.Application.Abstractions;
using Main.Application.ContactRequests;
using Main.Application.ContactRequests.Expiry;
using Main.Application.Email;
using Main.Application.Observability;
using Main.Domain.ContactRequests;
using Main.Domain.Email;
using Main.Domain.Listings;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.TestSupport;

/// <summary>
/// The collaborators of the contact request use cases. The unit of work runs the operation once and records "lock", "save" and the commit
/// in <see cref="Journal"/> together with the other port calls, so a test can state the order. Queued e-mails and added requests are
/// captured, not mocked away.
/// </summary>
internal sealed class ContactFixture : IDisposable
{
    public static readonly Guid Requester = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002");
    public static readonly Guid Author = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    public static readonly Guid Stranger = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000009");
    public static readonly Guid Target = Guid.Parse("11111111-0000-0000-0000-000000000001");
    public static readonly Guid Own1 = Guid.Parse("22222222-0000-0000-0000-000000000001");
    public static readonly Guid Own2 = Guid.Parse("22222222-0000-0000-0000-000000000002");
    public static readonly Guid Own3 = Guid.Parse("22222222-0000-0000-0000-000000000003");
    public static readonly Guid NewRequestId = Guid.Parse("cccccccc-0000-0000-0000-0000000000aa");
    public const string RequesterEmail = "requester.private@example.com";
    public static readonly DateTimeOffset Now = new(2026, 10, 28, 10, 0, 0, TimeSpan.Zero);

    public Mock<IUnitOfWork> UnitOfWork { get; } = new(MockBehavior.Strict);

    public Mock<IContactRequestRepository> Requests { get; } = new(MockBehavior.Strict);

    public Mock<IContactRequestQueries> Queries { get; } = new(MockBehavior.Strict);

    public Mock<IAuthorDirectory> Authors { get; } = new(MockBehavior.Strict);

    public Mock<IEmailOutboxWriter> Mails { get; } = new(MockBehavior.Strict);

    public Mock<IEmailDispatchSignal> Signal { get; } = new(MockBehavior.Strict);

    public Mock<ISequentialIdGenerator> Ids { get; } = new(MockBehavior.Strict);

    public Mock<IContactRequestExpirySignal> ExpirySignal { get; } = new(MockBehavior.Loose);

    public int ExpiryNotifications { get; private set; }

    public FakeTimeProvider Time { get; } = new(Now);

    public ContactRequestsOptions Options { get; } = new();

    public TestMeterFactory Meters { get; } = new();

    public List<string> Journal { get; } = [];

    public List<ContactRequest> Added { get; } = [];

    public List<(EmailKind Kind, Guid Recipient, Guid? Counterpart, Guid? Request, DateTimeOffset At)> Queued { get; } = [];

    public int Commits { get; private set; }

    public int Notifications { get; private set; }

    public Exception? SaveFailure { get; set; }

    public bool LockGranted { get; set; } = true;

    public bool ListingLockGranted { get; set; } = true;

    public List<Guid> ListingLocks { get; } = [];

    public Exception? UpsertFailure { get; set; }

    private MainMetrics? _metrics;

    public MainMetrics Metrics => _metrics ??= new MainMetrics(Meters);

    public void Dispose() => Meters.Dispose();

    /// <summary>Wires every port with the happy-path behaviour; a test overrides what it is about (Moq: the last setup wins).</summary>
    public ContactFixture WithTransaction()
    {
        UnitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>(async (operation, token) =>
            {
                if (await operation(token))
                {
                    Commits++;
                    Journal.Add("commit");
                }
                else
                {
                    Journal.Add("rollback");
                }
            });
        UnitOfWork.Setup(u => u.AcquireUserQuotaLockAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                Journal.Add("lock");
                return Task.FromResult(LockGranted);
            });
        UnitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                Journal.Add("save");
                return SaveFailure is null ? Task.CompletedTask : Task.FromException(SaveFailure);
            });
        UnitOfWork.Setup(u => u.AcquireListingContactLockAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns<Guid, CancellationToken>((id, _) =>
            {
                Journal.Add("listing-lock");
                ListingLocks.Add(id);
                return Task.FromResult(ListingLockGranted);
            });
        Authors.Setup(a => a.UpsertAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                Journal.Add("upsert");
                return UpsertFailure is null ? Task.CompletedTask : Task.FromException(UpsertFailure);
            });
        Mails.Setup(m => m.Queue(It.IsAny<EmailKind>(), It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<Guid?>(), It.IsAny<DateTimeOffset>()))
            .Callback<EmailKind, Guid, Guid?, Guid?, DateTimeOffset>((kind, recipient, counterpart, request, at) =>
            {
                Journal.Add("mail:" + kind);
                Queued.Add((kind, recipient, counterpart, request, at));
            });
        Signal.Setup(s => s.Notify()).Callback(() => Notifications++);
        ExpirySignal.Setup(s => s.Notify()).Callback(() => ExpiryNotifications++);
        Ids.Setup(i => i.NewId()).Returns(NewRequestId);
        Requests.Setup(r => r.Add(It.IsAny<ContactRequest>())).Callback<ContactRequest>(request =>
        {
            Journal.Add("add");
            Added.Add(request);
        });
        return this;
    }

    public static ContactListingFacts Facts(Guid id, Guid author, ListingStatus status = ListingStatus.Active, bool deleted = false, bool erased = false) =>
        new(id, author, status, deleted, erased);

    /// <summary>The target and the requester's two listings are all fine.</summary>
    public ContactFixture WithHappyReads(int usedToday = 0, DateTimeOffset? oldest = null, params ContactRequest[] pair)
    {
        WithListings(Facts(Target, Author), Facts(Own1, Requester), Facts(Own2, Requester), Facts(Own3, Requester));
        Requests.Setup(r => r.GetPairForUpdateAsync(Requester, Target, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                Journal.Add("pair");
                return Task.FromResult<IReadOnlyList<ContactRequest>>(pair);
            });
        Queries.Setup(q => q.GetUsageAsync(Requester, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                Journal.Add("usage");
                return Task.FromResult(new RequestUsage(usedToday, oldest));
            });
        return this;
    }

    public ContactFixture WithListings(params ContactListingFacts[] facts)
    {
        Queries.Setup(q => q.GetListingFactsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .Returns<IReadOnlyCollection<Guid>, CancellationToken>((ids, _) =>
            {
                Journal.Add("facts");
                return Task.FromResult<IReadOnlyList<ContactListingFacts>>([.. facts.Where(fact => ids.Contains(fact.Id))]);
            });
        return this;
    }

    /// <summary>A stored request of the pair (requester, target) created <paramref name="age"/> ago.</summary>
    public static ContactRequest PairRequest(TimeSpan age, Action<ContactRequest, DateTimeOffset>? end = null, Guid? id = null, TimeSpan? lifetime = null)
    {
        var created = Now - age;
        var request = ContactRequest.Create(
            id ?? Guid.NewGuid(), ContactRequestOrigin.ListingContact, Target, Author, Requester, [Own1], 1, created, lifetime ?? TimeSpan.FromDays(7));
        end?.Invoke(request, created);
        return request;
    }
}
