using System.Text.Json;
using AiAnalysis.Application.Abstractions;
using AiAnalysis.Application.Matching;
using AiAnalysis.Domain;
using AiAnalysis.UnitTests.TestSupport;
using AIAnimalFind.Contracts.Ai;
using Moq;

namespace AiAnalysis.UnitTests.Matching;

/// <summary>FEAT-017 T25: the matching run, the projection of the pairs and the wiring in the chain (SQL only, no model call).</summary>
public sealed class MatchingRunnerTests : IDisposable
{
    private static readonly DateOnly _date = new(2026, 10, 19);

    private readonly ChainHarness _h = new();

    public void Dispose() => _h.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private AiListing Own(ListingKind kind = ListingKind.Lost, string model = "embedding-1/t2", bool embedding = true)
    {
        var listing = _h.SeedListing(1);
        if (kind == ListingKind.Found)
        {
            listing.ApplyState(2, AiListingStatus.Active, listing.StatusSince, ListingKind.Found, listing.Species, listing.OccurredOn, listing.Location, listing.AuthorRef);
        }

        if (embedding)
        {
            listing.SetEmbedding(model, new float[ListingEmbedding.Dimensions], new byte[32], ChainHarness.Now);
        }

        return listing;
    }

    private AiListing Counterpart(Guid? id = null, ListingKind kind = ListingKind.Found, DateOnly? date = null, AiListingStatus status = AiListingStatus.Active)
    {
        var listing = AiListing.Create(id ?? Guid.NewGuid());
        listing.ApplyState(1, status, ChainHarness.Now.AddDays(-1), kind, SpeciesKind.Dog, date ?? _date, new GeoPoint(54.7, 25.3), Enumerable.Repeat((byte)9, 32).ToArray());
        listing.SetEmbedding("embedding-1/t2", new float[ListingEmbedding.Dimensions], new byte[32], ChainHarness.Now);
        listing.SetAnalysisState(AnalysisState.Analysed, ListingNotice.None);
        _h.Repo.Seed(listing, 1);
        return listing;
    }

    private static MatchCandidateRow Row(Guid id, double distance = 0.1, double metres = 500, DateOnly? date = null) => new(id, date ?? _date, distance, metres);

