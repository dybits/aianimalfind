using Main.Application.Abstractions;
using Main.Application.ContactRequests;
using Main.Application.Listings;
using Main.Application.Moderation;
using Main.Application.Observability;
using Main.Domain.Listings;
using Main.Domain.Moderation;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.TestSupport;

/// <summary>
/// The collaborators of the three moderator actions, all strict. The unit of work runs the operation once (or twice for the lost
/// commit answer); the audit writer and the report port record what was added or resolved, so a test states exactly what was written.
/// </summary>
internal sealed class ModerationFixture : IDisposable
{
    public static readonly Guid Moderator = Guid.Parse("aaaaaaaa-0000-0000-0000-00000000000a");
    public const string ModeratorEmail = "moderator@example.com";
    public const string AuthorEmail = "author@example.com";

    public Mock<IUnitOfWork> UnitOfWork { get; } = new(MockBehavior.Strict);

    public Mock<IListingRepository> Listings { get; } = new(MockBehavior.Strict);

    public Mock<IReportRepository> Reports { get; } = new(MockBehavior.Strict);

    public Mock<IModerationAuditWriter> Audit { get; } = new(MockBehavior.Strict);

    public Mock<ISequentialIdGenerator> Ids { get; } = new(MockBehavior.Strict);

    public Mock<IListingQueries> ListingQueries { get; } = new(MockBehavior.Strict);

    public Mock<IModerationQueries> ModerationQueries { get; } = new(MockBehavior.Strict);

    public Mock<IQuotaCounter> Quota { get; } = new(MockBehavior.Strict);

    /// <summary>The contact request lifecycle hook (FEAT-011); loose.</summary>
    public Mock<IContactRequestLifecycle> Lifecycle { get; } = new();

    public ListingsOptions Options { get; } = new();

    /// <summary>The author's Active listings as the quota counter reports them.</summary>
    public int ActiveCount { get; set; }

    /// <summary>False makes the author's quota lock time out.</summary>
    public bool LockGranted { get; set; } = true;

    /// <summary>"lock" and "count" in the order they happened (kept apart from <see cref="Journal"/>, which stays about saves).</summary>
    public List<string> QuotaSteps { get; } = [];

    public FakeTimeProvider Time { get; } = new(ListingBuilder.Now);

    public TestMeterFactory Meters { get; } = new();

    public FakeLogger<ModerationActionRunner> Logger { get; } = new();

    /// <summary>The listing ids of the <c>ListingStateChangedV1</c> rows written.</summary>
    public List<Guid> OutboxRows { get; } = [];

    public Mock<IOutbox> Outbox { get; } = new();

    public Mock<IListingStateSignal> Signal { get; } = new();

    /// <summary>The chip collaborators of the fan-out; by default no counterparts.</summary>
    public Mock<Main.Application.Listings.ChipMatching.IChipMatchQueries> ChipQueries { get; } = new();

    public Mock<Main.Application.Listings.ChipMatching.IAiSignals> AiSignals { get; } = new();

    public List<ModerationAction> AuditEntries { get; } = [];

    public List<string> Journal { get; } = [];

    public int Commits { get; private set; }

    public void Dispose() => Meters.Dispose();

    public ModerationActionRunner Runner()
    {
        Outbox.Setup(o => o.AddListingStateChanged(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>()))
            .Callback<Guid, DateTimeOffset>((listingId, _) => OutboxRows.Add(listingId));
        return NewRunner();
    }

    private ModerationActionRunner NewRunner() => new(
        new ModerationReasonValidator(),
        UnitOfWork.Object,
        Listings.Object,
        Reports.Object,
        Audit.Object,
        Ids.Object,
        ListingQueries.Object,
        ModerationQueries.Object,
        Quota.Object,
        Lifecycle.Object,
        Outbox.Object,
        Signal.Object,
        FanOut(),
        Microsoft.Extensions.Options.Options.Create(Options),
        Time,
        Metrics,
        Logger);

    private MainMetrics? _metrics;

    private MainMetrics Metrics => _metrics ??= new MainMetrics(Meters);

