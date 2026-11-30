using Main.Application.MatchEmails;
using Main.Domain.Email;
using Main.Domain.MatchNotices;
using Main.UnitTests.TestSupport;
using Microsoft.Extensions.Options;
using Moq;

namespace Main.UnitTests.Application.MatchEmails;

/// <summary>The chip sweep, the AI results scan, the queue pass and the pass that ties them (FEAT-025 T3), over in-memory fakes.</summary>
public sealed class MatchEmailsPassTests : IDisposable
{
    private static readonly Guid _a = MatchWorld.Listing(1);
    private static readonly Guid _b = MatchWorld.Listing(2);
    private static readonly Guid _c = MatchWorld.Listing(3);
    private static readonly Guid _d = MatchWorld.Listing(4);

    private readonly MatchWorld _world = new();

    public void Dispose() => _world.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static PairKey Pair(Guid listing, Guid counterpart) => new(listing, counterpart);

    private void Baselined() => _world.Store.Cursor = MatchNoticeCursor.Start(MatchWorld.Start.AddDays(-1));

    // ---- options ----

    [Fact]
    [Trait("AC", "FEAT-025/T3")]
    public void Options_Defaults_AreValid() =>
        new MatchEmailOptionsValidator().Validate(null, new MatchEmailOptions()).Succeeded.ShouldBeTrue();

    [Theory]
    [Trait("AC", "FEAT-025/T3")]
    [InlineData(nameof(MatchEmailOptions.StrongScorePercent), 49)]
    [InlineData(nameof(MatchEmailOptions.StrongScorePercent), 101)]
    [InlineData(nameof(MatchEmailOptions.AiDailyCapPerRecipient), 0)]
    [InlineData(nameof(MatchEmailOptions.MaxMatchMailsQueuedPerHour), 9)]
    [InlineData(nameof(MatchEmailOptions.CarryMaxAgeDays), 61)]
    [InlineData(nameof(MatchEmailOptions.MaxDocumentsPerPass), 201)]
    [InlineData(nameof(MatchEmailOptions.ChipSweepWindowDays), 0)]
    [InlineData(nameof(MatchEmailOptions.MaxChipCounterpartsPerListing), 21)]
    public void Options_OutOfRange_FailsNamingOnlyTheKey(string key, int value)
    {
        var options = new MatchEmailOptions();
        typeof(MatchEmailOptions).GetProperty(key)!.SetValue(options, value);

        var result = new MatchEmailOptionsValidator().Validate(null, options);

        result.Failed.ShouldBeTrue();
        result.FailureMessage!.ShouldContain($"MatchEmails:{key}");
    }

    [Fact]
    [Trait("AC", "FEAT-025/T3")]
    public void Options_BadPollInterval_Fails()
    {
        var result = new MatchEmailOptionsValidator().Validate(null, new MatchEmailOptions { PollInterval = TimeSpan.FromSeconds(5) });

        result.FailureMessage!.ShouldContain("MatchEmails:PollInterval");
    }

    // ---- eligibility ----

    private static PairFacts Facts(Func<PairFacts, PairFacts>? change = null)
    {
        var facts = new PairFacts(Pair(_a, _b), true, _a, true, true, true, false, true, false, true, true, false, false);
        return change is null ? facts : change(facts);
    }

    public static TheoryData<string, MatchNoticeSource, bool, MatchSkipReason?, bool> EligibilityRows() => new()
    {
        { "all fine ai", MatchNoticeSource.Ai, false, null, false },
        { "all fine chip", MatchNoticeSource.Chip, false, null, false },
        { "listing ended", MatchNoticeSource.Chip, false, MatchSkipReason.NotEligible, false },
        { "erased", MatchNoticeSource.Chip, false, MatchSkipReason.RecipientErased, false },
        { "opted out ai", MatchNoticeSource.Ai, false, MatchSkipReason.OptedOut, false },
        { "opted out chip ignored", MatchNoticeSource.Chip, false, null, false },
        { "dismissed ai", MatchNoticeSource.Ai, false, MatchSkipReason.Dismissed, false },
        { "dismissed chip ignored", MatchNoticeSource.Chip, false, null, false },
        { "chip hold ai", MatchNoticeSource.Ai, false, MatchSkipReason.ChipHold, false },
        { "chip hold ai at send ignored", MatchNoticeSource.Ai, true, null, false },
        { "unverified holds", MatchNoticeSource.Chip, false, null, true },
    };

