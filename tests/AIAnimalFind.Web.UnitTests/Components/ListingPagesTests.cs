using System.Reflection;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Pages.Listings;
using AIAnimalFind.Web.Components.Pages.My;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>The three listing pages of PR 1, rendered with a fake Main: states, texts, and what a viewer may see.</summary>
public sealed class ListingPagesTests : WebTestContext
{
    private static readonly Guid _listingId = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid _photoA = Guid.Parse("a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47");
    private static readonly Guid _photoB = Guid.Parse("b4e0f2d5-8c63-4a19-9f74-2d1e6b0c3f58");

    private readonly Mock<IMainApiClient> _main = new();
    private readonly Mock<IAuthenticationService> _authentication = new();
    private readonly DefaultHttpContext _http = new() { User = VerifiedUser() };

    public ListingPagesTests()
    {
        MainClientDefaults.NoMatches(_main);
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        _main.Setup(m => m.GetContactEligibilityAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ContactEligibilityWire>.Success(new ContactEligibilityWire { State = "Available" }));
        Services.AddSingleton(new ListingInputValidator(new FakeTimeProvider(new DateTimeOffset(2026, 10, 14, 12, 0, 0, TimeSpan.Zero))));
        Services.AddSingleton<TimeProvider>(new FakeTimeProvider(new DateTimeOffset(2026, 10, 14, 12, 0, 0, TimeSpan.Zero)));
        _http.RequestServices = new ServiceCollection().AddSingleton(_authentication.Object).BuildServiceProvider();
        _http.Request.ContentType = "multipart/form-data; boundary=test";
        _http.Request.Form = new FormCollection([]);
    }

    private static MainFailure Failure(int status, string? code = null) => new(status, code, MainFailure.NoFieldErrors, null, null, null);

    private static ListingDetailsWire Listing(bool author = false, string status = "Active", bool? chipMatchFound = null) => new()
    {
        Id = _listingId,
        Title = "Found cat - Antakalnis",
        Type = "Found",
        Species = "Cat",
        Status = status,
        AreaText = "Vilnius, Antakalnis",
        ApproximateLocation = new ApproximateLocationWire(54.7233, 25.3327, 500),
        OccurredOn = new DateOnly(2026, 10, 14),
        Description = "Friendly <b>cat</b>",
        HasChip = true,
        Photos = [new PhotoWire(_photoB, 1), new PhotoWire(_photoA, 0)],
        Viewer = new ViewerWire(author, false),
        ExactLocation = author ? new ExactLocationWire(54.723412, 25.332198) : null,
        ChipNumber = author ? "985112345678901" : null,
        ChipMatchFound = chipMatchFound,
    };

