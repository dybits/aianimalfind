using Main.Application.Email;
using Main.Application.MatchEmails;
using Main.Domain.MatchNotices;
using Main.Infrastructure.Email;
using Main.Infrastructure.MatchEmails;
using Main.Infrastructure.Persistence;
using Main.UnitTests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Main.UnitTests.Email;

/// <summary>The planner loop, the blob lister and the shape of the ledger queries (FEAT-025 T5). Real SQL and blob behaviour are manual checks.</summary>
public sealed class MatchMailPlannerTests : IDisposable
{
    private static readonly DateTimeOffset _now = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(_now);
    private readonly FakeLogger<MatchMailPlanner> _logger = new();
    private readonly MatchMailSignal _signal = new();
    private readonly SemaphoreSlim _passes = new(0);
    private readonly List<bool> _signalled = [];
    private readonly Queue<Action> _behaviour = new();
    private readonly ServiceProvider _services;
    private readonly MainDbContext _db = new DesignTimeMainDbContextFactory().CreateDbContext([]);
    private int _calls;

    public MatchMailPlannerTests()
    {
        var collection = new ServiceCollection();
        collection.AddScoped<IMatchMailPass>(_ => new FakePass(this));
        _services = collection.BuildServiceProvider();
    }

    public void Dispose()
    {
        _services.Dispose();
        _passes.Dispose();
        _db.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class FakePass(MatchMailPlannerTests owner) : IMatchMailPass
    {
        public Task RunPassAsync(bool chipSignalled, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref owner._calls);
            lock (owner._signalled)
            {
                owner._signalled.Add(chipSignalled);
            }

            try
            {
                if (owner._behaviour.Count > 0)
                {
                    owner._behaviour.Dequeue()();
                }

                return Task.CompletedTask;
            }
            finally
            {
                owner._passes.Release();
            }
        }
    }

    private MatchMailPlanner Planner(MatchEmailOptions? options = null) => new(
        _services.GetRequiredService<IServiceScopeFactory>(),
        _signal,
        Options.Create(options ?? new MatchEmailOptions()),
        Options.Create(new EmailOptions()),
        _time,
        _logger);

    private static async Task<bool> WaitForPassAsync(SemaphoreSlim passes) => await passes.WaitAsync(TimeSpan.FromSeconds(5), Ct);

    private async Task<bool> AdvanceUntilPassAsync(TimeSpan step)
    {
        for (var attempt = 0; attempt < 400; attempt++)
        {
            _time.Advance(step);
            if (await _passes.WaitAsync(TimeSpan.FromMilliseconds(25), Ct))
            {
                return true;
            }
        }

        return false;
    }

