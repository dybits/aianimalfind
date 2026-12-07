using Main.Application.Abstractions;
using Main.Application.Email;
using Main.Application.Listings.ChipMatching;
using Main.Application.Listings.Matches;
using Main.Application.MatchEmails;
using Main.Application.Observability;
using Main.Domain.Email;
using Main.Domain.Listings;
using Main.Domain.MatchNotices;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace Main.UnitTests.TestSupport;

/// <summary>A unit of work that just runs the operation once (locks always granted) and counts saves.</summary>
internal sealed class FakeMatchUnitOfWork : IUnitOfWork
{
    public int Saves { get; private set; }

    public int Runs { get; private set; }

    public bool LockGranted { get; set; } = true;

    public async Task RunAsync(Func<CancellationToken, Task<bool>> operation, CancellationToken cancellationToken)
    {
        Runs++;
        await operation(cancellationToken);
    }

    public Task<bool> AcquireUserQuotaLockAsync(Guid userId, CancellationToken cancellationToken) => Task.FromResult(LockGranted);

    public Task<bool> AcquireListingContactLockAsync(Guid listingId, CancellationToken cancellationToken) => Task.FromResult(LockGranted);

    public Task<bool> AcquireMatchMailLockAsync(CancellationToken cancellationToken) => Task.FromResult(LockGranted);

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        Saves++;
        return Task.CompletedTask;
    }
}

/// <summary>The ledger in memory: what the EF store does, without a database (the unique pair key is checked on <see cref="Add"/>).</summary>
internal sealed class InMemoryMatchNoticeStore : IMatchNoticeStore
{
    public List<MatchNotice> Notices { get; } = [];

    public MatchNoticeCursor? Cursor { get; set; }

    public Task<MatchNoticeCursor?> GetCursorAsync(CancellationToken cancellationToken) => Task.FromResult(Cursor);

    public Task SetCursorAsync(DateTimeOffset watermark, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (Cursor is null)
        {
            Cursor = MatchNoticeCursor.Start(now);
        }

        Cursor.Advance(watermark);
        return Task.CompletedTask;
    }

    public Task<IReadOnlySet<PairKey>> GetExistingAsync(MatchNoticeSource source, IReadOnlyCollection<PairKey> pairs, CancellationToken cancellationToken)
    {
        IReadOnlySet<PairKey> set = Notices.Where(n => n.Source == source).Select(n => new PairKey(n.ListingId, n.CounterpartListingId)).Where(pairs.Contains).ToHashSet();
        return Task.FromResult(set);
    }

