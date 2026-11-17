using System.Reflection;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Pages.Listings;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>FEAT-017 T19: the redirect page after a chip match, and the redirect of the create and edit pages.</summary>
public sealed class PossibleMatchPageTests : WebTestContext
{
    private const string Chip = "981020000123456";

    private static readonly Guid _id = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid _counterpart = Guid.Parse("c7a1e3f2-5b94-4d08-a6c1-9e2d4f8b0a37");
    private static readonly Guid _photo = Guid.Parse("a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47");

    private readonly Mock<IMainApiClient> _main = new();
    private readonly DefaultHttpContext _http = new();

    public PossibleMatchPageTests()
    {
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        _http.RequestServices = new ServiceCollection().BuildServiceProvider();
    }

    private static MatchCardWire Card(Guid? id = null, string type = "Found", string[]? reasons = null) => new()
    {
        ListingId = id ?? _counterpart,
        Kind = "Chip",
        Title = "Found cat - Antakalnis",
        Type = type,
        Species = "Cat",
        OccurredOn = new DateOnly(2026, 10, 14),
        AreaText = "Vilnius, Antakalnis",
        ThumbnailPhotoId = _photo,
        ScorePercent = 100,
        DistanceBand = "Under1Km",
        DaysApart = 2,
        Reasons = [.. reasons ?? ["SameMicrochip"]],
    };