    [Fact]
    [Trait("AC", "FEAT-025/NFR-Availability")]
    public async Task Loop_RunsAPassAtStart_ThenEveryPollInterval()
    {
        var planner = Planner();

        await planner.StartAsync(Ct);
        (await WaitForPassAsync(_passes)).ShouldBeTrue("the start-up pass runs");
        await Task.Delay(100, Ct);
        _calls.ShouldBe(1);

        (await AdvanceUntilPassAsync(TimeSpan.FromSeconds(10))).ShouldBeTrue("the next poll runs after the interval");
        _time.GetUtcNow().ShouldBeGreaterThanOrEqualTo(_now + TimeSpan.FromMinutes(1));

        await planner.StopAsync(Ct);
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-1")]
    public async Task Loop_ASignalWakesItAtOnce_AndTellsThePassItWasAChipSignal()
    {
        var planner = Planner();
        await planner.StartAsync(Ct);
        (await WaitForPassAsync(_passes)).ShouldBeTrue();
        await Task.Delay(50, Ct);

        _signal.Notify();

        (await WaitForPassAsync(_passes)).ShouldBeTrue("a chip-bearing save does not wait for the poll");
        _time.GetUtcNow().ShouldBe(_now);
        lock (_signalled)
        {
            _signalled.ShouldBe([false, true]);
        }

        await planner.StopAsync(Ct);
    }

    [Fact]
    [Trait("AC", "FEAT-025/NFR-Availability")]
    public async Task Loop_AFailingPass_IsRepeatedAfterTheFirstBackoffStep_AndNeverThrowsOut()
    {
        _behaviour.Enqueue(() => throw new InvalidOperationException("secret detail"));
        var planner = Planner();

        await planner.StartAsync(Ct);
        (await WaitForPassAsync(_passes)).ShouldBeTrue();
        await Task.Delay(100, Ct);

        _time.Advance(TimeSpan.FromSeconds(30));
        await Task.Delay(100, Ct);
        _calls.ShouldBe(1, "the retry waits for the first backoff step (one minute)");
        (await AdvanceUntilPassAsync(TimeSpan.FromSeconds(10))).ShouldBeTrue();

        _logger.Collector.GetSnapshot().ShouldContain(record => record.Id.Id == 8836);
        _logger.Collector.GetSnapshot().ShouldAllBe(record => !record.Message.Contains("secret detail", StringComparison.Ordinal));
        await planner.StopAsync(Ct);
    }

    [Fact]
    [Trait("AC", "FEAT-025/NFR-Availability")]
    public async Task Loop_Disabled_RunsNoPass()
    {
        var planner = Planner(new MatchEmailOptions { Enabled = false });

        await planner.StartAsync(Ct);
        await Task.Delay(150, Ct);
        _signal.Notify();
        _time.Advance(TimeSpan.FromHours(1));
        await Task.Delay(100, Ct);

        _calls.ShouldBe(0);
        await planner.StopAsync(Ct);
    }

    [Fact]
    [Trait("AC", "FEAT-025/NFR-Availability")]
    public async Task Loop_StopToken_EndsIt()
    {
        var planner = Planner();
        await planner.StartAsync(Ct);
        (await WaitForPassAsync(_passes)).ShouldBeTrue();

        await planner.StopAsync(Ct);

        planner.ExecuteTask!.IsCompleted.ShouldBeTrue();
    }

    // ---- blob lister ----

    private static readonly Guid _a = Guid.Parse("11111111-0000-0000-0000-000000000001");
    private static readonly Guid _b = Guid.Parse("11111111-0000-0000-0000-000000000002");

    [Fact]
    [Trait("AC", "FEAT-025/NFR-Availability")]
    public void Feed_Pick_KeepsChangedDocumentsOldestFirst_WithinTheCap()
    {
        var blobs = new (string, DateTimeOffset?)[]
        {
            ($"matches/{_b:N}.json", _now.AddMinutes(5)),
            ($"matches/{_a:N}.json", _now),
            ("matches/readme.txt", _now),
            ("matches/not-a-guid.json", _now),
            ($"other/{_a:N}.json", _now),
            ($"matches/{Guid.NewGuid():N}.json", _now.AddDays(-1)),
            ($"matches/{Guid.NewGuid():N}.json", null),
        };

        var picked = BlobAiResultsChangeFeed.Pick(blobs, _now.AddMinutes(-1), 10);

        picked.Select(item => item.ListingId).ShouldBe([_a, _b]);
        BlobAiResultsChangeFeed.Pick(blobs, _now.AddMinutes(-1), 1).Select(item => item.ListingId).ShouldBe([_a]);
    }

    [Theory]
    [Trait("AC", "FEAT-025/NFR-Availability")]
    [InlineData("matches/11111111000000000000000000000001.json", true)]
    [InlineData("matches/11111111-0000-0000-0000-000000000001.json", false)]
    [InlineData("matches/00000000000000000000000000000000.json", false)]
    [InlineData("matches/11111111000000000000000000000001.txt", false)]
    [InlineData("flags/11111111000000000000000000000001.json", false)]
    public void Feed_TryListingId_AcceptsOnlyTheResultDocumentName(string name, bool expected) =>
        BlobAiResultsChangeFeed.TryListingId(name, out _).ShouldBe(expected);

    // ---- store query shape ----

    [Fact]
    [Trait("AC", "FEAT-025/US-2")]
    public void Store_PendingQuery_IsOldestFirst_OnThePendingState_AndBounded()
    {
        var sql = new EfMatchNoticeStore(_db).PendingQuery(MatchNoticeSource.Ai, 10).ToQueryString();

        sql.ShouldContain("[State] = CAST(1 AS tinyint)");
        sql.ShouldContain("ORDER BY [m].[DetectedAt]");
        sql.ShouldContain("TOP(@");
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-2")]
    public void Store_QueuedQueries_CountPerRecipientAndSource_FromATime()
    {
        var store = new EfMatchNoticeStore(_db);

        var cap = store.QueuedQuery(Guid.NewGuid(), MatchNoticeSource.Ai, _now).ToQueryString();
        var hourly = store.QueuedTimesQuery(_now).ToQueryString();

        cap.ShouldContain("[RecipientUserId] =");
        cap.ShouldContain("[State] = CAST(2 AS tinyint)");
        cap.ShouldContain("[QueuedAt] >=");
        hourly.ShouldContain("[State] = CAST(2 AS tinyint)");
        hourly.ShouldNotContain("[RecipientUserId]");
    }

    [Fact]
    [Trait("AC", "FEAT-025/US-2")]
    public void Store_ExistingQuery_LooksUpTheUniquePairKeyColumnsOnly()
    {
        var sql = new EfMatchNoticeStore(_db).ExistingQuery(MatchNoticeSource.Chip, [_a], [_b]).ToQueryString();

        sql.ShouldContain("[ListingId]");
        sql.ShouldContain("[CounterpartListingId]");
        sql.ShouldContain("[Source] =");
    }

    [Fact]
    [Trait("AC", "FEAT-025/NFR-Availability")]
    public void Di_ThePlannerPassAndTheStoreAreRegistered_AndNothingConnects()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var environment = TestHostEnvironment.Development();
        services.AddSingleton<Microsoft.Extensions.Hosting.IHostEnvironment>(environment);
        Main.Api.Hosting.MainApiHostingExtensions.AddMainApi(services, TestConfiguration.Build(), environment);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        provider.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<MatchMailPlanner>().ShouldHaveSingleItem();
        provider.GetRequiredService<IMatchMailSignal>().ShouldBeSameAs(provider.GetRequiredService<MatchMailSignal>());
        scope.ServiceProvider.GetRequiredService<IMatchMailPass>().ShouldNotBeNull();
        scope.ServiceProvider.GetRequiredService<IMatchNoticeStore>().ShouldBeOfType<EfMatchNoticeStore>();
        scope.ServiceProvider.GetRequiredService<IMatchMailContextLookup>().ShouldBeOfType<EfMatchMailContextLookup>();
        provider.GetRequiredService<IOptions<MatchEmailOptions>>().Value.StrongScorePercent.ShouldBe(70);

        // The listing delete takes the ledger store as an optional argument: the real composition must inject it, or the ledger rows of a deleted listing would stay.
        var handler = scope.ServiceProvider.GetRequiredService<Main.Application.Listings.Delete.DeleteListingHandler>();
        // Since FEAT-028 the handler passes it to the shared soft delete (ListingDeletion), which holds it.
        var deletion = typeof(Main.Application.Listings.Delete.DeleteListingHandler).GetField("_deletion", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        deletion.ShouldNotBeNull();
        var field = typeof(Main.Application.Listings.Delete.ListingDeletion).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SingleOrDefault(candidate => candidate.FieldType == typeof(IMatchNoticeStore));
        field.ShouldNotBeNull();
        field.GetValue(deletion.GetValue(handler)).ShouldBeOfType<EfMatchNoticeStore>();
    }
}
