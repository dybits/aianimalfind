using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Layout;
using AIAnimalFind.Web.Components.Pages;
using AIAnimalFind.Web.Components.Pages.Listings;
using AIAnimalFind.Web.Hosting;
using AIAnimalFind.Web.Hosting.ColdStart;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.ColdStart;

/// <summary>The "waking up" notice and the three read pages (FEAT-019, ADR-0031): component tests with Moq, no network.</summary>
public sealed class WakingPagesTests : WebTestContext
{
    private static readonly Guid _listingId = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");

    private readonly Mock<IMainApiClient> _main = new();
    private readonly DefaultHttpContext _http = new();

    public WakingPagesTests()
    {
        MainClientDefaults.NoMatches(_main);
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
    }

    private static MainFailure Waking() => MainFailure.Unavailable(MainUnavailableReason.Waking);

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S1")]
    public void WakingNotice_IsAStatusRegionWithEnglishText_ATryAgainLinkAndAHiddenFailureText()
    {
        _http.Request.Path = "/listings/abc";
        _http.Request.QueryString = new QueryString("?species=Cat&page=2");

        var cut = Render<WakingNotice>(p => p.AddCascadingValue(_http));

        var region = cut.Find("[data-wake-status]");
        region.GetAttribute("role").ShouldBe("status");
        region.GetAttribute("aria-live").ShouldBe("polite");
        region.GetAttribute("data-max-wait-seconds").ShouldBe("130");
        cut.Find("[data-wake-text]").TextContent.ShouldBe("The service is waking up, this can take up to a minute.");
        var link = cut.Find("a[data-wake-retry]");
        link.GetAttribute("href").ShouldBe("/listings/abc?species=Cat&page=2");
        link.TextContent.ShouldBe("Try again");
        cut.Find("[data-wake-failed]").HasAttribute("hidden").ShouldBeTrue();
        cut.FindAll("meta[http-equiv]").ShouldBeEmpty();
    }