    // ---- runner ----

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S3")]
    public async Task Run_BelowThreshold_NotStored()
    {
        var own = Own();
        var other = Counterpart();
        _h.MatchQuery.Rows.Add(Row(other.ListingId, distance: 0.9, metres: 90_000, date: _date.AddDays(55)));

        var run = await _h.Matcher.RunAsync(own, Ct);

        run.Candidates.ShouldBe(1);
        run.Stored.ShouldBe(0);
        _h.MatchRepo.Pairs.ShouldBeEmpty();
        run.AffectedCounterparts.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S1")]
    public async Task Run_Above_StoredBothDirections()
    {
        var own = Own();
        var other = Counterpart();
        _h.MatchQuery.Rows.Add(Row(other.ListingId));

        var run = await _h.Matcher.RunAsync(own, Ct);

        run.Stored.ShouldBe(1);
        run.AffectedCounterparts.ShouldBe([other.ListingId]);
        var pair = _h.MatchRepo.Pairs.ShouldHaveSingleItem();
        pair.Score.ShouldBeGreaterThan(0.9m);
        pair.ModelId.ShouldBe("embedding-1/t2");
        (await _h.MatchRepo.GetPairsOfAsync(own.ListingId, Ct)).Count.ShouldBe(1);
        (await _h.MatchRepo.GetPairsOfAsync(other.ListingId, Ct)).Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S1")]
    public async Task Run_PairOrder_LostFirst_SameRowFromBothSides()
    {
        var found = Own(ListingKind.Found);
        var lost = Counterpart(kind: ListingKind.Lost, date: _date.AddDays(-2));
        _h.MatchQuery.Rows.Add(Row(lost.ListingId, date: _date.AddDays(-2)));

        await _h.Matcher.RunAsync(found, Ct);

        var pair = _h.MatchRepo.Pairs.ShouldHaveSingleItem();
        (pair.LostListingId, pair.FoundListingId).ShouldBe((lost.ListingId, found.ListingId));
        pair.DaysApart.ShouldBe((short)2);
        _h.MatchQuery.Requests.Single().Kind.ShouldBe(ListingKind.Found);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S7")]
    public async Task Run_StalePairs_Deleted()
    {
        var own = Own();
        var other = Counterpart();
        _h.MatchQuery.Rows.Add(Row(other.ListingId));
        await _h.Matcher.RunAsync(own, Ct);
        _h.MatchQuery.Rows.Clear();

        var run = await _h.Matcher.RunAsync(own, Ct);

        run.Deleted.ShouldBe(1);
        run.AffectedCounterparts.ShouldBe([other.ListingId]);
        _h.MatchRepo.Pairs.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S8")]
    public async Task Run_Unchanged_WritesNoPair_ButStillListsTheCounterpartForRewrite()
    {
        var own = Own();
        var other = Counterpart();
        _h.MatchQuery.Rows.Add(Row(other.ListingId));
        await _h.Matcher.RunAsync(own, Ct);
        var upserts = _h.MatchRepo.UpsertCalls;

        var run = await _h.Matcher.RunAsync(own, Ct);

        run.AffectedCounterparts.ShouldBe([other.ListingId]);
        run.Stored.ShouldBe(0);
        _h.MatchRepo.UpsertCalls.ShouldBe(upserts);
        _h.MatchRepo.DeleteCalls.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S8")]
    public async Task Run_ScoreChanged_CounterpartRewritten()
    {
        var own = Own();
        var other = Counterpart();
        _h.MatchQuery.Rows.Add(Row(other.ListingId));
        await _h.Matcher.RunAsync(own, Ct);
        _h.MatchQuery.Rows.Clear();
        _h.MatchQuery.Rows.Add(Row(other.ListingId, distance: 0.2));

        var run = await _h.Matcher.RunAsync(own, Ct);

        run.AffectedCounterparts.ShouldBe([other.ListingId]);
        run.Stored.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S6")]
    public async Task Run_NoEmbedding_DeletesPairsAndAffectsCounterparts_NoQuery()
    {
        var own = Own(embedding: false);
        var other = Counterpart();
        _h.MatchRepo.Seed(new MatchCandidate(own.ListingId, other.ListingId, 0.9m, 0.9m, 100, 0, 1, "embedding-1/t2", ChainHarness.Now));

        var run = await _h.Matcher.RunAsync(own, Ct);

        run.AffectedCounterparts.ShouldBe([other.ListingId]);
        _h.MatchRepo.Pairs.ShouldBeEmpty();
        _h.MatchQuery.Requests.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S2")]
    public async Task Run_ModelMismatch_DeletesPairs()
    {
        var own = Own(model: "an-older-model");
        var other = Counterpart();
        _h.MatchRepo.Seed(new MatchCandidate(own.ListingId, other.ListingId, 0.9m, 0.9m, 100, 0, 1, "an-older-model", ChainHarness.Now));

        await _h.Matcher.RunAsync(own, Ct);

        _h.MatchRepo.Pairs.ShouldBeEmpty();
        _h.MatchQuery.Requests.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-11/S1")]
    public async Task Run_NotActive_DeletesPairs()
    {
        var own = Own();
        var other = Counterpart();
        _h.MatchRepo.Seed(new MatchCandidate(own.ListingId, other.ListingId, 0.9m, 0.9m, 100, 0, 1, "embedding-1/t2", ChainHarness.Now));
        own.ApplyState(5, AiListingStatus.Closed, ChainHarness.Now, own.ListingType, own.Species, own.OccurredOn, own.Location, own.AuthorRef);

        var run = await _h.Matcher.RunAsync(own, Ct);

        run.AffectedCounterparts.ShouldBe([other.ListingId]);
        _h.MatchRepo.Pairs.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S7")]
    public async Task Run_QueryThrows_Propagates_NoPairChange()
    {
        var own = Own();
        var other = Counterpart();
        _h.MatchRepo.Seed(new MatchCandidate(own.ListingId, other.ListingId, 0.9m, 0.9m, 100, 0, 1, "embedding-1/t2", ChainHarness.Now));
        _h.MatchQuery.Failure = new TimeoutException("db");

        await Should.ThrowAsync<TimeoutException>(() => _h.Matcher.RunAsync(own, Ct));

        _h.MatchRepo.Pairs.ShouldHaveSingleItem().Score.ShouldBe(0.9m);
        _h.MatchRepo.UpsertCalls.ShouldBe(0);
        _h.MatchRepo.DeleteCalls.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S4")]
    public async Task Run_TopKAndMaxStored_Applied()
    {
        var own = Own();
        for (var i = 0; i < 60; i++)
        {
            var other = Counterpart();
            _h.MatchQuery.Rows.Add(Row(other.ListingId, distance: 0.05 + (i * 0.002)));
        }

        var run = await _h.Matcher.RunAsync(own, Ct);

        _h.MatchQuery.Requests.Single().Take.ShouldBe(100);
        run.Candidates.ShouldBe(60);
        _h.MatchRepo.Pairs.Count.ShouldBe(50);
        var best = _h.MatchRepo.Pairs.Max(pair => pair.Score);
        best.ShouldBe(_h.MatchRepo.Pairs.First(pair => pair.Score == best).Score);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S8")]
    public async Task Run_MoreThan100Counterparts_RewritesCapAndLogsCount()
    {
        var ids = Enumerable.Range(0, 130).Select(_ => Counterpart().ListingId).ToList();

        await _h.Projector.WriteCounterpartsAsync(ids, Ct);

        _h.MatchRepo.ProjectionRequests.Count.ShouldBe(100);
        _h.Written.Count.ShouldBe(100);
        var log = _h.ProjectorLogger.Collector.GetSnapshot().Single(r => r.Id.Id == 9203);
        log.Message.ShouldContain("130");
        log.Message.ShouldContain("100");
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-1/S1")]
    public async Task Run_IdenticalPair120KmAnd2DaysAway_IsStoredAtAboutFiftyOnePercent()
    {
        var own = Own();
        var other = Counterpart();
        _h.MatchQuery.Rows.Add(Row(other.ListingId, distance: 0.1, metres: 120_000, date: _date.AddDays(2)));

        await _h.Matcher.RunAsync(own, Ct);

        _h.MatchRepo.Pairs.ShouldHaveSingleItem().Score.ShouldBe(0.508m);
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-1/S4")]
    public async Task Run_5000KmAway_IsNotStored()
    {
        var own = Own();
        var other = Counterpart();
        _h.MatchQuery.Rows.Add(Row(other.ListingId, distance: 0.1, metres: 5_000_000, date: _date.AddDays(2)));

        var run = await _h.Matcher.RunAsync(own, Ct);

        run.Stored.ShouldBe(0);
        _h.MatchRepo.Pairs.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-3/S2")]
    public async Task Run_StoredMinimum_FourPointNineNotStored_FivePointZeroStored()
    {
        var own = Own();
        var below = Counterpart();
        var exactly = Counterpart();

        // Score = appearance 1 x distance factor: find the distances that give 0.049 and 0.050 after rounding.
        double MetresFor(double score) => Math.Log(score) / (Math.Log(0.92) / 15_000);
        _h.MatchQuery.Rows.Add(Row(below.ListingId, distance: 0.1, metres: MetresFor(0.0494), date: _date));
        _h.MatchQuery.Rows.Add(Row(exactly.ListingId, distance: 0.1, metres: MetresFor(0.0500), date: _date));

        await _h.Matcher.RunAsync(own, Ct);

        var stored = _h.MatchRepo.Pairs.ShouldHaveSingleItem();
        stored.CounterpartOf(own.ListingId).ShouldBe(exactly.ListingId);
        stored.Score.ShouldBe(0.050m);
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-4/S5")]
    public async Task Run_ReplacesAllOldPairsOfTheListingTogether()
    {
        var own = Own();
        var oldCounterpart = Counterpart();
        var fresh = Counterpart();
        _h.MatchRepo.Seed(new MatchCandidate(own.ListingId, oldCounterpart.ListingId, 0.9m, 0.9m, 100, 0, 1, "embedding-1/t2", ChainHarness.Now));
        _h.MatchQuery.Rows.Add(Row(fresh.ListingId, distance: 0.1, metres: 50_000, date: _date.AddDays(2)));

        var run = await _h.Matcher.RunAsync(own, Ct);

        _h.MatchRepo.Pairs.ShouldHaveSingleItem().CounterpartOf(own.ListingId).ShouldBe(fresh.ListingId);
        run.Deleted.ShouldBe(1);
        run.AffectedCounterparts.ShouldContain(oldCounterpart.ListingId);
    }

    [Fact]
    [Trait("AC", "FEAT-022/US-4/S4")]
    public async Task Run_EqualScores_KeptByCounterpartId_WhenMoreThanMaxStored()
    {
        var own = Own();
        var ids = Enumerable.Range(1, 55).Select(n => new Guid($"00000000-0000-0000-0000-{n:D12}")).ToList();
        foreach (var id in ids)
        {
            Counterpart(id);
            _h.MatchQuery.Rows.Add(Row(id, distance: 0.1, metres: 500));
        }

        await _h.Matcher.RunAsync(own, Ct);

        _h.MatchRepo.Pairs.Count.ShouldBe(50);
        _h.MatchRepo.Pairs.Select(pair => pair.CounterpartOf(own.ListingId)).Order().ShouldBe(ids.Take(50));
    }

    // ---- projector ----

    private static MatchCandidate Pair(Guid lost, Guid found, decimal score, int days = 2, int mask = 7, int metres = 500) =>
        new(lost, found, score, 0.9m, metres, days, mask, "embedding-1/t2", ChainHarness.Now);

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S4")]
    public void Projector_Top50_BestFirst_TiesById()
    {
        var own = Own();
        var ids = Enumerable.Range(1, 70).Select(n => new Guid($"00000000-0000-0000-0000-{n:D12}")).ToList();
        var pairs = ids.Select((id, index) => Pair(own.ListingId, id, index < 5 ? 0.9m : 0.6m + (index / 1000m))).ToList();

        var document = _h.Projector.Build(own, pairs);

        document.Matches.Count.ShouldBe(50);
        document.Matches.Select(m => m.Score).ShouldBe(document.Matches.Select(m => m.Score).OrderByDescending(s => s));
        document.Matches.Take(5).Select(m => m.CounterpartListingId).ShouldBe(ids.Take(5));
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S5")]
    public void Projector_DaysApart_NonNegative_BandsAndReasonsAreContractCodes()
    {
        var own = Own();
        var pairs = new[]
        {
            Pair(own.ListingId, Guid.NewGuid(), 0.9m, days: -4, mask: 31, metres: 700),
            Pair(own.ListingId, Guid.NewGuid(), 0.8m, days: 6, mask: 1, metres: 25_000),
        };

        var document = _h.Projector.Build(own, pairs);

        document.Matches.ShouldAllBe(m => m.DaysApart >= 0);
        document.Matches.ShouldAllBe(m => MatchDistanceBands.All.Contains(m.DistanceBand));
        document.Matches.SelectMany(m => m.Reasons).ShouldAllBe(code => MatchReasonCodes.All.Contains(code));
        document.Matches[0].DistanceBand.ShouldBe("Under1Km");
        document.Matches[1].DistanceBand.ShouldBe("Over20Km");
        document.Matches[0].DaysApart.ShouldBe(4);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S8")]
    public void Projector_Document_HasNoChipTitleOrPoint()
    {
        var own = Own();
        var document = _h.Projector.Build(own, [Pair(own.ListingId, Guid.NewGuid(), 0.9m)]);

        var json = JsonSerializer.Serialize(document, AiContractJson.Options);
        var root = JsonDocument.Parse(json).RootElement;

        root.EnumerateObject().Select(p => p.Name).ShouldBe(["schemaVersion", "listingId", "sourceVersion", "computedAt", "modelId", "analysisState", "matches"], ignoreOrder: true);
        root.GetProperty("matches")[0].EnumerateObject().Select(p => p.Name).ShouldBe(["counterpartListingId", "score", "distanceBand", "daysApart", "reasons"], ignoreOrder: true);
        json.ShouldNotContain("chip", Case.Insensitive);
        json.ShouldNotContain("title", Case.Insensitive);
        json.ShouldNotContain("latitude", Case.Insensitive);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S5")]
    public void Projector_HeldListingWithAVector_StillListsItsPairs()
    {
        var own = Own();
        own.SetAnalysisHold(true);
        own.SetAnalysisState(AnalysisState.Analysed, ListingNotice.None);

        _h.Projector.Build(own, [Pair(own.ListingId, Guid.NewGuid(), 0.9m)]).Matches.Count.ShouldBe(1);
    }

    // ---- chain ----

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S1")]
    public async Task Chain_RunsMatchingOncePerCycle_AndWritesTheOwnDocumentWithTheMatch()
    {
        var own = _h.SeedListing(1);
        var other = Counterpart();
        _h.MatchQuery.Rows.Add(Row(other.ListingId));

        await _h.RunAsync();

        _h.MatchQuery.Requests.Count.ShouldBe(1);
        var ownDocument = _h.Written.Single(d => d.ListingId == own.ListingId);
        ownDocument.Matches.Single().CounterpartListingId.ShouldBe(other.ListingId);
        ownDocument.AnalysisState.ShouldBe("Analysed");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S8")]
    public async Task Chain_CounterpartDocumentsWrittenAfterOwn()
    {
        var own = _h.SeedListing(1);
        var other = Counterpart();
        _h.MatchQuery.Rows.Add(Row(other.ListingId));

        await _h.RunAsync();

        _h.Written.Select(d => d.ListingId).ToList().ShouldBe([own.ListingId, other.ListingId]);
        _h.Written[1].Matches.Single().CounterpartListingId.ShouldBe(own.ListingId);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S5")]
    public async Task Chain_Held_WithVector_StillMatches()
    {
        var own = _h.SeedListing(1);
        await _h.RunAsync();
        var other = Counterpart();
        _h.MatchQuery.Rows.Add(Row(other.ListingId));
        var before = _h.Calls;

        own.ApplyState(2, AiListingStatus.Active, own.StatusSince, own.ListingType, own.Species, own.OccurredOn, own.Location, own.AuthorRef);
        own.SetAnalysisHold(true);
        await _h.Repo.RequestVersionAsync(own.ListingId, 2, Ct);
        await _h.RunAsync();

        _h.Calls.ShouldBe(before);
        _h.MatchQuery.Requests.Count.ShouldBe(2);
        _h.Written.Last(d => d.ListingId == own.ListingId).Matches.Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S6")]
    public async Task Chain_Held_NoVector_NoMatching()
    {
        var own = _h.SeedListing(1);
        own.SetAnalysisHold(true);

        await _h.RunAsync();

        _h.MatchQuery.Requests.ShouldBeEmpty();
        _h.Written.Single().AnalysisState.ShouldBe("Held");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S7")]
    public async Task Chain_WriterThrows_TriggerRetried_Idempotent()
    {
        var own = _h.SeedListing(1);
        var other = Counterpart();
        _h.MatchQuery.Rows.Add(Row(other.ListingId));
        var failures = 0;
        _h.Results.Setup(r => r.WriteMatchesAsync(It.Is<ListingMatchesV1>(d => d.ListingId == other.ListingId), It.IsAny<CancellationToken>()))
            .Returns<ListingMatchesV1, CancellationToken>((d, _) =>
            {
                if (failures++ == 0)
                {
                    return Task.FromException(new TimeoutException("blob"));
                }

                _h.Written.Add(d);
                return Task.CompletedTask;
            });

        await Should.ThrowAsync<TimeoutException>(() => _h.RunAsync());
        var firstPair = _h.MatchRepo.Pairs.Single().Score;
        await _h.Repo.RequestVersionAsync(own.ListingId, 1, Ct);
        await _h.RunAsync();

        _h.MatchRepo.Pairs.ShouldHaveSingleItem().Score.ShouldBe(firstPair);
        // The retry finds the pairs unchanged but still rewrites the counterpart (review should-1); the pairs are never duplicated.
        _h.MatchRepo.UpsertCalls.ShouldBe(1);
        _h.MatchRepo.Pairs.Count.ShouldBe(1);
        var repaired = _h.Written.Single(d => d.ListingId == other.ListingId);
        repaired.Matches.Single().CounterpartListingId.ShouldBe(own.ListingId);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S8")]
    public async Task Run_ChangedCounterpartsComeFirst_AndTheCapStillHolds()
    {
        var own = Own();
        var ids = new List<Guid>();
        for (var i = 0; i < 6; i++)
        {
            var other = Counterpart();
            ids.Add(other.ListingId);
            _h.MatchQuery.Rows.Add(Row(other.ListingId, distance: 0.05 + (i * 0.01)));
        }

        await _h.Matcher.RunAsync(own, Ct);
        var changed = ids[5];
        _h.MatchQuery.Rows.RemoveAll(row => row.ListingId == changed);
        _h.MatchQuery.Rows.Add(Row(changed, distance: 0.3));
        _h.Matching.MaxCounterpartRewrites = 2;

        var run = await _h.Matcher.RunAsync(own, Ct);
        await _h.Projector.WriteCounterpartsAsync(run.AffectedCounterparts, Ct);

        run.AffectedCounterparts.Count.ShouldBe(6);
        run.AffectedCounterparts[0].ShouldBe(changed);
        _h.MatchRepo.ProjectionRequests.Count.ShouldBe(2);
        _h.ProjectorLogger.Collector.GetSnapshot().ShouldContain(r => r.Id.Id == 9203);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S9")]
    public void Chain_AuthorityIsFunctionIdentityOnly_NoHttpSurface()
    {
        var functions = typeof(AiAnalysis.Functions.Functions.ListingStateTrigger).Assembly;

        var triggers = functions.GetTypes()
            .SelectMany(type => type.GetMethods())
            .SelectMany(method => method.GetParameters())
            .SelectMany(parameter => parameter.GetCustomAttributes(inherit: false))
            .Select(attribute => attribute.GetType().Name)
            .ToList();

        triggers.ShouldNotContain(name => name.Contains("HttpTrigger", StringComparison.Ordinal));
    }
}