    [Theory]
    [MemberData(nameof(EligibilityRows))]
    [Trait("AC", "FEAT-025/US-1")]
    [Trait("AC", "FEAT-025/US-2")]
    public void Eligibility_Matrix(string scenario, MatchNoticeSource source, bool atSend, MatchSkipReason? expectedSkip, bool expectedHold)
    {
        var facts = scenario switch
        {
            "listing ended" => Facts(f => f with { CounterpartLive = false }),
            "erased" => Facts(f => f with { RecipientErased = true }),
            "opted out ai" or "opted out chip ignored" => Facts(f => f with { AiOptedIn = false }),
            "dismissed ai" or "dismissed chip ignored" => Facts(f => f with { Dismissed = true }),
            "chip hold ai" or "chip hold ai at send ignored" => Facts(f => f with { ChipHold = true }),
            "unverified holds" => Facts(f => f with { RecipientVerified = false }),
            _ => Facts(),
        };

        var decision = MatchNoticeEligibility.Evaluate(source, facts, atSend);

        decision.SkipReason.ShouldBe(expectedSkip);
        decision.Hold.ShouldBe(expectedHold);
    }

    [Theory]
    [Trait("AC", "FEAT-025/US-1")]
    [InlineData(false, true, true, false, true)]
    [InlineData(true, false, true, false, true)]
    [InlineData(true, true, false, false, true)]
    [InlineData(true, true, true, true, true)]
    public void Eligibility_NotLiveOrSameAuthorOrUnknown_IsNotEligible(bool known, bool live, bool opposite, bool same, bool counterpartLive)
    {
        var facts = Facts(f => f with { Known = known, ListingLive = live, OppositeTypes = opposite, SameAuthor = same, CounterpartLive = counterpartLive });

        MatchNoticeEligibility.Evaluate(MatchNoticeSource.Ai, facts).SkipReason.ShouldBe(MatchSkipReason.NotEligible);
    }

    // ---- chip sweep ----

