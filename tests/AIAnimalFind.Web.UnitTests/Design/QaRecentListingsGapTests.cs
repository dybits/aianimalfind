using AIAnimalFind.Web.Components.Pages;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Design;

/// <summary>FEAT-014 slice 7, QA round: the edges of the cache lifetimes (60 s and 10 s), the empty and failed answers, sharing between visitors, and the strip on Home.</summary>
public sealed class QaRecentListingsGapTests : WebTestContext
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 4, 12, 0, 0, TimeSpan.Zero));

    private static ListingSummaryWire Card(int n, string title = "Lost cat", bool sighting = false, double? km = null) => new()
    {
        Id = Guid.Parse($"00000000-0000-0000-0000-{n:D12}"),
        Title = title,
        Type = "Lost",
        Species = "Cat",
        AreaText = "Vilnius",
        OccurredOn = new DateOnly(2026, 10, 14),
        SightingOnly = sighting,
        ApproxDistanceKm = km,
    };

    private static Func<CancellationToken, Task<IReadOnlyList<ListingSummaryWire>?>> Loads(IReadOnlyList<ListingSummaryWire>? items, Action onCall) =>
        _ =>
        {
            onCall();
            return Task.FromResult(items);
        };

    private static readonly TimeSpan _wait = TimeSpan.FromSeconds(5);

    [Theory]
    [Trait("AC", "FEAT-014/S7")]
    [InlineData(59_999, 1)]
    [InlineData(60_000, 2)]
    [InlineData(60_001, 2)]
    public async Task Cache_GoodAnswer_IsFreshUntilTheLastMillisecondBeforeSixtySeconds(int millisecondsLater, int expectedCalls)
    {
        var cache = new RecentListingsCache(_time);
        var calls = 0;
        var load = Loads([Card(1)], () => calls++);
        await cache.GetAsync(load, _wait, CancellationToken.None);
        calls = 1;

        _time.Advance(TimeSpan.FromMilliseconds(millisecondsLater));
        await cache.GetAsync(load, _wait, CancellationToken.None);

        calls.ShouldBe(expectedCalls);
    }

    [Theory]
    [Trait("AC", "FEAT-014/S7")]
    [InlineData(9_999, 1)]
    [InlineData(10_000, 2)]
    [InlineData(10_001, 2)]
    public async Task Cache_Failure_IsFreshUntilTheLastMillisecondBeforeTenSeconds(int millisecondsLater, int expectedCalls)
    {
        var cache = new RecentListingsCache(_time);
        var calls = 0;
        var load = Loads(null, () => calls++);
        await cache.GetAsync(load, _wait, CancellationToken.None);
        calls = 1;

        _time.Advance(TimeSpan.FromMilliseconds(millisecondsLater));
        await cache.GetAsync(load, _wait, CancellationToken.None);

        calls.ShouldBe(expectedCalls);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S7")]
    public async Task Cache_AnEmptyGoodAnswer_IsNotAFailure_AndLivesSixtySeconds()
    {
        var cache = new RecentListingsCache(_time);
        var calls = 0;
        var load = Loads([], () => calls++);

        (await cache.GetAsync(load, _wait, CancellationToken.None)).ShouldBeEmpty();
        _time.Advance(TimeSpan.FromSeconds(30));
        (await cache.GetAsync(load, _wait, CancellationToken.None)).ShouldBeEmpty();

        calls.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S7")]
    public async Task Cache_ATimeoutOfMain_WhileTheVisitorStays_IsAFailureKeptTenSeconds()
    {
        // An HttpClient timeout is an OperationCanceledException that is not the visitor leaving: it says something about Main.
        var cache = new RecentListingsCache(_time);
        var calls = 0;
        Func<CancellationToken, Task<IReadOnlyList<ListingSummaryWire>?>> load = _ =>
        {
            calls++;
            throw new TaskCanceledException("Main timed out");
        };

        (await cache.GetAsync(load, _wait, CancellationToken.None)).ShouldBeEmpty();
        _time.Advance(TimeSpan.FromSeconds(5));
        (await cache.GetAsync(load, _wait, CancellationToken.None)).ShouldBeEmpty();

        calls.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S7")]
    public async Task Cache_AfterAFailureEnds_AGoodAnswerReplacesIt_AndLivesSixtySeconds()
    {
        var cache = new RecentListingsCache(_time);
        var calls = 0;
        var healthy = false;
        Func<CancellationToken, Task<IReadOnlyList<ListingSummaryWire>?>> load = _ =>
        {
            calls++;
            return Task.FromResult<IReadOnlyList<ListingSummaryWire>?>(healthy ? [Card(1), Card(2)] : null);
        };

        (await cache.GetAsync(load, _wait, CancellationToken.None)).ShouldBeEmpty();
        healthy = true;
        _time.Advance(TimeSpan.FromSeconds(11));
        (await cache.GetAsync(load, _wait, CancellationToken.None)).Count.ShouldBe(2);
        _time.Advance(TimeSpan.FromSeconds(50));
        (await cache.GetAsync(load, _wait, CancellationToken.None)).Count.ShouldBe(2);

        calls.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S7")]
    public async Task Cache_AVisitorWhoLeftBeforeTheCall_AsksMainNothing()
    {
        var cache = new RecentListingsCache(_time);
        using var gone = new CancellationTokenSource();
        await gone.CancelAsync();
        var calls = 0;

        (await cache.GetAsync(Loads([Card(1)], () => calls++), _wait, gone.Token)).ShouldBeEmpty();

        calls.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S7")]
    public async Task Cache_AFreshEntry_IsServedEvenToAVisitorWhoLeft()
    {
        var cache = new RecentListingsCache(_time);
        await cache.GetAsync(Loads([Card(1)], () => { }), _wait, CancellationToken.None);
        using var gone = new CancellationTokenSource();
        await gone.CancelAsync();

        (await cache.GetAsync(Loads(null, () => { }), _wait, gone.Token)).Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S7")]
    public async Task Reader_TwoVisitors_ShareOneAnswer_AndMainIsAskedOnce()
    {
        var cache = new RecentListingsCache(_time);
        var main = new Mock<IMainApiClient>();
        main.Setup(m => m.SearchListingsAnonymousAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingPageWire>.Success(new ListingPageWire { Items = [Card(1)], Page = 1, PageSize = 4, Total = 1 }));
        var options = Options.Create(new MainApiOptions());
        var first = new RecentListings(main.Object, cache, options);
        var second = new RecentListings(main.Object, cache, options);

        (await first.GetAsync(CancellationToken.None)).Count.ShouldBe(1);
        (await second.GetAsync(CancellationToken.None)).Count.ShouldBe(1);

        main.Verify(m => m.SearchListingsAnonymousAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S7")]
    public async Task Reader_MainReturnsNoItemsList_IsEmptyAndHealthy()
    {
        var cache = new RecentListingsCache(_time);
        var main = new Mock<IMainApiClient>();
        main.Setup(m => m.SearchListingsAnonymousAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingPageWire>.Success(new ListingPageWire { Items = null!, Page = 1, PageSize = 4, Total = 0 }));
        var reader = new RecentListings(main.Object, cache, Options.Create(new MainApiOptions()));

        (await reader.GetAsync(CancellationToken.None)).ShouldBeEmpty();
        _time.Advance(TimeSpan.FromSeconds(30));
        (await reader.GetAsync(CancellationToken.None)).ShouldBeEmpty();

        main.Verify(m => m.SearchListingsAnonymousAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S7")]
    public async Task Reader_MainThrows_IsEmpty_AndTheViewerNeverSeesTheError()
    {
        var cache = new RecentListingsCache(_time);
        var main = new Mock<IMainApiClient>();
        main.Setup(m => m.SearchListingsAnonymousAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("connection refused"));
        var reader = new RecentListings(main.Object, cache, Options.Create(new MainApiOptions()));

        (await reader.GetAsync(CancellationToken.None)).ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-014/S7")]
    public void Hosting_TheCacheIsOneForTheProcess_AndTheReaderIsPerRequest()
    {
        var hosting = File.ReadAllText(Path.Combine(SourceTree.WebProject, "Hosting", "WebHostingExtensions.cs"));

        hosting.ShouldContain("services.AddSingleton<RecentListingsCache>();");
        hosting.ShouldContain("services.AddScoped<IRecentListings, RecentListings>();");
    }

    private IRenderedComponent<Home> RenderHome()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/");
        return Render<Home>(p => p.AddCascadingValue(State(Anonymous())));
    }

    [Theory]
    [Trait("AC", "FEAT-014/S7")]
    [InlineData(1)]
    [InlineData(3)]
    public void Home_WithFewerThanFourListings_ShowsTheStripWithThoseCards(int count)
    {
        Recent.Items = [.. Enumerable.Range(1, count).Select(n => RecentListings.PublicCard(Card(n)))];

        var cut = RenderHome();

        cut.FindAll("section.block li.poster-card").Count.ShouldBe(count);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S7")]
    public void Home_ATitleWithMarkup_IsShownAsText()
    {
        Recent.Items = [RecentListings.PublicCard(Card(1, "<img src=x onerror=alert(1)> cat"))];

        var cut = RenderHome();

        cut.FindAll("section.block img[src=x]").ShouldBeEmpty();
        cut.Find("section.block a.card-title").TextContent.ShouldBe("<img src=x onerror=alert(1)> cat");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S7")]
    public void Home_ASightingCard_KeepsItsBadge_AndNoCardShowsADistance()
    {
        Recent.Items = [RecentListings.PublicCard(Card(1, sighting: true, km: 12))];

        var cut = RenderHome();

        cut.FindAll("[data-sighting-label]").Count.ShouldBe(1);
        cut.FindAll("[data-distance]").ShouldBeEmpty();
    }
}
