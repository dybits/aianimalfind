using System.Reflection;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Pages.Listings;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.Places;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>The "Search" and "Use this place" buttons of the publish and edit forms without JavaScript (ADR-0019): the geocoder is a Moq mock.</summary>
public sealed class PlaceActionTests : WebTestContext
{
    private static readonly Guid _listingId = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly PlaceSuggestion _gedimino = new("Gedimino prospektas 1, Senamiestis, Vilnius", "Gedimino prospektas", 54.68569, 25.28628);

    private readonly Mock<IMainApiClient> _main = new();
    private readonly Mock<IAuthenticationService> _authentication = new();
    private readonly DefaultHttpContext _http = new();

    public PlaceActionTests()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 10, 14, 12, 0, 0, TimeSpan.Zero));
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        Services.AddSingleton(new ListingInputValidator(time));
        Services.AddSingleton<TimeProvider>(time);
        _http.RequestServices = new ServiceCollection().AddSingleton(_authentication.Object).BuildServiceProvider();
        _http.Request.ContentType = "application/x-www-form-urlencoded";
        _http.Request.Form = new FormCollection([]);
        _http.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("203.0.113.9");
        _http.User = SessionTicketFactory.CreatePrincipal(new AuthMe(Guid.Parse("3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10"), "anna.k@example.com", ["User"]), "sid-test-0123456789ab");
    }

    private IRenderedComponent<NewListing> RenderNew()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo("/listings/new");
        return Render<NewListing>(p => p.AddCascadingValue(_http));
    }

    private static ListingFormInput InputOf<T>(IRenderedComponent<T> cut)
        where T : IComponent =>
        typeof(T).GetProperty("Input", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cut.Instance).ShouldBeOfType<ListingFormInput>();

    private static void Fill(ListingFormInput input)
    {
        input.Type = "Lost";
        input.Species = "Dog";
        input.OccurredOn = "2026-10-13";
        input.AreaText = "Vilnius, Zverynas";
        input.Latitude = "54.7234";
        input.Longitude = "25.3321";
        input.RadiusMetres = "700";
        input.Description = "Keep this description";
        input.Breed = "Beagle";
    }

    private void SearchReturns(PlaceSearchResult result) =>
        PlaceSearchMock.Setup(s => s.SearchAsync(It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(result);

    private void VerifyMainNeverCalled()
    {
        _main.Verify(m => m.CreateListingAsync(It.IsAny<NewListingRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        _main.Verify(m => m.EditListingAsync(It.IsAny<EditListingRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static async Task PressAsync(IRenderedComponent<NewListing> cut, string action, string? query = null, string? choice = null)
    {
        var input = InputOf(cut);
        input.PlaceAction = action;
        input.PlaceQuery = query;
        input.PlaceChoice = choice;
        await cut.Find("form").SubmitAsync();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S10")]
    public async Task New_Search_ShowsTheSuggestionsAsRadios_KeepsEveryValue_AndDoesNotCallMain()
    {
        SearchReturns(PlaceSearchResult.Found([_gedimino]));
        var cut = RenderNew();
        Fill(InputOf(cut));

        await PressAsync(cut, "search", "Gedimino pr 1");

        cut.FindAll("input[type=radio][name='Input.PlaceChoice']").Count.ShouldBe(1);
        cut.Find("input[type=radio][name='Input.PlaceChoice']").GetAttribute("value").ShouldBe("54.68569;25.28628;Gedimino prospektas");
        cut.Find("#place-status").TextContent.ShouldBe("Choose a place from the list.");
        cut.Find("#placeQuery").GetAttribute("value").ShouldBe("Gedimino pr 1");
        cut.Find("#latitude").GetAttribute("value").ShouldBe("54.7234");
        cut.Find("#radiusMetres").GetAttribute("value").ShouldBe("700");
        cut.Find("#areaText").GetAttribute("value").ShouldBe("Vilnius, Zverynas");
        cut.Find("#description").TextContent.ShouldBe("Keep this description");
        cut.Find("#breed").GetAttribute("value").ShouldBe("Beagle");
        cut.Markup.ShouldContain("Choose them again before you publish.");
        PlaceSearchMock.Verify(s => s.SearchAsync("Gedimino pr 1", "sub:3f2c1a5e-7a0b-4c53-9f38-5f6c7a1d2b10", It.IsAny<CancellationToken>()), Times.Once);
        VerifyMainNeverCalled();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S4")]
    public async Task New_Search_NothingFound_ShowsTheNotFoundTextAndLeavesTheFormUnchanged()
    {
        SearchReturns(PlaceSearchResult.Found([]));
        var cut = RenderNew();
        Fill(InputOf(cut));

        await PressAsync(cut, "search", "zzzzqqq nowhere");

        cut.Find("#place-status").TextContent.ShouldBe("No places found. Click the map or try a different spelling.");
        cut.FindAll("input[type=radio][name='Input.PlaceChoice']").ShouldBeEmpty();
        cut.Find("#latitude").GetAttribute("value").ShouldBe("54.7234");
        VerifyMainNeverCalled();
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-1/S5")]
    [Trait("AC", "FEAT-008/US-1/S8")]
    [InlineData(false, "Address search is temporarily unavailable. Click the map instead.")]
    [InlineData(true, "Too many searches. Wait a minute.")]
    public async Task New_Search_Unavailable_Or_RateLimited_ShowsTheTextOnAnOrdinaryPage(bool rateLimited, string text)
    {
        SearchReturns(rateLimited ? PlaceSearchResult.RateLimited(TimeSpan.FromSeconds(30)) : PlaceSearchResult.Unavailable());
        var cut = RenderNew();
        Fill(InputOf(cut));

        await PressAsync(cut, "search", "Gedimino");

        cut.Find("#place-status").TextContent.ShouldBe(text);
        _http.Response.StatusCode.ShouldBe(200);
        cut.Find("#latitude").GetAttribute("value").ShouldBe("54.7234");
        VerifyMainNeverCalled();
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-1/S7")]
    [InlineData(1, "Type at least 3 characters.")]
    [InlineData(2, "Use at most 100 characters.")]
    [InlineData(3, "Remove hidden or control characters from the search.")]
    public async Task New_Search_ARefusedText_ShowsAFieldErrorAndFocusesTheBox(int problem, string text)
    {
        SearchReturns(PlaceSearchResult.Invalid((PlaceQueryProblem)problem));
        var cut = RenderNew();

        await PressAsync(cut, "search", "ab");

        cut.Find("#placeQuery-error").TextContent.ShouldContain(text);
        cut.Find("#placeQuery").GetAttribute("aria-invalid").ShouldBe("true");
        cut.Find("#placeQuery").HasAttribute("autofocus").ShouldBeTrue();
        cut.Find("#listing-errors").TextContent.ShouldContain(UiText.CorrectMarkedFields);
        VerifyMainNeverCalled();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S1")]
    public async Task New_Use_FillsTheFieldsAndTheAreaName_AndKeepsTheRest()
    {
        var cut = RenderNew();
        Fill(InputOf(cut));

        await PressAsync(cut, "use", choice: "54.68569;25.28628;Gedimino prospektas");

        cut.Find("#latitude").GetAttribute("value").ShouldBe("54.68569");
        cut.Find("#longitude").GetAttribute("value").ShouldBe("25.28628");
        cut.Find("#areaText").GetAttribute("value").ShouldBe("Gedimino prospektas");
        cut.Find("#radiusMetres").GetAttribute("value").ShouldBe("700");
        cut.Find("#description").TextContent.ShouldBe("Keep this description");
        cut.Find("#place-status").TextContent.ShouldBe("Place chosen. Check the pin and the area name.");
        PlaceSearchMock.Verify(s => s.SearchAsync(It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        VerifyMainNeverCalled();
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-1/S1")]
    [InlineData("54.1;25.1;")]
    [InlineData("54.1;25.1;ab")]
    [InlineData("54.1;25.1;‮​")]
    public async Task New_Use_AnEmptyOrUnusableShortName_NeverOverwritesTheAreaText(string choice)
    {
        var cut = RenderNew();
        Fill(InputOf(cut));

        await PressAsync(cut, "use", choice: choice);

        cut.Find("#latitude").GetAttribute("value").ShouldBe("54.1");
        cut.Find("#longitude").GetAttribute("value").ShouldBe("25.1");
        cut.Find("#areaText").GetAttribute("value").ShouldBe("Vilnius, Zverynas");
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Security")]
    public async Task New_Use_ATamperedShortName_IsCleanedAgain()
    {
        var cut = RenderNew();
        Fill(InputOf(cut));

        await PressAsync(cut, "use", choice: "54.1;25.1;Shelter‮ road\r\nnumber 5;with semicolon");

        // Unsafe characters in the posted name: the name is dropped, the point (a valid number) is still used.
        cut.Find("#latitude").GetAttribute("value").ShouldBe("54.1");
        cut.Find("#areaText").GetAttribute("value").ShouldBe("Vilnius, Zverynas");
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Security")]
    public async Task New_Use_ANameWithSemicolons_KeepsTheWholeName()
    {
        var cut = RenderNew();
        Fill(InputOf(cut));

        await PressAsync(cut, "use", choice: "54.1;25.1;Pylimo gatve; Senamiestis");

        cut.Find("#areaText").GetAttribute("value").ShouldBe("Pylimo gatve; Senamiestis");
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-1/S6")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a choice")]
    [InlineData("54.1;25.1")]
    [InlineData("91;25.1;Name")]
    [InlineData("54.1;181;Name")]
    [InlineData("abc;25.1;Name")]
    [InlineData("NaN;25.1;Name")]
    [InlineData("54.1;Infinity;Name")]
    public async Task New_Use_AMalformedChoice_IsIgnored_AndNothingChanges(string? choice)
    {
        var cut = RenderNew();
        Fill(InputOf(cut));

        await PressAsync(cut, "use", choice: choice);

        cut.Find("#latitude").GetAttribute("value").ShouldBe("54.7234");
        cut.Find("#longitude").GetAttribute("value").ShouldBe("25.3321");
        cut.Find("#areaText").GetAttribute("value").ShouldBe("Vilnius, Zverynas");
        cut.Find("#place-status").TextContent.ShouldBe("Choose a place from the list.");
        VerifyMainNeverCalled();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S1")]
    public async Task New_AnUnknownPlaceAction_IsAnOrdinarySubmit()
    {
        var cut = RenderNew();

        await PressAsync(cut, "delete-everything");

        cut.Find("#type-error").TextContent.ShouldContain(UiText.TypeRequired);
        PlaceSearchMock.Verify(s => s.SearchAsync(It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S10")]
    public void New_TheTwoPlaceButtons_PostUrlencodedWithoutValidation()
    {
        PlaceSearchMock.Setup(s => s.SearchAsync(It.IsAny<string?>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(PlaceSearchResult.Found([_gedimino]));
        var cut = RenderNew();
        InputOf(cut).PlaceQuery = "x";
        cut.Render();

        var search = cut.Find("button[name='Input.PlaceAction'][value=search]");
        search.GetAttribute("formenctype").ShouldBe("application/x-www-form-urlencoded");
        search.HasAttribute("formnovalidate").ShouldBeTrue();
        cut.Find("form").GetAttribute("enctype").ShouldBe("multipart/form-data");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S10")]
    public void New_TheFirstSubmitButton_IsTheHiddenPublishButton_SoEnterNeverSearches()
    {
        var cut = RenderNew();

        var first = cut.Find("form").QuerySelector("button[type=submit]")!;
        first.TextContent.ShouldBe("Publish listing");
        first.HasAttribute("name").ShouldBeFalse();
        first.GetAttribute("tabindex").ShouldBe("-1");
        first.GetAttribute("aria-hidden").ShouldBe("true");
        first.ClassList.ShouldContain("visually-hidden");
        cut.Find("button[data-place-search]").GetAttribute("name").ShouldBe("Input.PlaceAction");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S10")]
    public void Edit_TheFirstSubmitButton_IsTheHiddenSaveButton_SoEnterNeverSearches()
    {
        var first = RenderEdit().Find("form").QuerySelector("button[type=submit]")!;

        first.TextContent.ShouldBe("Save changes");
        first.HasAttribute("name").ShouldBeFalse();
        first.GetAttribute("aria-hidden").ShouldBe("true");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S9")]
    public void Pages_AreForSignedInPeopleOnly()
    {
        typeof(NewListing).GetCustomAttribute<AuthorizeAttribute>().ShouldNotBeNull();
        typeof(EditListing).GetCustomAttribute<AuthorizeAttribute>().ShouldNotBeNull();
    }

    // ---- the edit page ----

    private static ListingDetailsWire Author() => new()
    {
        Id = _listingId,
        Title = "Lost dog - Antakalnis",
        Type = "Lost",
        Species = "Dog",
        Status = "Active",
        AreaText = "Vilnius, Antakalnis",
        ApproximateLocation = new ApproximateLocationWire(54.7233, 25.3327, 500),
        OccurredOn = new DateOnly(2026, 10, 14),
        Description = "Friendly dog",
        Collar = "Yes",
        Photos = [],
        ContactShared = new ContactSharedWire(false, false),
        Viewer = new ViewerWire(true, false),
        ExactLocation = new ExactLocationWire(54.723412, 25.332198, 600),
        Version = "AAAAAAAAB9E=",
        ContactSettings = new ContactSettingsWire(false, false, null),
    };

    private IRenderedComponent<EditListing> RenderEdit()
    {
        _main.Setup(m => m.GetListingAsync(_listingId, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingDetailsWire>.Success(Author()));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/listings/{_listingId:D}/edit");
        return Render<EditListing>(p => p.Add(c => c.Id, _listingId).AddCascadingValue(_http));
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S3")]
    public void Edit_ShowsTheSavedExactPointInTheFields_ForThePinToStartAt()
    {
        var cut = RenderEdit();

        cut.Find("#latitude").GetAttribute("value").ShouldBe("54.723412");
        cut.Find("#longitude").GetAttribute("value").ShouldBe("25.332198");
        cut.Find("[data-location-picker]").ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S10")]
    public async Task Edit_Search_ShowsSuggestions_AndSavesNothing()
    {
        SearchReturns(PlaceSearchResult.Found([_gedimino]));
        var cut = RenderEdit();
        var input = InputOf(cut);
        input.PlaceAction = "search";
        input.PlaceQuery = "Gedimino";

        await cut.Find("form").SubmitAsync();

        cut.FindAll("input[type=radio][name='Input.PlaceChoice']").Count.ShouldBe(1);
        cut.Find("#latitude").GetAttribute("value").ShouldBe("54.723412");
        cut.Find("input[name='Input.Version']").GetAttribute("value").ShouldBe("AAAAAAAAB9E=");
        VerifyMainNeverCalled();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S3")]
    public async Task Edit_Use_MovesThePoint_ButSavesNothingUntilSave()
    {
        var cut = RenderEdit();
        var input = InputOf(cut);
        input.PlaceAction = "use";
        input.PlaceChoice = "54.68569;25.28628;Gedimino prospektas";

        await cut.Find("form").SubmitAsync();

        cut.Find("#latitude").GetAttribute("value").ShouldBe("54.68569");
        cut.Find("#longitude").GetAttribute("value").ShouldBe("25.28628");
        cut.Find("#areaText").GetAttribute("value").ShouldBe("Gedimino prospektas");
        VerifyMainNeverCalled();
    }
}