    private void Returns(ChipMatchesWire wire) =>
        _main.Setup(m => m.GetChipMatchesAsync(_id, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ChipMatchesWire>.Success(wire));

    private void Fails(int status) =>
        _main.Setup(m => m.GetChipMatchesAsync(_id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ChipMatchesWire>.Failed(new MainFailure(status, null, MainFailure.NoFieldErrors, null, null, null)));

    private IRenderedComponent<PossibleMatch> RenderPage() =>
        Render<PossibleMatch>(p => p.Add(c => c.Id, _id).AddCascadingValue(_http));

    private string Uri => Services.GetRequiredService<NavigationManager>().Uri;

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S1")]
    [Trait("AC", "FEAT-017/US-2/S3")]
    public void Renders_CardsAndNotice()
    {
        Returns(new ChipMatchesWire { Items = [Card()], MoreCount = 0 });

        var cut = RenderPage();

        cut.Find("h1").TextContent.ShouldBe(UiText.PossibleMatchHeadingLost);
        cut.Find("[data-chip-notice]").TextContent.ShouldBe(UiText.ChipMatchNotice);
        cut.Find("[data-chip-notice]").GetAttribute("aria-live").ShouldBe("polite");
        var card = cut.Find("[data-match-card]");
        card.QuerySelector("a")!.GetAttribute("href").ShouldBe($"/listings/{_counterpart:D}");
        card.TextContent.ShouldContain("Found cat - Antakalnis");
        card.TextContent.ShouldContain("Same microchip");
        card.TextContent.ShouldContain("100%");
        card.TextContent.ShouldContain("Less than 1 km away");
        card.TextContent.ShouldContain("2 days apart");
        card.QuerySelector("img")!.GetAttribute("src").ShouldBe(ListingPhotoProxyEndpoint.PathOf(_counterpart, _photo, "thumb"));
        cut.Find("h1").GetAttribute("tabindex").ShouldBe("-1");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S2")]
    public void Finder_SeesPossibleOwnerListingHeading()
    {
        Returns(new ChipMatchesWire { Items = [Card(type: "Lost")], MoreCount = 0 });

        RenderPage().Find("h1").TextContent.ShouldBe(UiText.PossibleMatchHeadingFound);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S3")]
    public void Card_HasNoChipNoExactPointNoContacts()
    {
        Returns(new ChipMatchesWire { Items = [Card()], MoreCount = 0 });

        var markup = RenderPage().Markup;

        markup.ShouldNotContain(Chip);
        markup.ShouldNotContain("mailto:", Case.Insensitive);
        markup.ShouldNotContain("tel:", Case.Insensitive);
        markup.ShouldNotContain("exact", Case.Insensitive);
        markup.ShouldNotContain("authorId", Case.Insensitive);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S4")]
    public void Page_OffersOpenMyListingAndNotSameAnimal()
    {
        Returns(new ChipMatchesWire { Items = [Card()], MoreCount = 0 });

        var cut = RenderPage();

        cut.Find("a.button").GetAttribute("href").ShouldBe($"/listings/{_id:D}");
        cut.Find("a.button").TextContent.ShouldBe(UiText.OpenMyListing);
        cut.Find("form button[type=submit]").TextContent.ShouldBe(UiText.NotTheSameAnimal);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S9")]
    public void EmptyItems_RedirectsToListing()
    {
        Returns(new ChipMatchesWire { Items = [], MoreCount = 0 });

        RenderPage();

        Uri.ShouldEndWith($"/listings/{_id:D}");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S10")]
    public void NotFound_ShowsNotFoundPage()
    {
        Fails(404);

        var cut = RenderPage();

        cut.Markup.ShouldNotContain("data-match-card");
        cut.FindAll("h1").ShouldNotBeEmpty();
        _http.Response.StatusCode.ShouldBe(404);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S9")]
    public void Conflict_RedirectsToListing()
    {
        Fails(409);

        RenderPage();

        Uri.ShouldEndWith($"/listings/{_id:D}");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S8")]
    public void Unavailable_ShowsAMessageAndTheWayToTheListing()
    {
        Fails(503);

        var cut = RenderPage();

        cut.Find(".notice").TextContent.ShouldBe(UiText.ListingsUnavailable);
        cut.Find("a.button").GetAttribute("href").ShouldBe($"/listings/{_id:D}");
        _http.Response.StatusCode.ShouldBe(503);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-5/S1")]
    public void MoreThanFive_ShowsAndNMoreLink()
    {
        Returns(new ChipMatchesWire { Items = [.. Enumerable.Range(0, 5).Select(_ => Card(Guid.NewGuid()))], MoreCount = 3 });

        var cut = RenderPage();

        cut.FindAll("[data-match-card]").Count.ShouldBe(5);
        cut.Find("[data-more] a").TextContent.ShouldBe("and 3 more");
        cut.Find("[data-more] a").GetAttribute("href").ShouldBe($"/listings/{_id:D}#possible-matches");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S2")]
    public async Task Dismiss_PostsAndReturns()
    {
        Returns(new ChipMatchesWire { Items = [Card()], MoreCount = 0 });
        _main.Setup(m => m.DismissMatchAsync(_id, _counterpart, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<bool>.Success(true));
        var cut = RenderPage();

        await cut.Find("form").SubmitAsync();

        _main.Verify(m => m.DismissMatchAsync(_id, _counterpart, It.IsAny<CancellationToken>()), Times.Once);
        Uri.ShouldEndWith($"/listings/{_id:D}/possible-match");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S2")]
    public async Task Dismiss_Failure_ShowsAMessageAndStays()
    {
        Returns(new ChipMatchesWire { Items = [Card()], MoreCount = 0 });
        _main.Setup(m => m.DismissMatchAsync(_id, _counterpart, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<bool>.Failed(new MainFailure(503, null, MainFailure.NoFieldErrors, null, null, MainUnavailableReason.ServerError)));
        var cut = RenderPage();

        await cut.Find("form").SubmitAsync();

        cut.Find("[data-action-message]").TextContent.ShouldBe(UiText.MatchActionFailed);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-2/S10")]
    public void Anonymous_IsRedirectedToLogin()
    {
        // The endpoint authorization of the page (the matrix test pins the full table): the page demands a signed-in user.
        typeof(PossibleMatch).GetCustomAttributes<AuthorizeAttribute>().ShouldHaveSingleItem().Policy.ShouldBeNull();
        typeof(PossibleMatch).GetCustomAttributes<AllowAnonymousAttribute>().ShouldBeEmpty();
        typeof(PossibleMatch).GetCustomAttributes<RouteAttribute>().Single().Template.ShouldBe("/listings/{id:guid}/possible-match");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-7/S3")]
    public void Markup_NeverContainsTheChipFromTheListing()
    {
        Returns(new ChipMatchesWire { Items = [Card(reasons: ["SameMicrochip", "SomethingFromTheFuture"])], MoreCount = 0 });

        var cut = RenderPage();

        cut.Markup.ShouldNotContain(Chip);
        cut.Find("title, h1").TextContent.ShouldNotContain(Chip);
        cut.FindAll("[data-reason]").Select(r => r.GetAttribute("data-reason")).ShouldBe(["SameMicrochip"]);
        cut.Markup.ShouldNotContain("SomethingFromTheFuture");
    }
}