    public Task<IReadOnlyList<MatchNotice>> GetPendingAiForListingAsync(Guid listingId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<MatchNotice>>([.. Notices.Where(n => n.Source == MatchNoticeSource.Ai && n.State == MatchNoticeState.Pending && n.ListingId == listingId)]);

    public Task<IReadOnlyList<MatchNotice>> GetPendingAsync(MatchNoticeSource source, int take, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<MatchNotice>>([.. Notices.Where(n => n.Source == source && n.State == MatchNoticeState.Pending).OrderBy(n => n.DetectedAt).Take(take)]);

    public Task<int> CountQueuedAsync(Guid recipientUserId, MatchNoticeSource source, DateTimeOffset since, CancellationToken cancellationToken) =>
        Task.FromResult(Notices.Count(n => n.RecipientUserId == recipientUserId && n.Source == source && n.State == MatchNoticeState.Queued && n.QueuedAt >= since));

    public Task<IReadOnlyList<DateTimeOffset>> GetQueuedTimesAsync(DateTimeOffset since, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<DateTimeOffset>>([.. Notices.Where(n => n.State == MatchNoticeState.Queued && n.QueuedAt >= since).Select(n => n.QueuedAt!.Value)]);

    public Task<(int Count, DateTimeOffset? Oldest)> GetPendingSummaryAsync(CancellationToken cancellationToken)
    {
        var pending = Notices.Where(n => n.State == MatchNoticeState.Pending).ToList();
        return Task.FromResult((pending.Count, pending.Count == 0 ? (DateTimeOffset?)null : pending.Min(n => n.DetectedAt)));
    }

    public void Add(MatchNotice notice)
    {
        if (Notices.Any(n => n.ListingId == notice.ListingId && n.CounterpartListingId == notice.CounterpartListingId && n.Source == notice.Source))
        {
            throw new InvalidOperationException("Unique pair key violated.");
        }

        Notices.Add(notice);
    }

    public Task<int> DeleteForListingAsync(Guid listingId, CancellationToken cancellationToken) =>
        Task.FromResult(Notices.RemoveAll(n => n.ListingId == listingId || n.CounterpartListingId == listingId));

    public Task<int> DeleteForRecipientAsync(Guid recipientUserId, CancellationToken cancellationToken) =>
        Task.FromResult(Notices.RemoveAll(n => n.RecipientUserId == recipientUserId));
}

/// <summary>Facts and seeds as the test sets them; by default every pair is a live, verified, opted-in one with a recipient derived from the listing id.</summary>
internal sealed class FakeEligibilityQueries : IMatchEligibilityQueries
{
    public List<Guid> Seeds { get; } = [];

    public Dictionary<PairKey, Func<PairFacts, PairFacts>> Overrides { get; } = [];

    public int FactCalls { get; private set; }

    /// <summary>The recipient of a listing in tests: the listing id itself (every listing has its own author).</summary>
    public static Guid AuthorOf(Guid listingId) => listingId;

    public Task<IReadOnlyList<Guid>> GetChipSeedsAsync(DateTimeOffset since, int take, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Guid>>([.. Seeds.Take(take)]);

    public Task<IReadOnlyList<PairFacts>> GetFactsAsync(IReadOnlyCollection<PairKey> pairs, CancellationToken cancellationToken)
    {
        FactCalls++;
        return Task.FromResult<IReadOnlyList<PairFacts>>([.. pairs.Select(pair =>
        {
            var facts = new PairFacts(pair, true, AuthorOf(pair.ListingId), true, true, true, false, true, false, true, true, false, false);
            return Overrides.TryGetValue(pair, out var change) ? change(facts) : facts;
        })]);
    }
}

internal sealed class RecordingOutbox : IEmailOutboxWriter
{
    public List<(EmailKind Kind, Guid NoticeId, Guid Recipient)> Match { get; } = [];

    public void Queue(EmailKind kind, Guid recipientUserId, Guid? counterpartUserId, Guid? contactRequestId, DateTimeOffset now) =>
        throw new NotSupportedException();

    public void QueueMatch(EmailKind kind, Guid matchNoticeId, Guid recipientUserId, DateTimeOffset now) => Match.Add((kind, matchNoticeId, recipientUserId));

    public List<Guid> RetentionWarnings { get; } = [];

    public void QueueRetentionWarning(Guid recipientUserId, DateTimeOffset now) => RetentionWarnings.Add(recipientUserId);
}

internal sealed class CountingSequentialIds : ISequentialIdGenerator
{
    private int _next;

    public Guid NewId() => new(++_next, 0, 0, [0, 0, 0, 0, 0, 0, 0, 1]);
}

internal sealed class FakeChangeFeed : IAiResultsChangeFeed
{
    public List<ChangedResult> Documents { get; } = [];

    public bool Fail { get; set; }

    public int Calls { get; private set; }

    public DateTimeOffset? LastSince { get; private set; }

    public Task<IReadOnlyList<ChangedResult>?> ListChangedAsync(DateTimeOffset since, int max, CancellationToken cancellationToken)
    {
        Calls++;
        LastSince = since;
        if (Fail)
        {
            return Task.FromResult<IReadOnlyList<ChangedResult>?>(null);
        }

        return Task.FromResult<IReadOnlyList<ChangedResult>?>([.. Documents.Where(d => d.LastModified >= since).OrderBy(d => d.LastModified).Take(max)]);
    }
}

/// <summary>Wires the match-mail pipeline over the in-memory fakes.</summary>
internal sealed class MatchWorld : IDisposable
{
    public static readonly DateTimeOffset Start = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    private readonly TestMeterFactory _meters = new();

    public MatchWorld(MatchEmailOptions? options = null)
    {
        Options = options ?? new MatchEmailOptions();
        Time = new FakeTimeProvider(Start);
        Metrics = new MainMetrics(_meters);
        var settings = Microsoft.Extensions.Options.Options.Create(Options);
        Detector = new NoticeDetector(Store, Queries, Ids, Time, Metrics, new FakeLogger<NoticeDetector>());
        Chip = new ChipNoticeSweep(Queries, ChipQueries.Object, Detector, Uow, Time, settings);
        Scan = new AiResultsNoticeScan(Feed, Reader.Object, Store, Detector, Uow, State, Time, settings, Metrics, new FakeLogger<AiResultsNoticeScan>());
        Queue = new NoticeQueuePass(Store, Queries, Uow, Outbox, Signal.Object, Time, settings, Metrics, new FakeLogger<NoticeQueuePass>());
        Pass = new MatchMailPass(Store, Chip, Scan, Queue, State, Uow, Time, settings, Metrics, new FakeLogger<MatchMailPass>());
        Signal.Setup(s => s.Notify());
    }

    public MatchEmailOptions Options { get; }

    public FakeTimeProvider Time { get; }

    public MainMetrics Metrics { get; }

    public InMemoryMatchNoticeStore Store { get; } = new();

    public FakeEligibilityQueries Queries { get; } = new();

    public FakeMatchUnitOfWork Uow { get; } = new();

    public RecordingOutbox Outbox { get; } = new();

    public CountingSequentialIds Ids { get; } = new();

    public FakeChangeFeed Feed { get; } = new();

    public MatchMailState State { get; } = new();

    public Mock<IChipMatchQueries> ChipQueries { get; } = new();

    public Mock<IAiResultsReader> Reader { get; } = new();

    public Mock<IEmailDispatchSignal> Signal { get; } = new();

    public NoticeDetector Detector { get; }

    public ChipNoticeSweep Chip { get; }

    public AiResultsNoticeScan Scan { get; }

    public NoticeQueuePass Queue { get; }

    internal MatchMailPass Pass { get; }

    public static Guid Listing(int n) => new(n, 0, 0, [0, 0, 0, 0, 0, 0, 0, 2]);

    /// <summary>Makes the chip query answer <paramref name="counterparts"/> for the listing.</summary>
    public void ChipCounterparts(Guid listing, params Guid[] counterparts) =>
        ChipQueries.Setup(q => q.FindForStaffAsync(listing, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChipCounterpartRows([.. counterparts.Select(Row)], false));

    /// <summary>Publishes a result document of <paramref name="listing"/> with the given counterparts and scores (0 to 1) at <paramref name="modified"/>.</summary>
    public void Document(Guid listing, DateTimeOffset modified, params (Guid Counterpart, double Score)[] matches) => Document(listing, modified, false, matches);

    /// <summary>Publishes a result document that the AI service flagged as recomputed (a scoring change, FEAT-032) or not.</summary>
    public void Document(Guid listing, DateTimeOffset modified, bool recomputed, params (Guid Counterpart, double Score)[] matches) => Document(listing, modified, recomputed, "test-scoring", matches);

    /// <summary>Publishes a document that may still be on an older scale: it carries no scoring fingerprint (an older service, or a sweep that has not finished).</summary>
    public void DocumentWithoutScoring(Guid listing, DateTimeOffset modified, params (Guid Counterpart, double Score)[] matches) => Document(listing, modified, false, null, matches);

    private void Document(Guid listing, DateTimeOffset modified, bool recomputed, string? scoring, (Guid Counterpart, double Score)[] matches)
    {
        Feed.Documents.RemoveAll(d => d.ListingId == listing);
        Feed.Documents.Add(new ChangedResult(listing, modified));
        var items = matches.Select(m => new AiMatchItem(m.Counterpart, m.Score, "under-2km", 1, ["lookalike"])).ToList();
        Reader.Setup(r => r.ReadMatchesAsync(listing, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AiResultsRead(AiResultsStatus.Read, new AiMatchesDocument("done", null, items, recomputed, scoring)));
    }

    public void Dispose() => _meters.Dispose();

    private static ChipCounterpartRow Row(Guid id) =>
        new(id, "title", ListingType.Found, Species.Dog, new DateOnly(2026, 11, 20), "area", 0, 0, null, null);
}