    [Theory]
    [InlineData("/listings?x=1", "/listings?x=1")]
    [InlineData("/", "/")]
    [InlineData("//evil.example/x", "/")]
    [InlineData("/\\evil.example", "/")]
    [InlineData("https://evil.example", "/")]
    [InlineData("listings", "/")]
    [InlineData("", "/")]
    [InlineData(null, "/")]
    [Trait("AC", "FEAT-019/NFR-Security")]
    public void WakingNotice_TryAgainUrl_IsALocalPathOnly(string? value, string expected) =>
        WakingNotice.LocalUrl(value).ShouldBe(expected);

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S1")]
    public void WakingNotice_WithoutAnHttpContext_LinksToTheHomePage()
    {
        var cut = Render<WakingNotice>();

        cut.Find("a[data-wake-retry]").GetAttribute("href").ShouldBe("/");
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S1")]
    public void Search_Waking_ShowsTheNoticeInsteadOfTheResults_Status503_RetryAfter5()
    {
        _main.Setup(m => m.SearchListingsAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingPageWire>.Failed(Waking()));
        Services.GetRequiredService<NavigationManager>().NavigateTo("/listings");

        var cut = Render<SearchListings>(p => p.AddCascadingValue(_http));

        cut.FindAll("[data-wake-status]").Count.ShouldBe(1);
        cut.FindAll("[data-search-message]").ShouldBeEmpty();
        cut.FindAll("li.listing-card").ShouldBeEmpty();
        cut.FindAll("[data-no-results]").ShouldBeEmpty();
        _http.Response.StatusCode.ShouldBe(StatusCodes.Status503ServiceUnavailable);
        _http.Response.Headers.RetryAfter.ToString().ShouldBe("5");
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S6")]
    public void Search_OrdinaryOutage_StillShowsTheUnavailableText_NoWakingNotice()
    {
        _main.Setup(m => m.SearchListingsAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingPageWire>.Failed(MainFailure.Unavailable(MainUnavailableReason.Timeout)));
        Services.GetRequiredService<NavigationManager>().NavigateTo("/listings");

        var cut = Render<SearchListings>(p => p.AddCascadingValue(_http));

        cut.FindAll("[data-wake-status]").ShouldBeEmpty();
        cut.Find("[data-search-message]").TextContent.ShouldBe(UiText.ListingsUnavailable);
        _http.Response.Headers.ContainsKey("Retry-After").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S1")]
    public void Details_Waking_ShowsTheNotice_Status503_RetryAfter5_NoErrorText()
    {
        _main.Setup(m => m.GetListingAsync(_listingId, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingDetailsWire>.Failed(Waking()));

        var cut = Render<ListingDetails>(p => p.Add(c => c.Id, _listingId).AddCascadingValue(_http));

        cut.FindAll("[data-wake-status]").Count.ShouldBe(1);
        cut.FindAll("p.notice-error").ShouldBeEmpty();
        cut.Markup.ShouldNotContain(UiText.ListingsUnavailable);
        _http.Response.StatusCode.ShouldBe(StatusCodes.Status503ServiceUnavailable);
        _http.Response.Headers.RetryAfter.ToString().ShouldBe("5");
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S6")]
    public void Details_OrdinaryOutage_IsUnchanged()
    {
        _main.Setup(m => m.GetListingAsync(_listingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingDetailsWire>.Failed(MainFailure.Unavailable(MainUnavailableReason.ServerError, 500)));

        var cut = Render<ListingDetails>(p => p.Add(c => c.Id, _listingId).AddCascadingValue(_http));

        cut.FindAll("[data-wake-status]").ShouldBeEmpty();
        cut.Find(".notice").TextContent.ShouldBe(UiText.ListingsUnavailable);
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S2")]
    public void Home_Waking_Is200_ShowsTheNoticeInTheStrip_AndKeepsTheHero()
    {
        Gate.TryBeginWake();

        var cut = Render<Home>(p => p.AddCascadingValue(_http));

        cut.FindAll("[data-wake-status]").Count.ShouldBe(1);
        cut.Find("h1").ShouldNotBeNull();
        cut.Find("a[href='/listings/new?type=lost']").ShouldNotBeNull();
        _http.Response.StatusCode.ShouldBe(StatusCodes.Status200OK);
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S2")]
    public void Home_NotWaking_HasNoNotice()
    {
        var cut = Render<Home>(p => p.AddCascadingValue(_http));

        cut.FindAll("[data-wake-status]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S2")]
    public async Task RecentListings_WakingIsNotStored_TheNextCallAsksMainAgain()
    {
        var time = new FakeTimeProvider();
        var cache = new RecentListingsCache(time);
        var main = new Mock<IMainApiClient>();
        var answers = new Queue<MainResult<ListingPageWire>>(
        [
            MainResult<ListingPageWire>.Failed(Waking()),
            MainResult<ListingPageWire>.Success(new ListingPageWire { Items = [new ListingSummaryWire { Id = _listingId, Title = "Cat" }], Page = 1, PageSize = 4, Total = 1 }),
        ]);
        main.Setup(m => m.SearchListingsAnonymousAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>())).ReturnsAsync(() => answers.Dequeue());
        var recent = new RecentListings(main.Object, cache, Microsoft.Extensions.Options.Options.Create(new MainApiOptions { BaseUrl = "https://main.test/" }));

        (await recent.GetAsync(Xunit.TestContext.Current.CancellationToken)).ShouldBeEmpty();
        var second = await recent.GetAsync(Xunit.TestContext.Current.CancellationToken);

        second.Count.ShouldBe(1);
        main.Verify(m => m.SearchListingsAnonymousAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1/S2")]
    public async Task RecentListings_AnOrdinaryFailure_IsStillStoredFor10Seconds_AndASuccessFor60()
    {
        RecentListingsCache.FailureLifetime.ShouldBe(TimeSpan.FromSeconds(10));
        RecentListingsCache.SuccessLifetime.ShouldBe(TimeSpan.FromSeconds(60));

        var time = new FakeTimeProvider();
        var cache = new RecentListingsCache(time);
        var main = new Mock<IMainApiClient>();
        main.Setup(m => m.SearchListingsAnonymousAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingPageWire>.Failed(MainFailure.Unavailable(MainUnavailableReason.Timeout)));
        var recent = new RecentListings(main.Object, cache, Microsoft.Extensions.Options.Options.Create(new MainApiOptions { BaseUrl = "https://main.test/" }));

        await recent.GetAsync(Xunit.TestContext.Current.CancellationToken);
        await recent.GetAsync(Xunit.TestContext.Current.CancellationToken);

        main.Verify(m => m.SearchListingsAnonymousAsync(It.IsAny<SearchListingsRequest>(), It.IsAny<CancellationToken>()), Times.Once);
    }
}

public sealed class WakeStatusEndpointTests
{
    private static async Task<(int Status, string Body, IHeaderDictionary Headers)> CallAsync(ColdStartState state)
    {
        var time = new FakeTimeProvider();
        var gate = new ColdStartGate(time, Microsoft.Extensions.Options.Options.Create(new ColdStartOptions()));
        switch (state)
        {
            case ColdStartState.Waking:
                gate.TryBeginWake();
                break;
            case ColdStartState.Ready:
                gate.MarkReady();
                break;
            case ColdStartState.Failed:
                gate.TryBeginWake();
                gate.CompleteWake(success: false);
                break;
        }

        var context = new DefaultHttpContext { RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider() };
        context.Response.Body = new MemoryStream();
        await WakeStatusEndpoint.Respond(context, gate).ExecuteAsync(context);
        context.Response.Body.Position = 0;
        return (context.Response.StatusCode, await new StreamReader(context.Response.Body).ReadToEndAsync(Xunit.TestContext.Current.CancellationToken), context.Response.Headers);
    }

    [Theory]
    [InlineData(0, "ready")]
    [InlineData(1, "waking")]
    [InlineData(2, "ready")]
    [InlineData(3, "failed")]
    [Trait("AC", "FEAT-019/US-1/S1")]
    public async Task Status_ReturnsTheStateJson_NoStore_200(int state, string expected)
    {
        var (status, body, headers) = await CallAsync((ColdStartState)state);

        status.ShouldBe(200);
        body.ShouldBe($$"""{"state":"{{expected}}"}""");
        headers.CacheControl.ToString().ShouldBe("no-store");
        headers.ContainsKey("Set-Cookie").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-019/US-1")]
    public void Endpoint_IsAnonymous_AndNotInOpenApi()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddSingleton(new ColdStartGate(TimeProvider.System, Microsoft.Extensions.Options.Options.Create(new ColdStartOptions())));
        using var app = builder.Build();
        app.MapWakeStatus();

        var endpoint = ((Microsoft.AspNetCore.Routing.IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Single(e => e.RoutePattern.RawText == WakeStatusEndpoint.Path);

        endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>().ShouldNotBeNull();
        endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.IExcludeFromDescriptionMetadata>()!.ExcludeFromDescription.ShouldBeTrue();
        endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.HttpMethodMetadata>()!.HttpMethods.ShouldBe(["GET"]);
    }
}