    [Fact]
    [Trait("AC", "FEAT-025/US-1")]
    public async Task ChipSweep_NewChipPair_CreatesTwoPendingNotices()
    {
        _world.Queries.Seeds.Add(_a);
        _world.ChipCounterparts(_a, _b);

        var result = await _world.Chip.RunAsync(baseline: false, Ct);

        result.Pending.ShouldBe(2);
        _world.Store.Notices.Count.ShouldBe(2);
        _world.Store.Notices.ShouldAllBe(n => n.Source == MatchNoticeSource.Chip && n.State == MatchNoticeState.Pending && n.ScorePercent == null);
        _world.Store.Notices.Select(n => n.RecipientUserId).ShouldBe([_a, _b], ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-1")]
    public async Task ChipSweep_PairAlreadyInLedger_CreatesNothing()
    {
        _world.Queries.Seeds.AddRange([_a, _b]);
        _world.ChipCounterparts(_a, _b);
        _world.ChipCounterparts(_b, _a);

        await _world.Chip.RunAsync(false, Ct);
        var second = await _world.Chip.RunAsync(false, Ct);

        second.Pending.ShouldBe(0);
        _world.Store.Notices.Count.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-1")]
    public async Task ChipSweep_IneligibleSideAtDetection_IsSkippedAndNeverRevived()
    {
        _world.Queries.Seeds.Add(_a);
        _world.ChipCounterparts(_a, _b);
        _world.Queries.Overrides[Pair(_b, _a)] = f => f with { ListingLive = false };

        await _world.Chip.RunAsync(false, Ct);

        _world.Store.Notices.Single(n => n.ListingId == _b).SkipReason.ShouldBe(MatchSkipReason.NotEligible);
        _world.Store.Notices.Single(n => n.ListingId == _a).State.ShouldBe(MatchNoticeState.Pending);
        _world.Queries.Overrides.Clear();
        await _world.Chip.RunAsync(false, Ct);
        _world.Store.Notices.Single(n => n.ListingId == _b).State.ShouldBe(MatchNoticeState.Skipped);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-1")]
    public async Task ChipSweep_NoSeeds_DoesNotOpenAUnitOfWork()
    {
        await _world.Chip.RunAsync(false, Ct);

        _world.Uow.Runs.ShouldBe(0);
    }

    // ---- AI scan ----

    [Fact]
    [Trait("AC", "FEAT-025/US-2")]
    public async Task Scan_Score83_CreatesThePendingNoticeOfTheDocumentsOwnSide_WithTheShownPercent()
    {
        Baselined();
        _world.State.Initialised = true;
        _world.State.Baselined = true;
        _world.Document(_a, MatchWorld.Start, (_b, 0.834));

        var result = await _world.Scan.RunAsync(false, Ct);

        result.Detected.Pending.ShouldBe(1);
        _world.Store.Notices.ShouldAllBe(n => n.Source == MatchNoticeSource.Ai && n.ScorePercent == 83 && n.State == MatchNoticeState.Pending && n.ListingId == _a && n.RecipientUserId == _a);
    }

    [Theory]
    [Trait("AC", "FEAT-025/US-2")]
    [InlineData(0.794, 0)]
    [InlineData(0.795, 1)]
    [InlineData(0.80, 1)]
    [InlineData(1.0, 1)]
    public async Task Scan_StrongLine_IsTheShownWholePercentage(double score, int expectedNotices)
    {
        _world.Document(_a, MatchWorld.Start, (_b, score));

        await _world.Scan.RunAsync(false, Ct);

        _world.Store.Notices.Count.ShouldBe(expectedNotices);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-2")]
    public async Task Scan_Twice_StillOneRowPerSide()
    {
        _world.Document(_a, MatchWorld.Start, (_b, 0.9));
        await _world.Scan.RunAsync(false, Ct);
        _world.Document(_b, MatchWorld.Start.AddSeconds(5), (_a, 0.9));

        await _world.Scan.RunAsync(false, Ct);

        _world.Store.Notices.Count.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-2")]
    public async Task Scan_ASideIneligibleAtDetection_IsNeverMailedLater()
    {
        _world.Queries.Overrides[Pair(_a, _b)] = f => f with { AiOptedIn = false };
        _world.Document(_a, MatchWorld.Start, (_b, 0.9));

        await _world.Scan.RunAsync(false, Ct);
        _world.Queries.Overrides.Clear();
        _world.Document(_a, MatchWorld.Start.AddMinutes(10), (_b, 0.95));
        await _world.Scan.RunAsync(false, Ct);

        _world.Store.Notices.Single(n => n.ListingId == _a).SkipReason.ShouldBe(MatchSkipReason.OptedOut);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-2")]
    public async Task Scan_PendingRowNoLongerStrong_Lapses_AndStrongOneIsRefreshed()
    {
        _world.Document(_a, MatchWorld.Start, (_b, 0.9), (_c, 0.85));
        await _world.Scan.RunAsync(false, Ct);
        _world.Document(_a, MatchWorld.Start.AddMinutes(5), (_b, 0.60), (_c, 0.92));

        await _world.Scan.RunAsync(false, Ct);

        _world.Store.Notices.Single(n => n.ListingId == _a && n.CounterpartListingId == _b).SkipReason.ShouldBe(MatchSkipReason.NoLongerStrong);
        _world.Store.Notices.Single(n => n.ListingId == _a && n.CounterpartListingId == _c).ScorePercent.ShouldBe(92);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-2")]
    public async Task Scan_UnknownListing_CreatesNoRow()
    {
        _world.Queries.Overrides[Pair(_a, _b)] = f => f with { Known = false };
        _world.Queries.Overrides[Pair(_b, _a)] = f => f with { Known = false };
        _world.Document(_a, MatchWorld.Start, (_b, 0.9));

        var result = await _world.Scan.RunAsync(false, Ct);

        result.Detected.Unknown.ShouldBe(1);
        _world.Store.Notices.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-025/NFR-Availability")]
    public async Task Scan_UnchangedDocumentSeenBefore_IsNotReadAgain()
    {
        _world.Document(_a, MatchWorld.Start, (_b, 0.9));
        await _world.Scan.RunAsync(false, Ct);
        _world.Reader.Invocations.Clear();

        var again = await _world.Scan.RunAsync(false, Ct);

        again.Documents.ShouldBe(0);
        _world.Reader.Invocations.Count.ShouldBe(0);
        _world.Uow.Runs.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-025/NFR-Availability")]
    public async Task Scan_ListFails_ReportsFailure_AndWritesNothing()
    {
        _world.Feed.Fail = true;

        var result = await _world.Scan.RunAsync(false, Ct);

        result.Failed.ShouldBeTrue();
        _world.Uow.Runs.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-025/NFR-Availability")]
    public async Task Scan_StartsBeforeTheWatermarkByTheOverlap()
    {
        _world.State.Watermark = MatchWorld.Start;

        await _world.Scan.RunAsync(false, Ct);

        _world.Feed.LastSince.ShouldBe(MatchWorld.Start - _world.Options.WatermarkOverlap);
    }

    [Fact]
    [Trait("AC", "FEAT-025/NFR-Availability")]
    public async Task Scan_CapsTheDocumentsPerPass_AndMovesTheWatermarkOnlyPastThoseRead()
    {
        var world = new MatchWorld(new MatchEmailOptions { MaxDocumentsPerPass = 2 });
        for (var i = 0; i < 5; i++)
        {
            world.Document(MatchWorld.Listing(10 + i), MatchWorld.Start.AddMinutes(i), (MatchWorld.Listing(50 + i), 0.9));
        }

        var first = await world.Scan.RunAsync(false, Ct);

        first.Documents.ShouldBe(2);
        world.State.Watermark.ShouldBe(MatchWorld.Start.AddMinutes(1));
        var total = first.Documents;
        for (var pass = 0; pass < 5; pass++)
        {
            total += (await world.Scan.RunAsync(false, Ct)).Documents;
        }

        total.ShouldBe(5);
        world.Dispose();
    }

    [Fact]
    [Trait("AC", "FEAT-025/NFR-Availability")]
    public async Task Scan_UnreadableDocument_IsCounted_AndNothingIsCreated()
    {
        _world.Feed.Documents.Add(new ChangedResult(_a, MatchWorld.Start));
        _world.Reader.Setup(r => r.ReadMatchesAsync(_a, It.IsAny<CancellationToken>())).ReturnsAsync(Main.Application.Listings.Matches.AiResultsRead.Unreadable);

        var result = await _world.Scan.RunAsync(false, Ct);

        result.Documents.ShouldBe(0);
        _world.Store.Notices.ShouldBeEmpty();
    }

    // ---- queue pass ----

    private MatchNotice AddPending(MatchNoticeSource source, Guid listing, Guid counterpart, int? percent = 90, DateTimeOffset? detected = null)
    {
        var notice = MatchNotice.DetectedPending(_world.Ids.NewId(), listing, counterpart, FakeEligibilityQueries.AuthorOf(listing), source, source == MatchNoticeSource.Ai ? percent : null, detected ?? MatchWorld.Start);
        _world.Store.Add(notice);
        return notice;
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-1")]
    public async Task Queue_ChipNotices_QueueTwoOutboxRows_AndSignalTheDispatcher()
    {
        AddPending(MatchNoticeSource.Chip, _a, _b);
        AddPending(MatchNoticeSource.Chip, _b, _a);

        var result = await _world.Queue.RunAsync(Ct);

        result.Queued.ShouldBe(2);
        _world.Outbox.Match.Select(m => m.Kind).ShouldAllBe(k => k == EmailKind.MatchChip);
        _world.Outbox.Match.Select(m => m.Recipient).ShouldBe([_a, _b], ignoreOrder: true);
        _world.Store.Notices.ShouldAllBe(n => n.State == MatchNoticeState.Queued);
        _world.Signal.Verify(s => s.Notify(), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-1")]
    public async Task Queue_Chip_IgnoresOptOutAndTheDailyCap()
    {
        var world = new MatchWorld(new MatchEmailOptions { AiDailyCapPerRecipient = 1, MaxMatchMailsQueuedPerHour = 8 });
        world.Queries.Overrides[Pair(_a, _b)] = f => f with { AiOptedIn = false, Dismissed = true };
        for (var i = 0; i < 4; i++)
        {
            var notice = MatchNotice.DetectedPending(world.Ids.NewId(), _a, MatchWorld.Listing(20 + i), _a, MatchNoticeSource.Chip, null, MatchWorld.Start);
            world.Store.Add(notice);
        }

        world.Store.Add(MatchNotice.DetectedPending(world.Ids.NewId(), _a, _b, _a, MatchNoticeSource.Chip, null, MatchWorld.Start));

        var result = await world.Queue.RunAsync(Ct);

        result.Queued.ShouldBe(5);
        world.Dispose();
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-2")]
    public async Task Queue_ThreeQueuedToday_FourthStaysPending_PerRecipient()
    {
        var world = new MatchWorld(new MatchEmailOptions { MaxMatchMailsQueuedPerHour = 8 });
        for (var i = 0; i < 4; i++)
        {
            world.Store.Add(MatchNotice.DetectedPending(world.Ids.NewId(), _a, MatchWorld.Listing(30 + i), _a, MatchNoticeSource.Ai, 90, MatchWorld.Start.AddMinutes(i)));
        }

        world.Store.Add(MatchNotice.DetectedPending(world.Ids.NewId(), _b, MatchWorld.Listing(40), _b, MatchNoticeSource.Ai, 90, MatchWorld.Start.AddMinutes(9)));

        var result = await world.Queue.RunAsync(Ct);

        result.Queued.ShouldBe(4);
        result.Carried.ShouldBe(1);
        world.Store.Notices.Count(n => n.RecipientUserId == _a && n.State == MatchNoticeState.Queued).ShouldBe(3);
        world.Store.Notices.Single(n => n.RecipientUserId == _b).State.ShouldBe(MatchNoticeState.Queued);
        result.NextWake.ShouldBe(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        world.Dispose();
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-2")]
    public async Task Queue_NextUtcDay_TakesOldestFirst()
    {
        var world = new MatchWorld(new MatchEmailOptions { MaxMatchMailsQueuedPerHour = 8, AiDailyCapPerRecipient = 1 });
        var older = MatchNotice.DetectedPending(world.Ids.NewId(), _a, _b, _a, MatchNoticeSource.Ai, 90, MatchWorld.Start.AddMinutes(-30));
        var newer = MatchNotice.DetectedPending(world.Ids.NewId(), _a, _c, _a, MatchNoticeSource.Ai, 90, MatchWorld.Start);
        world.Store.Add(newer);
        world.Store.Add(older);
        await world.Queue.RunAsync(Ct);
        older.State.ShouldBe(MatchNoticeState.Queued);
        newer.State.ShouldBe(MatchNoticeState.Pending);

        world.Time.Advance(TimeSpan.FromHours(13));
        await world.Queue.RunAsync(Ct);

        newer.State.ShouldBe(MatchNoticeState.Queued);
        world.Dispose();
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-2")]
    public async Task Queue_HourlyLimitReached_LeavesRowsPending_ChipBeforeAi()
    {
        var world = new MatchWorld(new MatchEmailOptions { MaxMatchMailsQueuedPerHour = 2 });
        world.Store.Add(MatchNotice.DetectedPending(world.Ids.NewId(), _a, _b, _a, MatchNoticeSource.Ai, 90, MatchWorld.Start.AddMinutes(-60)));
        world.Store.Add(MatchNotice.DetectedPending(world.Ids.NewId(), _c, _d, _c, MatchNoticeSource.Chip, null, MatchWorld.Start));
        world.Store.Add(MatchNotice.DetectedPending(world.Ids.NewId(), _d, _c, _d, MatchNoticeSource.Chip, null, MatchWorld.Start));

        var result = await world.Queue.RunAsync(Ct);

        result.Queued.ShouldBe(2);
        world.Outbox.Match.ShouldAllBe(m => m.Kind == EmailKind.MatchChip);
        result.Carried.ShouldBe(1);
        result.NextWake.ShouldBe(MatchWorld.Start + TimeSpan.FromHours(1));
        world.Dispose();
    }

    public static TheoryData<MatchSkipReason> SkipReasons() => new()
    {
        MatchSkipReason.NotEligible,
        MatchSkipReason.RecipientErased,
        MatchSkipReason.OptedOut,
        MatchSkipReason.Dismissed,
        MatchSkipReason.ChipHold,
    };

    [Theory]
    [MemberData(nameof(SkipReasons))]
    [Trait("AC", "FEAT-025/US-2")]
    public async Task Queue_AiNotice_IsSkippedWithTheReason(MatchSkipReason reason)
    {
        var notice = AddPending(MatchNoticeSource.Ai, _a, _b);
        _world.Queries.Overrides[Pair(_a, _b)] = f => reason switch
        {
            MatchSkipReason.NotEligible => f with { ListingLive = false },
            MatchSkipReason.RecipientErased => f with { RecipientErased = true },
            MatchSkipReason.OptedOut => f with { AiOptedIn = false },
            MatchSkipReason.Dismissed => f with { Dismissed = true },
            _ => f with { ChipHold = true },
        };

        await _world.Queue.RunAsync(Ct);

        notice.SkipReason.ShouldBe(reason);
        _world.Outbox.Match.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-2")]
    public async Task Queue_Pending15Days_IsSkippedExpired_And14DaysIsNot()
    {
        var old = AddPending(MatchNoticeSource.Ai, _a, _b, detected: MatchWorld.Start.AddDays(-15));
        var edge = AddPending(MatchNoticeSource.Ai, _c, _d, detected: MatchWorld.Start.AddDays(-14));

        await _world.Queue.RunAsync(Ct);

        old.SkipReason.ShouldBe(MatchSkipReason.Expired);
        edge.State.ShouldBe(MatchNoticeState.Queued);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-2")]
    public async Task Queue_AiNoticeBelowTheLine_IsSkippedNoLongerStrong()
    {
        var notice = AddPending(MatchNoticeSource.Ai, _a, _b, percent: 79);

        await _world.Queue.RunAsync(Ct);

        notice.SkipReason.ShouldBe(MatchSkipReason.NoLongerStrong);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-1")]
    public async Task Queue_UnverifiedRecipient_StaysPending_UntilVerified()
    {
        var notice = AddPending(MatchNoticeSource.Chip, _a, _b);
        _world.Queries.Overrides[Pair(_a, _b)] = f => f with { RecipientVerified = false };

        var first = await _world.Queue.RunAsync(Ct);
        _world.Queries.Overrides.Clear();
        var second = await _world.Queue.RunAsync(Ct);

        first.Queued.ShouldBe(0);
        first.Carried.ShouldBe(1);
        second.Queued.ShouldBe(1);
        notice.State.ShouldBe(MatchNoticeState.Queued);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-1")]
    public async Task Queue_NothingPending_OpensNoSignal()
    {
        var result = await _world.Queue.RunAsync(Ct);

        result.Queued.ShouldBe(0);
        _world.Signal.Verify(s => s.Notify(), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-025/NFR-Availability")]
    public async Task Queue_LockNotGranted_Throws_SoThePlannerRetries()
    {
        _world.Uow.LockGranted = false;

        await Should.ThrowAsync<TimeoutException>(() => _world.Queue.RunAsync(Ct));
    }

    // ---- the pass ----

    [Fact]
    [Trait("AC", "FEAT-025/BR-11")]
    public async Task Pass_NoCursor_WritesBaselineSkipped_QueuesNothing_AndCreatesTheCursor()
    {
        _world.Queries.Seeds.Add(_a);
        _world.ChipCounterparts(_a, _b);
        _world.Document(_c, MatchWorld.Start.AddMinutes(-3), (_d, 0.95));

        await _world.Pass.RunPassAsync(false, Ct);

        _world.Store.Notices.Count.ShouldBe(3);
        _world.Store.Notices.ShouldAllBe(n => n.State == MatchNoticeState.Skipped && n.SkipReason == MatchSkipReason.Baseline);
        _world.Outbox.Match.ShouldBeEmpty();
        _world.Store.Cursor.ShouldNotBeNull();
        _world.State.Baselined.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-025/BR-11")]
    public async Task Pass_AfterTheBaseline_AChipSignalMailsBothAuthors()
    {
        await _world.Pass.RunPassAsync(false, Ct);
        _world.Queries.Seeds.Add(_a);
        _world.ChipCounterparts(_a, _b);

        await _world.Pass.RunPassAsync(chipSignalled: true, Ct);

        _world.Outbox.Match.Count.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-025/NFR-Availability")]
    public async Task Pass_NothingNew_DoesNotOpenTheDatabase()
    {
        await _world.Pass.RunPassAsync(false, Ct);
        await _world.Pass.RunPassAsync(false, Ct);
        var runs = _world.Uow.Runs;
        var facts = _world.Queries.FactCalls;

        await _world.Pass.RunPassAsync(false, Ct);

        _world.Uow.Runs.ShouldBe(runs);
        _world.Queries.FactCalls.ShouldBe(facts);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-2")]
    public async Task Pass_StrongDocument_QueuesOneMailPerAuthor()
    {
        await _world.Pass.RunPassAsync(false, Ct);
        _world.Document(_a, MatchWorld.Start.AddMinutes(1), (_b, 0.83));
        _world.Document(_b, MatchWorld.Start.AddMinutes(1), (_a, 0.83));
        _world.Time.Advance(TimeSpan.FromMinutes(2));

        await _world.Pass.RunPassAsync(false, Ct);

        _world.Outbox.Match.Select(m => (m.Kind, m.Recipient)).ShouldBe([(EmailKind.MatchAi, _a), (EmailKind.MatchAi, _b)], ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-2")]
    public async Task Pass_CarriedRowsMoveWhenTheNextUtcDayStarts()
    {
        var world = new MatchWorld(new MatchEmailOptions { AiDailyCapPerRecipient = 1 });
        await world.Pass.RunPassAsync(false, Ct);
        world.Document(_a, MatchWorld.Start.AddMinutes(1), (_b, 0.9), (_c, 0.9));
        world.Time.Advance(TimeSpan.FromMinutes(2));
        await world.Pass.RunPassAsync(false, Ct);
        world.Outbox.Match.Count(m => m.Recipient == _a).ShouldBe(1);

        world.Time.Advance(TimeSpan.FromHours(13));
        await world.Pass.RunPassAsync(false, Ct);

        world.Outbox.Match.Count(m => m.Recipient == _a).ShouldBe(2);
        world.Dispose();
    }

    [Fact]
    [Trait("AC", "FEAT-025/NFR-Availability")]
    public async Task Pass_Disabled_DoesNothing()
    {
        var world = new MatchWorld(new MatchEmailOptions { Enabled = false });

        await world.Pass.RunPassAsync(true, Ct);

        world.Feed.Calls.ShouldBe(0);
        world.Uow.Runs.ShouldBe(0);
        world.Dispose();
    }

    [Fact]
    [Trait("AC", "FEAT-025/NFR-Availability")]
    public async Task Pass_ListFailure_Throws_SoThePlannerBacksOff()
    {
        await _world.Pass.RunPassAsync(false, Ct);
        _world.Feed.Fail = true;

        await Should.ThrowAsync<InvalidOperationException>(() => _world.Pass.RunPassAsync(false, Ct));
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-2")]
    public void StaffMatches_ThePlannerHasNoDependencyOnStaffHandlers()
    {
        var types = new[] { typeof(MatchMailPass), typeof(AiResultsNoticeScan), typeof(ChipNoticeSweep), typeof(NoticeQueuePass), typeof(NoticeDetector) };
        var parameters = types.SelectMany(t => t.GetConstructors().SelectMany(c => c.GetParameters())).Select(p => p.ParameterType.Name);

        parameters.ShouldNotContain(name => name.Contains("Staff", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-2")]
    public async Task Scan_TakesTheEntriesInScoreOrderLikeTheCard_NotInDocumentOrder()
    {
        // 101 distinct counterparts: only the best 100 count, as on the matches page; the weakest strong one is cut off.
        var matches = Enumerable.Range(0, 101).Select(i => (MatchWorld.Listing(1000 + i), 0.80 + (i * 0.001))).Reverse().ToArray();
        _world.Document(_a, MatchWorld.Start, matches);

        await _world.Scan.RunAsync(false, Ct);

        _world.Store.Notices.Count.ShouldBe(100);
        _world.Store.Notices.ShouldNotContain(n => n.CounterpartListingId == MatchWorld.Listing(1000));
    }

    [Fact]
    [Trait("AC", "FEAT-025/NFR-Availability")]
    public async Task Scan_ATransientlyUnreadableDocument_IsNotMarkedSeen_AndIsReadAgainAtTheNextPoll()
    {
        _world.Feed.Documents.Add(new ChangedResult(_a, MatchWorld.Start));
        var reads = 0;
        _world.Reader.Setup(r => r.ReadMatchesAsync(_a, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => ++reads == 1
                ? Main.Application.Listings.Matches.AiResultsRead.Unreadable
                : new Main.Application.Listings.Matches.AiResultsRead(
                    Main.Application.Listings.Matches.AiResultsStatus.Read,
                    new Main.Application.Listings.Matches.AiMatchesDocument("done", null, [new Main.Application.Listings.Matches.AiMatchItem(_b, 0.9, "under-2km", 1, [])])));

        await _world.Scan.RunAsync(false, Ct);
        _world.Store.Notices.ShouldBeEmpty();
        _world.State.Watermark.ShouldBeLessThan(MatchWorld.Start);
        await _world.Scan.RunAsync(false, Ct);

        reads.ShouldBe(2);
        _world.Store.Notices.ShouldHaveSingleItem().ListingId.ShouldBe(_a);
    }

    [Fact]
    [Trait("AC", "FEAT-025/NFR-Availability")]
    public async Task Scan_ADocumentUnreadableForOverAnHour_NoLongerPinsTheWatermark()
    {
        _world.Feed.Documents.Add(new ChangedResult(_a, MatchWorld.Start.AddHours(-2)));
        _world.Reader.Setup(r => r.ReadMatchesAsync(_a, It.IsAny<CancellationToken>())).ReturnsAsync(Main.Application.Listings.Matches.AiResultsRead.Unreadable);

        await _world.Scan.RunAsync(false, Ct);

        _world.State.WasSeen(_a, MatchWorld.Start.AddHours(-2)).ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-1")]
    public async Task Pass_AHeldChipNotice_IsQueuedOnThePassAfterTheVerifiedSignal()
    {
        await _world.Pass.RunPassAsync(false, Ct);
        _world.Queries.Seeds.Add(_a);
        _world.ChipCounterparts(_a, _b);
        _world.Queries.Overrides[Pair(_a, _b)] = f => f with { RecipientVerified = false };
        await _world.Pass.RunPassAsync(chipSignalled: true, Ct);
        _world.Outbox.Match.Select(m => m.Recipient).ShouldBe([_b]);

        // The snapshot of the first author turns verified and the planner is signalled: nothing new was found, yet the held notice goes.
        _world.Queries.Overrides.Clear();
        await _world.Pass.RunPassAsync(chipSignalled: true, Ct);

        _world.Outbox.Match.Select(m => m.Recipient).ShouldBe([_b, _a], ignoreOrder: true);
    }
}
