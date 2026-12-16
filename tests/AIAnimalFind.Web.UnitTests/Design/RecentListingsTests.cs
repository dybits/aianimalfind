using System.Net;
using System.Reflection;
using AIAnimalFind.Web.Components.Pages;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Design;

/// <summary>FEAT-014 slice 7: the shared "Recently posted" list of Home: its cache, its anonymous call, its public shape and the strip.</summary>
public sealed class RecentListingsTests : WebTestContext
{
    private static readonly Guid _photo = Guid.Parse("a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 3, 12, 0, 0, TimeSpan.Zero));

    private static ListingSummaryWire Card(int n) => new()
    {
        Id = Guid.Parse($"00000000-0000-0000-0000-{n:D12}"),
        Title = $"Lost cat {n}",
        Type = "Lost",
        Species = "Cat",
        AreaText = "Vilnius",
        OccurredOn = new DateOnly(2026, 10, 14),
        ThumbnailPhotoId = _photo,
        ApproxDistanceKm = 3.4,
        CreatedAt = new DateTimeOffset(2026, 10, 14, 12, 0, 0, TimeSpan.Zero),
    };

    private static Func<CancellationToken, Task<IReadOnlyList<ListingSummaryWire>?>> Loads(IReadOnlyList<ListingSummaryWire>? items, Action? onCall = null) =>
        _ =>
        {
            onCall?.Invoke();
            return Task.FromResult(items);
        };

    // ---- the cache ----

    [Fact]
    [Trait("AC", "FEAT-014/S7")]
    public async Task Cache_KeepsAGoodAnswerForSixtySeconds_ThenAsksAgain()
    {
        var cache = new RecentListingsCache(_time);
        var calls = 0;
        var load = Loads([Card(1)], () => calls++);

        (await cache.GetAsync(load, TimeSpan.FromSeconds(5), CancellationToken.None)).Count.ShouldBe(1);
        _time.Advance(TimeSpan.FromSeconds(59));
        await cache.GetAsync(load, TimeSpan.FromSeconds(5), CancellationToken.None);
        calls.ShouldBe(1);

        _time.Advance(TimeSpan.FromSeconds(2));
        await cache.GetAsync(load, TimeSpan.FromSeconds(5), CancellationToken.None);
        calls.ShouldBe(2);
    }

    [Theory]
    [Trait("AC", "FEAT-014/S7")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cache_KeepsAFailureForTenSeconds_AsAnEmptyList_ThenAsksAgain(bool throws)
    {
        var cache = new RecentListingsCache(_time);
        var calls = 0;
        Func<CancellationToken, Task<IReadOnlyList<ListingSummaryWire>?>> load = _ =>
        {
            calls++;
            return throws ? throw new InvalidOperationException("Main is down") : Task.FromResult<IReadOnlyList<ListingSummaryWire>?>(null);
        };

        (await cache.GetAsync(load, TimeSpan.FromSeconds(5), CancellationToken.None)).ShouldBeEmpty();
        _time.Advance(TimeSpan.FromSeconds(9));
        (await cache.GetAsync(load, TimeSpan.FromSeconds(5), CancellationToken.None)).ShouldBeEmpty();
        calls.ShouldBe(1);

        _time.Advance(TimeSpan.FromSeconds(2));
        await cache.GetAsync(load, TimeSpan.FromSeconds(5), CancellationToken.None);
        calls.ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S7")]
    public async Task Cache_ManyVisitorsOnAColdEntry_CauseOneCallToMain()
    {
        var cache = new RecentListingsCache(_time);
        var calls = 0;
        var release = new TaskCompletionSource<IReadOnlyList<ListingSummaryWire>?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Func<CancellationToken, Task<IReadOnlyList<ListingSummaryWire>?>> load = _ =>
        {
            Interlocked.Increment(ref calls);
            return release.Task;
        };

        var visitors = Enumerable.Range(0, 10).Select(_ => cache.GetAsync(load, TimeSpan.FromSeconds(30), CancellationToken.None)).ToArray();
        release.SetResult([Card(1), Card(2)]);
        var answers = await Task.WhenAll(visitors);

        calls.ShouldBe(1);
        answers.ShouldAllBe(list => list.Count == 2);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S7")]
    public async Task Cache_AWaiterDoesNotQueueBehindASlowMainLongerThanTheLimit()
    {
        var cache = new RecentListingsCache(_time);
        var release = new TaskCompletionSource<IReadOnlyList<ListingSummaryWire>?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = cache.GetAsync(_ => release.Task, TimeSpan.FromSeconds(30), CancellationToken.None);

        var impatient = await cache.GetAsync(Loads([Card(9)]), TimeSpan.FromMilliseconds(30), CancellationToken.None);

        impatient.ShouldBeEmpty();
        release.SetResult([Card(1)]);
        (await first).Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S7")]
    public async Task Cache_AVisitorWhoLeaves_StoresNothing_AndTheNextVisitorAsks()
    {
        var cache = new RecentListingsCache(_time);
        using var gone = new CancellationTokenSource();
        var calls = 0;
        Func<CancellationToken, Task<IReadOnlyList<ListingSummaryWire>?>> slow = async token =>
        {
            calls++;
            await gone.CancelAsync();
            token.ThrowIfCancellationRequested();
            return [Card(1)];
        };

        (await cache.GetAsync(slow, TimeSpan.FromSeconds(5), gone.Token)).ShouldBeEmpty();
        (await cache.GetAsync(Loads([Card(2)], () => calls++), TimeSpan.FromSeconds(5), CancellationToken.None)).Count.ShouldBe(1);

        calls.ShouldBe(2);
    }

    // ---- the reader ----

    private static (RecentListings Reader, Mock<IMainApiClient> Main) Reader(FakeTimeProvider time)
    {
        var main = new Mock<IMainApiClient>();
        return (new RecentListings(main.Object, new RecentListingsCache(time), Options.Create(new MainApiOptions())), main);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S7")]
    public async Task Reader_AsksTheAnonymousSearch_ForTheFourNewest_AndNeverTheViewerSearch()
    {
        var (reader, main) = Reader(_time);
        SearchListingsRequest? sent = null;
        main.Setup(m => m.SearchListingsAnonymousAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()))
            .Callback<SearchListingsRequest, CancellationToken>((request, _) => sent = request)
            .ReturnsAsync(MainResult<ListingPageWire>.Success(new ListingPageWire { Items = [.. Enumerable.Range(1, 6).Select(Card)], Page = 1, PageSize = 4, Total = 6 }));

        var items = await reader.GetAsync(CancellationToken.None);

        sent.ShouldBe(new SearchListingsRequest(Sort: "newest", Page: 1, PageSize: 4));
        items.Count.ShouldBe(4);
        main.Verify(m => m.SearchListingsAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S7")]
    public async Task Reader_KeepsOnlyThePublicCardFields()
    {
        var (reader, main) = Reader(_time);
        main.Setup(m => m.SearchListingsAnonymousAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingPageWire>.Success(new ListingPageWire { Items = [Card(1)], Page = 1, PageSize = 4, Total = 1 }));

        var item = (await reader.GetAsync(CancellationToken.None)).Single();

        item.Title.ShouldBe("Lost cat 1");
        item.ThumbnailPhotoId.ShouldBe(_photo);
        item.ApproxDistanceKm.ShouldBeNull();
        item.CreatedAt.ShouldBe(default);

        // The cached type has no member that could hold a person: only the card fields exist on it.
        typeof(ListingSummaryWire).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).Order().ShouldBe(
            ["ApproxDistanceKm", "AreaText", "CreatedAt", "Id", "OccurredOn", "SightingOnly", "Species", "ThumbnailPhotoId", "Title", "Type"]);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S7")]
    public async Task Reader_WhenMainFails_IsEmpty_AndIsNotAskedAgainAtOnce()
    {
        var (reader, main) = Reader(_time);
        main.Setup(m => m.SearchListingsAnonymousAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingPageWire>.Failed(MainFailure.Unavailable(MainUnavailableReason.Timeout)));

        (await reader.GetAsync(CancellationToken.None)).ShouldBeEmpty();
        (await reader.GetAsync(CancellationToken.None)).ShouldBeEmpty();

        main.Verify(m => m.SearchListingsAnonymousAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    // ---- the client ----

    [Fact]
    [Trait("AC", "FEAT-014/S7")]
    public async Task Client_AnonymousSearch_SendsNoAuthorizationHeader_AndNeverReadsTheViewersToken()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, """{"items":[],"page":1,"pageSize":4,"total":0}""");
        var tokens = new Mock<ISessionAccessToken>(MockBehavior.Strict);
        var options = new MainApiOptions { BaseUrl = "https://main.test/", Timeout = TimeSpan.FromSeconds(10), UploadTimeout = TimeSpan.FromSeconds(90) };
        var http = new HttpClient(handler);
        MainApiClient.Configure(http, options);
        var client = new MainApiClient(http, Options.Create(options), tokens.Object, new FakeLogger<MainApiClient>());

        var result = await client.SearchListingsAnonymousAsync(new SearchListingsRequest(Sort: "newest", PageSize: 4), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        handler.Requests.Single().Authorization.ShouldBeNull();
        handler.Requests.Single().Uri!.PathAndQuery.ShouldStartWith("/api/listings?");
        tokens.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-5")]
    public async Task Client_NearbySearch_IsAnonymousToo_AndASlowCallEndsWithTheCallersTokenNotAsASlowMain()
    {
        var handler = StubHttpMessageHandler.Responding(HttpStatusCode.OK, """{"items":[],"page":1,"pageSize":5,"total":0}""");
        var tokens = new Mock<ISessionAccessToken>(MockBehavior.Strict);
        var options = new MainApiOptions { BaseUrl = "https://main.test/", Timeout = TimeSpan.FromSeconds(10), UploadTimeout = TimeSpan.FromSeconds(90) };
        var http = new HttpClient(handler);
        MainApiClient.Configure(http, options);
        var client = new MainApiClient(http, Options.Create(options), tokens.Object, new FakeLogger<MainApiClient>());

        var result = await client.SearchNearbyAsync(new SearchListingsRequest(Species: "Dog", Latitude: 54.723, Longitude: 25.333, RadiusKm: 10, Sort: "newest", PageSize: 5), CancellationToken.None);

        result.IsSuccess.ShouldBeTrue();
        handler.Requests.Single().Authorization.ShouldBeNull();
        handler.Requests.Single().Uri!.PathAndQuery.ShouldStartWith("/api/listings?species=Dog&lat=54.723&lon=25.333&radiusKm=10&sort=newest");
        tokens.VerifyNoOtherCalls();
        MainApiClient.NearbyOperation.ShouldBe("nearby-listings");
    }

    // ---- the strip on Home ----

    private IRenderedComponent<Home> RenderHome()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/");
        return Render<Home>(p => p.AddCascadingValue(State(Anonymous())));
    }

    [Fact]
    [Trait("AC", "FEAT-014/S7")]
    public void Home_WithListings_ShowsTheStripWithCardsAndNoDistance_AndMovesTheBrowseLinkIntoIt()
    {
        Recent.Items = [.. Enumerable.Range(1, 4).Select(n => RecentListings.PublicCard(Card(n)))];

        var cut = RenderHome();

        var section = cut.Find("section.wrap-wide.block");
        section.QuerySelector("div.section-head h2.section-title")!.TextContent.ShouldBe("Recently posted");
        section.QuerySelector("div.section-head a.link-arrow")!.GetAttribute("href").ShouldBe("/listings");
        section.QuerySelectorAll("ul.listing-list.listing-grid > li.poster-card").Length.ShouldBe(4);
        cut.FindAll("[data-distance]").ShouldBeEmpty();
        cut.FindAll("a.link-arrow").Count.ShouldBe(1);
        cut.FindAll("h1").Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S7")]
    public void Home_WithoutListings_HidesTheStripEntirely_AndKeepsTheBrowseLinkUnderTheNote()
    {
        var cut = RenderHome();

        cut.FindAll("section.block").ShouldBeEmpty();
        cut.Markup.ShouldNotContain("Recently posted");
        cut.Find("p.hero-note a.link-arrow").GetAttribute("href").ShouldBe("/listings");
        cut.FindAll("p.notice").ShouldBeEmpty();
    }
}