    public ModerationFixture()
    {
        ChipQueries.Setup(q => q.GetFanOutIdsAsync(It.IsAny<string>(), It.IsAny<ListingType>(), It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
    }

    public Main.Application.Listings.ChipMatching.ChipFanOut FanOut()
    {
        return new(
            ChipQueries.Object,
            Outbox.Object,
            AiSignals.Object,
            Microsoft.Extensions.Options.Options.Create(new Main.Application.Listings.ChipMatching.ChipMatchingOptions()),
            Metrics,
            new Microsoft.Extensions.Logging.Testing.FakeLogger<Main.Application.Listings.ChipMatching.ChipFanOut>());
    }

    public RemoveListingHandler Remove() => new(Runner());

    public RestoreListingHandler Restore() => new(Runner());

    public DismissReportsHandler Dismiss() => new(Runner());

    public static ModerationCommand Command(string? reason = "Offensive content", Guid? listing = null) =>
        new(Moderator, ModeratorEmail, listing ?? ListingBuilder.ListingId, reason);

    /// <param name="status">The stored status.</param>
    /// <param name="removedFrom">For a Removed listing: the status it had before (Active or Closed).</param>
    public static Listing StoredListing(ListingStatus status = ListingStatus.Active, ListingStatus removedFrom = ListingStatus.Active)
    {
        var listing = ManageListingFixture.StoredListing();
        if (status == ListingStatus.Closed || (status == ListingStatus.Removed && removedFrom == ListingStatus.Closed))
        {
            listing.Close(CloseReason.Reunited, ListingBuilder.Now);
        }

        if (status == ListingStatus.Removed)
        {
            listing.Remove("Earlier removal", ListingBuilder.Now);
        }

        return listing;
    }

    public static ListingReport OpenReport(ReportReason reason = ReportReason.OffensiveContent) =>
        ListingReport.Create(Guid.NewGuid(), ListingBuilder.ListingId, Guid.NewGuid(), reason, null, ListingBuilder.Now.AddMinutes(-30));

    /// <summary>
    /// The listing and its open reports as the unit of work loads them; <paramref name="saveFailure"/> is thrown by the save. The
    /// operation runs once.
    /// </summary>
    public ModerationFixture WithStored(Listing? stored, IReadOnlyList<ListingReport>? openReports = null, Exception? saveFailure = null)
    {
        UnitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>(async (operation, token) =>
            {
                if (await operation(token))
                {
                    Commits++;
                }
            });
        UnitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                Journal.Add("save");
                return saveFailure is null ? Task.CompletedTask : Task.FromException(saveFailure);
            });
        Listings.Setup(l => l.GetForUpdateAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(stored);
        UnitOfWork.Setup(u => u.AcquireUserQuotaLockAsync(ListingBuilder.AuthorId, It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                QuotaSteps.Add("lock");
                return Task.FromResult(LockGranted);
            });
        Quota.Setup(q => q.GetAsync(ListingBuilder.AuthorId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                QuotaSteps.Add("count");
                return Task.FromResult(new ListingQuota(0, null, ActiveCount));
            });
        Reports.Setup(r => r.GetOpenAsync(ListingBuilder.ListingId, It.IsAny<CancellationToken>())).ReturnsAsync(openReports ?? []);
        Audit.Setup(a => a.Add(It.IsAny<ModerationAction>())).Callback<ModerationAction>(AuditEntries.Add);
        Audit.Setup(a => a.ExistsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => AuditEntries.Count > 0);
        Ids.Setup(i => i.NewId()).Returns(() => Guid.NewGuid());
        return this;
    }

    /// <summary>Makes the unit of work run the operation twice, as after a lost commit answer: the second run finds the first run's audit entry.</summary>
    public void UnitTestRunTwice() =>
        UnitOfWork.Setup(u => u.RunAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns<Func<CancellationToken, Task<bool>>, CancellationToken>(async (operation, token) =>
            {
                await operation(token);
                if (await operation(token))
                {
                    Commits++;
                }
            });

    /// <summary>The read ports that rebuild the staff view after a successful action.</summary>
    public ModerationFixture WithStaffView(Listing listing, IReadOnlyList<StaffReportRow>? reports = null, IReadOnlyList<AuditRow>? audit = null)
    {
        ListingQueries.Setup(q => q.GetPublicAsync(listing.Id, It.IsAny<CancellationToken>())).ReturnsAsync(() => ManageListingFixture.RowOf(listing));
        ListingQueries.Setup(q => q.GetAuthorOnlyAsync(listing.Id, listing.AuthorId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new AuthorOnlyRow(
                listing.Location.Latitude,
                listing.Location.Longitude,
                listing.ChipNumber,
                listing.CloseReason,
                listing.ClosedAt,
                listing.RemovalReason,
                listing.RemovedAt,
                listing.Version,
                listing.RadiusMetres));
        ListingQueries.Setup(q => q.GetAuthorEmailAsync(listing.AuthorId, It.IsAny<CancellationToken>())).ReturnsAsync(AuthorEmail);
        ModerationQueries.Setup(q => q.GetReportsAsync(listing.Id, It.IsAny<CancellationToken>())).ReturnsAsync(reports ?? []);
        ModerationQueries.Setup(q => q.GetAuditAsync(listing.Id, It.IsAny<CancellationToken>())).ReturnsAsync(audit ?? []);
        return this;
    }
}