    private void ListingReturns(ListingDetailsWire listing) =>
        _main.Setup(m => m.GetListingAsync(_listingId, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingDetailsWire>.Success(listing));

    private void ListingFails(MainFailure failure) =>
        _main.Setup(m => m.GetListingAsync(_listingId, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingDetailsWire>.Failed(failure));

    private IRenderedComponent<ListingDetails> RenderDetails() =>
        Render<ListingDetails>(p => p.Add(c => c.Id, _listingId).AddCascadingValue(_http));

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S1")]
    public void Details_PublicViewer_SeesThePublicShapeAndNoPrivateData()
    {
        ListingReturns(Listing());

        var cut = RenderDetails();

        cut.Find("h1").TextContent.ShouldBe("Found cat - Antakalnis");
        cut.Markup.ShouldContain("Approximate area");
        cut.Markup.ShouldContain("Near Vilnius, Antakalnis, within about 500 m");
        // FEAT-035: the public point may stand in the map element (and only there); the exact point never.
        cut.Find("[data-listing-map]").GetAttribute("data-longitude").ShouldBe("25.3327");
        cut.Markup.ShouldContain("Microchipped");
        cut.Markup.ShouldNotContain("Only you and the moderators see");
        cut.Markup.ShouldNotContain("985112345678901");
        cut.Markup.ShouldNotContain("54.7234");
        cut.Markup.ShouldNotContain("This is your listing");
        cut.Find(".description").TextContent.ShouldBe("Friendly <b>cat</b>");
        cut.FindAll("b").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S1")]
    public void Details_Photos_AreOrderedByPositionAndGoThroughTheSameOriginProxy()
    {
        ListingReturns(Listing());

        var cut = RenderDetails();
        // The selected photo is the large print; the small prints are the OTHER photos, each linking to its own ?photo=n.
        var images = cut.FindAll("a.print-small img");

        images.Select(i => i.GetAttribute("src")).ShouldBe([$"/listing-photos/{_listingId:D}/{_photoB:D}/thumb"]);
        images[0].GetAttribute("alt").ShouldBe("Photo 2 of 2 of a found cat");
        images[0].GetAttribute("loading").ShouldBe("lazy");
        images[0].ParentElement!.GetAttribute("href").ShouldBe($"/listings/{_listingId:D}?photo=2");
        cut.Find("a.print-big").GetAttribute("href").ShouldBe($"/listing-photos/{_listingId:D}/{_photoA:D}/full");
        cut.Find("a.print-big img").GetAttribute("src").ShouldBe($"/listing-photos/{_listingId:D}/{_photoA:D}/thumb");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S2")]
    public void Details_NoPhotos_SaysNoPhoto()
    {
        ListingReturns(new ListingDetailsWire { Id = _listingId, Title = "t", Type = "Lost", Species = "Dog", Status = "Active", AreaText = "Vilnius", Photos = [] });

        RenderDetails().Find(".no-photo").TextContent.ShouldBe("No photo");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S4")]
    public void Details_Author_SeesTheExactLocationAndTheChipNumber()
    {
        ListingReturns(Listing(author: true));

        var cut = RenderDetails();

        cut.Markup.ShouldContain("This is your listing");
        // FEAT-035: the private lines stand as text under the map text of the map note.
        var lines = cut.FindAll(".note-map [data-only-you]").Concat(cut.FindAll(".note-map [data-only-you-chip]")).Select(p => p.TextContent).ToArray();
        lines.ShouldBe(["Only you and the moderators see the exact point: 54.72341, 25.3322", "Only you and the moderators see the chip number: 985112345678901"]);
        cut.Markup.ShouldNotContain("Only you see this");
        cut.Find("[data-listing-map]").GetAttribute("data-latitude").ShouldBe("54.7233");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S4")]
    public void Details_AuthorOfAClosedListing_SeesTheStatusAndReason()
    {
        var listing = Listing(author: true, status: "Closed");
        ListingReturns(new ListingDetailsWire
        {
            Id = listing.Id,
            Title = listing.Title,
            Type = listing.Type,
            Species = listing.Species,
            Status = "Closed",
            AreaText = listing.AreaText,
            OccurredOn = listing.OccurredOn,
            Photos = [],
            Viewer = new ViewerWire(true, false),
            CloseReason = "Reunited",
        });

        RenderDetails().Markup.ShouldContain("Status: Closed - Reunited with my pet");
    }

    [Fact]
    public void Details_AuthorOfARemovedListing_SeesTheModeratorReason()
    {
        ListingReturns(new ListingDetailsWire
        {
            Id = _listingId,
            Title = "t",
            Type = "Lost",
            Species = "Dog",
            Status = "Removed",
            AreaText = "Vilnius",
            Viewer = new ViewerWire(true, false),
            Removal = new RemovalWire("Spam", null),
        });

        RenderDetails().Markup.ShouldContain("Status: Removed by a moderator - Spam");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S3")]
    public void Details_Gone_Is410WithTheNoLongerActiveText()
    {
        ListingFails(Failure(410));

        var cut = RenderDetails();

        cut.Find("h1").TextContent.ShouldBe("This listing is no longer active");
        _http.Response.StatusCode.ShouldBe(410);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S3")]
    public void Details_Unknown_Is404()
    {
        ListingFails(Failure(404));

        var cut = RenderDetails();

        _http.Response.StatusCode.ShouldBe(404);
        cut.Find("h1").TextContent.ShouldBe(UiText.PageNotFound);
    }

    [Fact]
    public void Details_Throttled_Is429WithACalmText()
    {
        ListingFails(Failure(429));

        RenderDetails().Find(".notice").TextContent.ShouldBe(UiText.TooManyRequestsWithoutWait);
        _http.Response.StatusCode.ShouldBe(429);
    }

    [Theory]
    [InlineData(503, "auth-keys-unavailable")]
    [InlineData(503, null)]
    [InlineData(500, null)]
    public void Details_Outage_Is503AndKeepsTheSession(int status, string? code)
    {
        ListingFails(Failure(status, code));

        RenderDetails().Find(".notice").TextContent.ShouldBe(UiText.ListingsUnavailable);
        _http.Response.StatusCode.ShouldBe(503);
        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<AuthenticationProperties>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S4")]
    public void Details_RefusedToken_EndsTheSessionAndGoesToSignIn()
    {
        ListingFails(Failure(401));

        RenderDetails();

        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), SessionCookie.Scheme, It.IsAny<AuthenticationProperties>()), Times.Once);
        Services.GetRequiredService<NavigationManager>().Uri.ShouldContain($"/login?returnUrl={Uri.EscapeDataString($"/listings/{_listingId:D}")}&reason=session-ended");
    }

    [Fact]
    public void Details_NoHttpContext_StillRenders()
    {
        ListingReturns(Listing());

        var cut = Render<ListingDetails>(p => p.Add(c => c.Id, _listingId));

        cut.Find("h1").TextContent.ShouldBe("Found cat - Antakalnis");
    }

    [Fact]
    public void Details_ASightingOnly_IsExplained()
    {
        ListingReturns(new ListingDetailsWire { Id = _listingId, Title = "t", Type = "Found", Species = "Bird", Status = "Active", AreaText = "Vilnius", SightingOnly = true, Collar = "Yes" });

        var cut = RenderDetails();

        cut.Find("[data-sighting-label]").TextContent.ShouldBe("Sighting - not in custody");
        cut.Markup.ShouldNotContain("Where is the animal now");
        cut.Markup.ShouldContain("Collar");
    }

    // ---- My listings ----

    private static MyListingsWire Mine(int total, params MyListingWire[] items) => new() { Items = [.. items], Page = 1, PageSize = 20, Total = total };

    private static MyListingWire Row(string status = "Active", string? reason = null, Guid? thumbnail = null, RetentionWire? retention = null) => new()
    {
        Id = _listingId,
        Title = "Lost dog - Zverynas",
        Type = "Lost",
        Species = "Dog",
        Status = status,
        AreaText = "Vilnius, Zverynas",
        OccurredOn = new DateOnly(2026, 10, 12),
        CloseReason = reason,
        ThumbnailPhotoId = thumbnail,
        Retention = retention,
    };

    private IRenderedComponent<MyListings> RenderMine(string uri = "/my/listings")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(uri);
        return Render<MyListings>(p => p.AddCascadingValue(_http));
    }

    private void MineReturns(MyListingsWire list) =>
        _main.Setup(m => m.GetMyListingsAsync(It.IsAny<int>(), 20, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<MyListingsWire>.Success(list));

    // ---- FEAT-028: the deletion date of a closed listing ----

    private static ListingDetailsWire ClosedByAuthor(RetentionWire? retention) => new()
    {
        Id = _listingId,
        Title = "Lost dog - Zverynas",
        Type = "Lost",
        Species = "Dog",
        Status = "Closed",
        AreaText = "Vilnius, Zverynas",
        ApproximateLocation = new ApproximateLocationWire(54.7233, 25.3327, 500),
        OccurredOn = new DateOnly(2026, 10, 14),
        Description = "x",
        Photos = [],
        Viewer = new ViewerWire(true, false),
        ExactLocation = new ExactLocationWire(54.723412, 25.332198, 500),
        CloseReason = "Reunited",
        Retention = retention,
    };

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S1")]
    public void Details_AuthorOfAClosedListing_SeesTheDeletionDate_InWords()
    {
        ListingReturns(ClosedByAuthor(new RetentionWire(new DateOnly(2027, 6, 2), false)));

        var cut = RenderDetails();

        cut.Find("[data-retention]").TextContent.ShouldBe("Will be deleted on 2 June 2027");
        cut.Markup.ShouldNotContain("Reopen to keep it");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S1")]
    public void Details_AfterTheWarning_AlsoSaysHowToKeepIt()
    {
        ListingReturns(ClosedByAuthor(new RetentionWire(new DateOnly(2027, 6, 9), true)));

        var cut = RenderDetails();

        cut.Find("[data-retention]").TextContent.ShouldBe("Will be deleted on 9 June 2027. Reopen to keep it");
        cut.Find("[data-author-actions] button").TextContent.ShouldBe("Reopen");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S4")]
    public void Details_ActiveRemovedPublicOrNoDate_ShowNoDeletionDate()
    {
        ListingReturns(Listing(author: true, status: "Active"));
        RenderDetails().FindAll("[data-retention]").ShouldBeEmpty();

        ListingReturns(Listing(author: false, status: "Closed"));
        RenderDetails().Markup.ShouldNotContain("Will be deleted");

        ListingReturns(ClosedByAuthor(null));
        RenderDetails().FindAll("[data-retention]").ShouldBeEmpty();

        ListingReturns(Listing(author: true, status: "Removed"));
        RenderDetails().FindAll("[data-retention]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S1")]
    public void Mine_ClosedListings_ShowTheDate_AfterTheWarningAlsoTheHint_OthersNothing()
    {
        MineReturns(Mine(4, Row("Closed", "Reunited", retention: new RetentionWire(new DateOnly(2027, 6, 2), false)), Row("Closed", "Other", retention: new RetentionWire(new DateOnly(2027, 6, 9), true)), Row("Active"), Row("Removed")));

        var cut = RenderMine();

        var notes = cut.FindAll("[data-retention]");
        notes.Count.ShouldBe(2);
        notes[0].TextContent.ShouldBe("Will be deleted on 2 June 2027");
        notes[1].TextContent.ShouldBe("Will be deleted on 9 June 2027. Reopen to keep it");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S9")]
    public void Mine_Empty_SaysSoAndOffersBothWaysToPost()
    {
        MineReturns(Mine(0));

        var cut = RenderMine();

        cut.Markup.ShouldContain("You have no listings yet");
        cut.Find("a[href='/listings/new?type=lost']").TextContent.ShouldBe("I lost a pet");
        cut.Find("a[href='/listings/new?type=found']").TextContent.ShouldBe("I found a pet");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S9")]
    public void Mine_Rows_ShowTitleStatusAreaDateReasonAndThumbnailThroughTheProxy()
    {
        MineReturns(Mine(2, Row(thumbnail: _photoA), Row(status: "Closed", reason: "Reunited")));

        var cut = RenderMine();

        var rows = cut.FindAll(".my-card, .my-archive li");
        rows.Count.ShouldBe(2);
        rows[0].QuerySelector("a")!.GetAttribute("href").ShouldBe($"/listings/{_listingId:D}");
        rows[0].QuerySelector("img")!.GetAttribute("src").ShouldBe($"/listing-photos/{_listingId:D}/{_photoA:D}/thumb");
        rows[0].QuerySelector("img")!.GetAttribute("alt").ShouldBe(string.Empty);
        rows[0].TextContent.ShouldContain("Vilnius, Zverynas");
        rows[0].TextContent.ShouldContain("12 October 2026");
        rows[1].QuerySelector("img").ShouldBeNull();
        rows[1].TextContent.ShouldContain("Reunited with my pet");
        rows[1].QuerySelector(".badge")!.TextContent.ShouldBe("Closed");
        rows[0].QuerySelector(".badge-type")!.TextContent.ShouldBe("Lost");
    }

    [Theory]
    [InlineData("/my/listings", 1, 45, true, false)]
    [InlineData("/my/listings?page=2", 2, 45, true, true)]
    [InlineData("/my/listings?page=3", 3, 45, false, true)]
    [InlineData("/my/listings?page=0", 1, 45, true, false)]
    [InlineData("/my/listings?page=99999", 1000, 45, false, true)]
    public void Mine_Paging_OffersPreviousAndNextOnlyWhereTheyLead(string uri, int expectedPage, int total, bool next, bool previous)
    {
        _main.Setup(m => m.GetMyListingsAsync(expectedPage, 20, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<MyListingsWire>.Success(Mine(total, Row())));

        var cut = RenderMine(uri);

        cut.FindAll("a").Any(a => a.TextContent == "Next page").ShouldBe(next);
        cut.FindAll("a").Any(a => a.TextContent == "Previous page").ShouldBe(previous);
        _main.Verify(m => m.GetMyListingsAsync(expectedPage, 20, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-3/S9")]
    [InlineData(503)]
    [InlineData(500)]
    [InlineData(429)]
    public void Mine_Outage_Is503AndCalm(int status)
    {
        _main.Setup(m => m.GetMyListingsAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<MyListingsWire>.Failed(Failure(status)));

        var cut = RenderMine();

        cut.Find(".notice").TextContent.ShouldBe(UiText.ListingsUnavailable);
        _http.Response.StatusCode.ShouldBe(503);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S9")]
    public void Mine_RefusedToken_EndsTheSession()
    {
        _main.Setup(m => m.GetMyListingsAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<MyListingsWire>.Failed(Failure(401)));

        RenderMine();

        Services.GetRequiredService<NavigationManager>().Uri.ShouldContain("/login?returnUrl=%2Fmy%2Flistings&reason=session-ended");
    }

    [Fact]
    public void Mine_Forbidden_GoesToAccessDenied()
    {
        _main.Setup(m => m.GetMyListingsAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<MyListingsWire>.Failed(Failure(403)));

        RenderMine();

        Services.GetRequiredService<NavigationManager>().Uri.ShouldEndWith("/access-denied");
    }

    // ---- New listing ----

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S8")]
    public void New_AndMyListings_NeedASignedInPerson_WhileTheDetailsPageIsPublic()
    {
        typeof(NewListing).GetCustomAttribute<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().ShouldNotBeNull();
        typeof(MyListings).GetCustomAttribute<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().ShouldNotBeNull();
        typeof(ListingDetails).GetCustomAttribute<Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute>().ShouldNotBeNull();
    }

    private IRenderedComponent<NewListing> RenderNew(string uri = "/listings/new", HttpContext? http = null)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(uri);
        return Render<NewListing>(p => p.AddCascadingValue(http ?? _http));
    }

    private static ListingFormInput InputOf(IRenderedComponent<NewListing> cut) =>
        typeof(NewListing).GetProperty("Input", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cut.Instance).ShouldBeOfType<ListingFormInput>();

    private static void Fill(ListingFormInput input, string type = "Lost")
    {
        input.Type = type;
        input.Species = "Dog";
        input.OccurredOn = "2026-10-13";
        input.AreaText = "Vilnius, Zverynas";
        input.Latitude = "54.7234";
        input.Longitude = "25.3321";
        input.RadiusMetres = "500";
        input.WhereNow = type == "Found" ? "WithFinder" : null;
    }

    private static DefaultHttpContext WithPhotos(DefaultHttpContext http, params int[] lengths)
    {
        var files = new FormFileCollection();
        foreach (var length in lengths)
        {
            files.Add(new FormFile(new MemoryStream(new byte[length]), 0, length, "photos", "p.jpg"));
        }

        http.Request.Form = new FormCollection([], files);
        return http;
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public void New_Render_HasTheFormWithEveryFieldTheTemplateNeeds()
    {
        var cut = RenderNew();

        cut.Find("form").GetAttribute("enctype").ShouldBe("multipart/form-data");
        cut.Find("form").GetAttribute("method").ShouldBe("post");
        cut.Find("form").HasAttribute("data-submit-once").ShouldBeTrue();
        foreach (var id in new[] { "type", "species", "occurredOn", "areaText", "latitude", "longitude", "radiusMetres", "description", "breed", "colour", "size", "chipNumber", "collar", "photos" })
        {
            cut.FindAll($"#{id}").Count.ShouldBe(1, id);
        }

        cut.Find("#occurredOn").GetAttribute("value").ShouldBeNull();
        cut.Find("#occurredOn").HasAttribute("data-default-today").ShouldBeTrue();
        cut.Find("#radiusMetres").GetAttribute("value").ShouldBe("500");
        cut.Find("input[type=file]").HasAttribute("multiple").ShouldBeTrue();
        cut.Find("button[type=submit]:not([name])").TextContent.ShouldBe("Publish listing");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-1/S4")]
    public void Form_ChipField_Allows64Chars_AndShowsHint()
    {
        var cut = RenderNew();

        cut.Find("#chipNumber").GetAttribute("maxlength").ShouldBe("64");
        cut.Find("#chipNumber-hint").TextContent.ShouldContain(UiText.ChipHint);
        cut.Find("#chipNumber-hint").TextContent.ShouldNotContain("981");
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S1")]
    [InlineData("/listings/new?type=lost", "I lost a pet", "Lost")]
    [InlineData("/listings/new?type=FOUND", "I found a pet", "Found")]
    [InlineData("/listings/new?type=other", "New listing", "")]
    [InlineData("/listings/new", "New listing", "")]
    public void New_TypeFromTheQuery_SetsTheHeadingAndTheChoice(string uri, string heading, string selected)
    {
        var cut = RenderNew(uri);

        cut.FindAll("h1").Count.ShouldBe(1);
        cut.Find("h1 .visually-hidden").TextContent.ShouldBe(heading);
        cut.FindAll("input[name='Input.Type']:checked").Select(radio => radio.GetAttribute("value") ?? string.Empty).SingleOrDefault().ShouldBe(selected == string.Empty ? null : selected);
        cut.FindAll("select#type, select#species").ShouldBeEmpty("the type and the species are radio buttons, not a list");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-6/S2")]
    public void New_UnverifiedSession_ShowsTheNoticeAndTheLink_InsteadOfTheForm()
    {
        _http.User = User();

        var cut = RenderNew();

        cut.Find("[data-verify-email]").TextContent.ShouldBe("Verify your e-mail address to publish a listing");
        cut.Find("a[data-verify-link]").GetAttribute("href").ShouldBe("/account/email-verification");
        cut.FindAll("form").ShouldBeEmpty();
        cut.FindAll("button[type=submit]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-6/S2")]
    public void New_SessionWithoutTheClaim_CountsAsNotVerified()
    {
        _http.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity([], "test"));

        RenderNew().FindAll("form").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-6/S1")]
    public void New_VerifiedSession_ShowsTheForm_AndNoNotice()
    {
        var cut = RenderNew();

        cut.FindAll("form").ShouldNotBeEmpty();
        cut.FindAll("[data-verify-email]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-6/S2")]
    public async Task New_MainAnswers403EmailNotVerified_ShowsTheSameNotice_AndKeepsNothingSent()
    {
        _main.Setup(m => m.CreateListingAsync(It.IsAny<NewListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingDetailsWire>.Failed(Failure(403, "email-not-verified")));
        var cut = RenderNew();
        Fill(InputOf(cut));

        await cut.Find("form").SubmitAsync();

        cut.Find("[data-verify-email]").TextContent.ShouldBe(UiText.PublishNeedsVerifiedEmail);
        cut.Find("a[data-verify-link]").GetAttribute("href").ShouldBe("/account/email-verification");
        _http.Response.StatusCode.ShouldBe(403);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-6/S3")]
    public void New_AfterVerifying_TheRefreshedClaimShowsTheForm()
    {
        _http.User = User();
        RenderNew().FindAll("form").ShouldBeEmpty();

        _http.User = VerifiedUser();

        RenderNew().FindAll("form").ShouldNotBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S3")]
    public void New_FoundHint_SaysAPhotoIsNeeded()
    {
        RenderNew("/listings/new?type=found").Find("#photos-hint").TextContent.ShouldBe("A found pet needs at least one photo.");
        RenderNew("/listings/new?type=lost").Find("#photos-hint").TextContent.ShouldBe("A photo helps others recognise the animal.");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S5")]
    public async Task New_SubmitWithNothing_ShowsFieldMessagesFocusAndTheSummary()
    {
        var cut = RenderNew();

        await cut.Find("form").SubmitAsync();

        cut.Find("#type-error").TextContent.ShouldContain(UiText.TypeRequired);
        cut.Find("#type").GetAttribute("aria-invalid").ShouldBe("true");
        cut.Find("#type-lost").HasAttribute("autofocus").ShouldBeTrue();
        cut.Find("#listing-errors").TextContent.ShouldContain(UiText.CorrectMarkedFields);
        _main.Verify(m => m.CreateListingAsync(It.IsAny<NewListingRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S3")]
    public async Task New_FoundWithoutPhotos_IsRefusedBeforeMainIsCalled()
    {
        var cut = RenderNew();
        Fill(InputOf(cut), "Found");

        await cut.Find("form").SubmitAsync();

        cut.Find("#photos-error").TextContent.ShouldContain("Add at least 1 photo of the animal");
        _main.Verify(m => m.CreateListingAsync(It.IsAny<NewListingRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S2")]
    public async Task New_LostWithoutPhotos_IsPublishedAndRedirectsToTheListing()
    {
        NewListingRequest? sent = null;
        _main.Setup(m => m.CreateListingAsync(It.IsAny<NewListingRequest>(), It.IsAny<CancellationToken>()))
            .Callback<NewListingRequest, CancellationToken>((r, _) => sent = r)
            .ReturnsAsync(MainResult<ListingDetailsWire>.Success(Listing()));
        var cut = RenderNew();
        Fill(InputOf(cut));

        await cut.Find("form").SubmitAsync();

        Services.GetRequiredService<NavigationManager>().Uri.ShouldEndWith($"/listings/{_listingId:D}");
        sent.ShouldNotBeNull().Photos.ShouldBeEmpty();
        sent.Fields["type"].ShouldBe("Lost");
        sent.Fields["latitude"].ShouldBe("54.7234");
    }

    [Theory]
    [Trait("AC", "FEAT-017/US-2/S1")]
    [Trait("AC", "FEAT-017/US-2/S5")]
    [InlineData(true, "/possible-match")]
    [InlineData(false, "")]
    [InlineData(null, "")]
    public async Task NewListing_ChipMatchFound_DecidesTheRedirect(bool? found, string suffix)
    {
        _main.Setup(m => m.CreateListingAsync(It.IsAny<NewListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingDetailsWire>.Success(Listing(author: true, chipMatchFound: found)));
        var cut = RenderNew();
        Fill(InputOf(cut));

        await cut.Find("form").SubmitAsync();

        var uri = Services.GetRequiredService<NavigationManager>().Uri;
        uri.ShouldEndWith($"/listings/{_listingId:D}{suffix}");
        uri.ShouldNotContain("985112345678901");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public async Task New_FoundWithPhotos_SendsThePhotosAndSkipsTheEmptyPartOfAnEmptyFileInput()
    {
        NewListingRequest? sent = null;
        _main.Setup(m => m.CreateListingAsync(It.IsAny<NewListingRequest>(), It.IsAny<CancellationToken>()))
            .Callback<NewListingRequest, CancellationToken>((r, _) => sent = r)
            .ReturnsAsync(MainResult<ListingDetailsWire>.Success(Listing()));
        var http = WithPhotos(_http, 1000, 2000);
        http.Request.Form = new FormCollection([], new FormFileCollection
        {
            new FormFile(new MemoryStream(new byte[1000]), 0, 1000, "photos", "a.jpg"),
            new FormFile(new MemoryStream(), 0, 0, "photos", string.Empty),
            new FormFile(new MemoryStream(new byte[5]), 0, 5, "other", "x.jpg"),
        });
        var cut = RenderNew("/listings/new?type=found", http);
        Fill(InputOf(cut), "Found");

        await cut.Find("form").SubmitAsync();

        sent.ShouldNotBeNull().Photos.Count.ShouldBe(1);
        sent.Photos[0].Length.ShouldBe(1000);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public async Task New_RefusedFormWithPhotos_KeepsTheTextAndAsksToChooseTheFilesAgain()
    {
        var cut = RenderNew("/listings/new?type=found", WithPhotos(_http, 1000));
        var input = InputOf(cut);
        Fill(input, "Found");
        input.Latitude = "north";

        await cut.Find("form").SubmitAsync();

        cut.Markup.ShouldContain("Please select your photos again");
        cut.Find("#latitude").GetAttribute("value").ShouldBe("north");
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S7")]
    [InlineData(429, "daily-listing-limit", "You have reached the daily limit of 5 new listings")]
    [InlineData(409, "active-listing-limit", "You can have at most 20 active listings. Close one first.")]
    [InlineData(409, "try-again", "Your previous request is still being processed. Please try again in a moment.")]
    [InlineData(503, "photo-store-unavailable", "Publishing is temporarily unavailable. Please try again in a moment.")]
    [InlineData(503, "auth-keys-unavailable", "Publishing is temporarily unavailable. Please try again in a moment.")]
    public async Task New_MainRefusal_ShowsTheStoryTextAndKeepsWhatWasTyped(int status, string code, string text)
    {
        _main.Setup(m => m.CreateListingAsync(It.IsAny<NewListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingDetailsWire>.Failed(Failure(status, code)));
        var cut = RenderNew();
        Fill(InputOf(cut));

        await cut.Find("form").SubmitAsync();

        cut.Find("#listing-errors").TextContent.ShouldContain(text);
        cut.Find("#areaText").GetAttribute("value").ShouldBe("Vilnius, Zverynas");
        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<AuthenticationProperties>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S5")]
    public async Task New_MainFieldRefusal_IsShownOnTheField()
    {
        _main.Setup(m => m.CreateListingAsync(It.IsAny<NewListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingDetailsWire>.Failed(new MainFailure(400, null, new Dictionary<string, string[]> { ["radiusMetres"] = ["radius.out-of-range"] }, null, null, null)));
        var cut = RenderNew();
        Fill(InputOf(cut));

        await cut.Find("form").SubmitAsync();

        cut.Find("#radiusMetres-error").TextContent.ShouldContain("Enter a radius from 50 m to 10 000 m.");
        cut.Find("#radiusMetres").HasAttribute("autofocus").ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-5/S4")]
    public async Task New_RefusedToken_EndsTheSessionAndComesBackToTheForm()
    {
        _main.Setup(m => m.CreateListingAsync(It.IsAny<NewListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingDetailsWire>.Failed(Failure(401)));
        var cut = RenderNew();
        Fill(InputOf(cut));

        await cut.Find("form").SubmitAsync();

        Services.GetRequiredService<NavigationManager>().Uri.ShouldContain("/login?returnUrl=%2Flistings%2Fnew&reason=session-ended");
    }

    [Fact]
    public async Task New_SubmitWithoutHttpContext_DoesNothing()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/listings/new");
        var cut = Render<NewListing>();

        await cut.Find("form").SubmitAsync();

        _main.VerifyNoOtherCalls();
    }

    // ---- FEAT-016: the AI notice next to the description ----

    private const string ExpectedNotice =
        "The text of this field (and breed, colour, size and collar) is sent to the AI model (Claude) for analysis to find matches. " +
        "Do not enter personal data: no phone number, e-mail, address or name. " +
        "E-mails, phone numbers and links are also removed automatically as a safety net.";

    [Fact]
    [Trait("AC", "FEAT-016/US-3/S1")]
    public void NewListing_Renders_TheAiNoticeNextToTheDescription()
    {
        var cut = RenderNew();

        var notice = cut.Find("#description-ai-notice");
        notice.TextContent.ShouldBe(UiText.AuthorTextAiNotice);
        // FEAT-035: the notice shares a row with the counter, directly under the field.
        notice.ParentElement!.ClassList.ShouldContain("char-foot");
        notice.ParentElement.PreviousElementSibling.ShouldNotBeNull().Id.ShouldBe("description");
        notice.Closest(".field")!.QuerySelector("#description").ShouldNotBeNull();
        cut.FindAll("#description-ai-notice").Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-3/S2")]
    public void Notice_IsInformationNotAnError_AndAddsNoCheckbox()
    {
        var cut = RenderNew();

        var notice = cut.Find("#description-ai-notice");
        notice.ClassList.ShouldContain("hint");
        notice.ClassList.ShouldNotContain("field-error");
        notice.HasAttribute("role").ShouldBeFalse();
        notice.HasAttribute("aria-live").ShouldBeFalse();
        notice.Closest(".field-error").ShouldBeNull();
        cut.FindAll("input[type=checkbox]").Select(box => box.Id).ShouldBe(["sightingOnly"], ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-3/S3")]
    public async Task DescriptionTextarea_AriaDescribedBy_ListsTheNoticeAndTheError()
    {
        var cut = RenderNew();
        cut.Find("#description").GetAttribute("aria-describedby").ShouldBe("description-ai-notice");

        Fill(InputOf(cut));
        InputOf(cut).Description = new string('x', 2001);
        await cut.Find("form").SubmitAsync();

        cut.Find("#description-error").TextContent.ShouldContain("Error");
        cut.Find("#description").GetAttribute("aria-describedby").ShouldBe("description-error description-ai-notice");
        cut.Find("#description-ai-notice").TextContent.ShouldBe(UiText.AuthorTextAiNotice);
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-6/S2")]
    public void Notice_WordingIsPinned()
    {
        UiText.AuthorTextAiNotice.ShouldBe(ExpectedNotice);
        UiText.AuthorTextAiNotice.ShouldContain("(and breed, colour, size and collar)");
        UiText.AuthorTextAiNotice.ShouldContain("E-mails, phone numbers and links are also removed automatically");
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-3/S5")]
    public void ListingDetailsPage_DoesNotShowTheNotice()
    {
        ListingReturns(Listing());

        RenderDetails().Markup.ShouldNotContain("description-ai-notice");
        RenderDetails().Markup.ShouldNotContain("sent to the AI model");
        ListingReturns(Listing(author: true));
        RenderDetails().Markup.ShouldNotContain("sent to the AI model");
    }
}
