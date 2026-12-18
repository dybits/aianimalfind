using System.Reflection;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Listings;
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

/// <summary>
/// Where the found animal is now and the sighting label on the pages (FEAT-008 US-4): the form, the detail page, the cards and
/// "My listings", rendered with a fake Main.
/// </summary>
public sealed class WhereNowPagesTests : WebTestContext
{
    private static readonly Guid _listingId = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid _photoA = Guid.Parse("a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47");

    private readonly Mock<IMainApiClient> _main = new();
    private readonly Mock<IAuthenticationService> _authentication = new();
    private readonly DefaultHttpContext _http = new() { User = VerifiedUser() };

    public WhereNowPagesTests()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 10, 14, 12, 0, 0, TimeSpan.Zero));
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        Services.AddSingleton(new ListingInputValidator(time));
        Services.AddSingleton<TimeProvider>(time);
        _http.RequestServices = new ServiceCollection().AddSingleton(_authentication.Object).BuildServiceProvider();
        _http.Request.ContentType = "multipart/form-data; boundary=test";
        _http.Request.Form = new FormCollection([]);
    }

    private static ListingDetailsWire Listing(
        string type = "Found",
        bool sighting = false,
        WhereNowWire? whereNow = null,
        bool author = false,
        int photos = 1) => new()
        {
            Id = _listingId,
            Title = type == "Found" ? "Found cat - Antakalnis" : "Lost cat - Antakalnis",
            Type = type,
            Species = "Cat",
            Status = "Active",
            AreaText = "Vilnius, Antakalnis",
            ApproximateLocation = new ApproximateLocationWire(54.7233, 25.3327, 500),
            OccurredOn = new DateOnly(2026, 10, 14),
            Description = "Friendly cat",
            Collar = "Unknown",
            SightingOnly = sighting,
            WhereNow = whereNow,
            Photos = [.. Enumerable.Range(0, photos).Select(index => new PhotoWire(_photoA, index))],
            Viewer = new ViewerWire(author, false),
            ExactLocation = author ? new ExactLocationWire(54.723412, 25.332198, 600) : null,
            Version = author ? "AAAAAAAAB9E=" : null,
        };

    private void ListingReturns(ListingDetailsWire listing) =>
        _main.Setup(m => m.GetListingAsync(_listingId, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingDetailsWire>.Success(listing));

    private IRenderedComponent<ListingDetails> RenderDetails() => Render<ListingDetails>(p => p.Add(c => c.Id, _listingId).AddCascadingValue(_http));

    private IRenderedComponent<NewListing> RenderNew(string uri)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(uri);
        return Render<NewListing>(p => p.AddCascadingValue(_http));
    }

    private IRenderedComponent<EditListing> RenderEdit()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/listings/{_listingId:D}/edit");
        return Render<EditListing>(p => p.Add(c => c.Id, _listingId).AddCascadingValue(_http));
    }

    private static ListingFormInput InputOf<T>(IRenderedComponent<T> cut)
        where T : IComponent =>
        typeof(T).GetProperty("Input", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cut.Instance).ShouldBeOfType<ListingFormInput>();

    private static void FillFound(ListingFormInput input, string? whereNow, string? name = null, bool sighting = false)
    {
        input.Type = "Found";
        input.Species = "Cat";
        input.OccurredOn = "2026-10-13";
        input.AreaText = "Vilnius, Antakalnis";
        input.Latitude = "54.7234";
        input.Longitude = "25.3321";
        input.RadiusMetres = "500";
        input.WhereNow = whereNow;
        input.WhereNowName = name;
        input.SightingOnly = sighting;
    }

    private DefaultHttpContext WithOnePhoto()
    {
        _http.Request.Form = new FormCollection([], new FormFileCollection { new FormFile(new MemoryStream(new byte[1000]), 0, 1000, "photos", "a.jpg") });
        return _http;
    }

    // ---- the form ----

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S1")]
    [Trait("AC", "FEAT-008/US-4/S2")]
    public void New_Found_AsksWhereTheAnimalIsNow_WithFourPillsAndTheNameHint()
    {
        var cut = RenderNew("/listings/new?type=found");

        cut.Find("[data-found-only]").HasAttribute("hidden").ShouldBeFalse();
        cut.Find("fieldset#whereNow legend").TextContent.ShouldBe("Where is the animal now?");
        var radios = cut.FindAll("input[type=radio][name='Input.WhereNow']");
        radios.Select(radio => radio.GetAttribute("value")).ShouldBe(["WithFinder", "Shelter", "VetClinic", "Sighting"]);
        radios.Select(radio => radio.Id).ShouldBe(["whereNow-withfinder", "whereNow-shelter", "whereNow-vetclinic", "whereNow-sighting"]);
        cut.FindAll("fieldset#whereNow label").Select(label => label.TextContent.Trim()).ShouldBe(["With me", "At a shelter", "At a vet clinic", "I only saw it"]);
        cut.FindAll("input[type=checkbox]").ShouldBeEmpty("the old sighting checkbox is gone");
        cut.Find("#whereNow-hint").TextContent.ShouldBe("I only saw the animal, it is not in my custody. Only for a found pet. A photo of the animal is still needed.");
        cut.Find("[data-where-now-name] #whereNowName").ShouldNotBeNull();
        cut.Find("[data-where-now-name]").HasAttribute("hidden").ShouldBeFalse("the server never hides the name field: without the script nobody could reach it");
        cut.Find("label[for=whereNowName]").TextContent.ShouldBe("Name of the shelter or clinic");
        cut.Find("#whereNowName-hint").TextContent.ShouldBe("Name of the shelter or clinic - not your address");
        cut.Find("#whereNowName").GetAttribute("maxlength").ShouldBe("100");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S9")]
    public void New_Lost_HidesTheSightingAndWhereNowQuestions()
    {
        var cut = RenderNew("/listings/new?type=lost");

        cut.Find("[data-found-only]").HasAttribute("hidden").ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S4")]
    public void Edit_Sighting_ChecksTheSightingPill_AndAFoundListingShowsItsChoice()
    {
        ListingReturns(Listing(sighting: true, author: true));
        var sighting = RenderEdit();
        sighting.Find("#whereNow-sighting").HasAttribute("checked").ShouldBeTrue();
        sighting.FindAll("input[name='Input.WhereNow']:checked").Count.ShouldBe(1);
        sighting.FindAll("#sightingOnly").ShouldBeEmpty();

        ListingReturns(Listing(whereNow: new WhereNowWire("Shelter", "Vilnius city shelter"), author: true));
        var found = RenderEdit();
        found.Find("fieldset#whereNow").HasAttribute("hidden").ShouldBeFalse();
        found.Find("#whereNow-sighting").HasAttribute("checked").ShouldBeFalse();
        found.Find("input[name='Input.WhereNow'][value=Shelter]").HasAttribute("checked").ShouldBeTrue();
        found.Find("input[name='Input.WhereNow'][value=WithFinder]").HasAttribute("checked").ShouldBeFalse();
        found.Find("#whereNowName").GetAttribute("value").ShouldBe("Vilnius city shelter");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S1")]
    public async Task New_FoundWithoutAChoice_IsRefusedBeforeMainIsCalled_WithTheMessageOnTheField()
    {
        var cut = RenderNew("/listings/new?type=found");
        FillFound(InputOf(cut), whereNow: null);
        WithOnePhoto();

        await cut.Find("form").SubmitAsync();

        cut.Find("#whereNow-error").TextContent.ShouldContain("Choose where the animal is now");
        cut.Find("#listing-errors").TextContent.ShouldContain(UiText.CorrectMarkedFields);
        _main.Verify(m => m.CreateListingAsync(It.IsAny<NewListingRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S3")]
    public async Task New_ClinicWithoutAName_ShowsEnterTheNameOfTheClinicAndSavesNothing()
    {
        var cut = RenderNew("/listings/new?type=found");
        FillFound(InputOf(cut), "VetClinic");
        WithOnePhoto();

        await cut.Find("form").SubmitAsync();

        cut.Find("#whereNowName-error").TextContent.ShouldContain("Enter the name of the clinic");
        cut.Find("#whereNowName").GetAttribute("aria-invalid").ShouldBe("true");
        _main.Verify(m => m.CreateListingAsync(It.IsAny<NewListingRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S2")]
    public async Task New_ShelterWithAName_SendsKindAndNameToMain()
    {
        NewListingRequest? sent = null;
        _main.Setup(m => m.CreateListingAsync(It.IsAny<NewListingRequest>(), It.IsAny<CancellationToken>()))
            .Callback<NewListingRequest, CancellationToken>((r, _) => sent = r)
            .ReturnsAsync(MainResult<ListingDetailsWire>.Success(Listing()));
        var cut = RenderNew("/listings/new?type=found");
        FillFound(InputOf(cut), "Shelter", "Vilnius city shelter");
        WithOnePhoto();

        await cut.Find("form").SubmitAsync();

        var fields = sent.ShouldNotBeNull().Fields;
        fields["whereNow"].ShouldBe("Shelter");
        fields["whereNowName"].ShouldBe("Vilnius city shelter");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S4")]
    [Trait("AC", "FEAT-008/US-4/S5")]
    public async Task New_Sighting_SendsNoWhereNowAndStillNeedsAPhoto()
    {
        NewListingRequest? sent = null;
        _main.Setup(m => m.CreateListingAsync(It.IsAny<NewListingRequest>(), It.IsAny<CancellationToken>()))
            .Callback<NewListingRequest, CancellationToken>((r, _) => sent = r)
            .ReturnsAsync(MainResult<ListingDetailsWire>.Success(Listing()));
        var cut = RenderNew("/listings/new?type=found");
        FillFound(InputOf(cut), ListingFormInput.WhereNowSighting);

        await cut.Find("form").SubmitAsync();
        cut.Find("#photos-error").TextContent.ShouldContain("Add at least 1 photo of the animal");
        sent.ShouldBeNull();

        WithOnePhoto();
        await cut.Find("form").SubmitAsync();
        var fields = sent.ShouldNotBeNull().Fields;
        fields["sightingOnly"].ShouldBe("true");
        fields.ContainsKey("whereNow").ShouldBeFalse();
        fields.ContainsKey("whereNowName").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S9")]
    public async Task New_Lost_NeverSendsWhereNow()
    {
        NewListingRequest? sent = null;
        _main.Setup(m => m.CreateListingAsync(It.IsAny<NewListingRequest>(), It.IsAny<CancellationToken>()))
            .Callback<NewListingRequest, CancellationToken>((r, _) => sent = r)
            .ReturnsAsync(MainResult<ListingDetailsWire>.Success(Listing("Lost")));
        var cut = RenderNew("/listings/new?type=lost");
        FillFound(InputOf(cut), "Shelter", "Vilnius city shelter");
        InputOf(cut).Type = "Lost";

        await cut.Find("form").SubmitAsync();

        sent.ShouldNotBeNull().Fields.Keys.ShouldNotContain("whereNow");
        sent.Fields.Keys.ShouldNotContain("whereNowName");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S8")]
    public async Task Edit_ShelterToWithFinder_SendsTheNewChoiceWithoutAName()
    {
        ListingReturns(Listing(whereNow: new WhereNowWire("Shelter", "Vilnius city shelter"), author: true));
        EditListingRequest? sent = null;
        _main.Setup(m => m.EditListingAsync(It.IsAny<EditListingRequest>(), It.IsAny<CancellationToken>()))
            .Callback<EditListingRequest, CancellationToken>((r, _) => sent = r)
            .ReturnsAsync(MainResult<ListingDetailsWire>.Success(Listing(whereNow: new WhereNowWire("WithFinder", null), author: true)));
        var cut = RenderEdit();
        InputOf(cut).WhereNow = "WithFinder";

        await cut.Find("form").SubmitAsync();

        var fields = sent.ShouldNotBeNull().Fields;
        fields["whereNow"].ShouldBe("WithFinder");
        fields.ContainsKey("whereNowName").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S10")]
    public void Edit_ListingOfSomeoneElse_IsTheNotFoundPage_AndNoFormIsShown()
    {
        ListingReturns(Listing(whereNow: new WhereNowWire("WithFinder", null), author: false));

        var cut = RenderEdit();

        cut.Find("h1").TextContent.ShouldBe(UiText.PageNotFound);
        cut.FindAll("input[name='Input.WhereNow']").ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S11")]
    [InlineData(typeof(NewListing))]
    [InlineData(typeof(EditListing))]
    public void PublishAndEditPages_AreForSignedInUsersOnly(Type page)
    {
        page.GetCustomAttributes<Microsoft.AspNetCore.Authorization.AuthorizeAttribute>().ShouldNotBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S4")]
    public void TheOldSightingWording_IsGoneFromEveryPageAndText()
    {
        var files = Directory.EnumerateFiles(SourceTree.WebProject, "*.*", SearchOption.AllDirectories)
            .Where(path => (path.EndsWith(".razor", StringComparison.Ordinal) || path.EndsWith(".cs", StringComparison.Ordinal))
                && !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

        foreach (var path in files)
        {
            var text = File.ReadAllText(path);
            text.ShouldNotContain("only seen, not taken", Case.Insensitive, path);
            text.ShouldNotContain("did not take it", Case.Insensitive, path);
            text.ShouldNotContain("sighting only", Case.Insensitive, path);
        }
    }

    // ---- "Add a photo" notice ----

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S12")]
    [InlineData("Found", 0, true)]
    [InlineData("Found", 1, false)]
    [InlineData("Lost", 0, false)]
    public void Edit_AddAPhotoNotice_OnlyForAFoundListingWithoutPhotos(string type, int photos, bool shown)
    {
        ListingReturns(Listing(type, whereNow: type == "Found" ? new WhereNowWire("WithFinder", null) : null, author: true, photos: photos));

        var cut = RenderEdit();

        cut.FindAll("[data-add-photo-notice]").Count.ShouldBe(shown ? 1 : 0);
        if (shown)
        {
            cut.Find("[data-add-photo-notice]").TextContent.ShouldContain("Add a photo");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S12")]
    public async Task Edit_FoundWithoutAPhoto_CannotSaveUntilOneIsAdded()
    {
        ListingReturns(Listing(whereNow: new WhereNowWire("WithFinder", null), author: true, photos: 0));
        var cut = RenderEdit();

        await cut.Find("form").SubmitAsync();

        cut.Find("#photos-error").TextContent.ShouldContain(UiText.FoundNeedsOnePhoto);
        _main.Verify(m => m.EditListingAsync(It.IsAny<EditListingRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ---- display ----

    [Theory]
    [Trait("AC", "FEAT-008/US-4/S1")]
    [Trait("AC", "FEAT-008/US-4/S2")]
    [InlineData("WithFinder", null, "With the finder")]
    [InlineData("Shelter", "Vilnius city shelter", "At a shelter: Vilnius city shelter")]
    [InlineData("VetClinic", "Antakalnis vet clinic", "At a vet clinic: Antakalnis vet clinic")]
    public void Details_ShowsWhereTheAnimalIsNow(string kind, string? name, string expected)
    {
        ListingReturns(Listing(whereNow: new WhereNowWire(kind, name)));

        var cut = RenderDetails();

        cut.Find("[data-where-now]").TextContent.ShouldBe(expected);
        cut.Markup.ShouldContain("Where is the animal now");
        cut.FindAll("[data-sighting-label]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S2")]
    public void Details_TheShelterName_IsEncodedAndNothingElseOfTheFinderAppears()
    {
        ListingReturns(Listing(whereNow: new WhereNowWire("Shelter", "<b>Evil</b> & co")));

        var cut = RenderDetails();

        cut.Markup.ShouldContain("&lt;b&gt;Evil&lt;/b&gt; &amp; co");
        cut.FindAll("[data-where-now] b").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S4")]
    public void Details_Sighting_ShowsTheLabelAndNoWhereNow()
    {
        ListingReturns(Listing(sighting: true));

        var cut = RenderDetails();

        cut.Find("[data-sighting-label]").TextContent.ShouldBe("Sighting - not in custody");
        cut.FindAll("[data-where-now]").ShouldBeEmpty();
        cut.Markup.ShouldNotContain("only seen, not taken");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S9")]
    public void Details_Lost_HasNeitherWhereNowNorSightingLabel()
    {
        ListingReturns(Listing("Lost"));

        var cut = RenderDetails();

        cut.FindAll("[data-where-now]").ShouldBeEmpty();
        cut.FindAll("[data-sighting-label]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S4")]
    public void SearchCard_Sighting_ShowsTheLabel_AndADetailedFoundCardDoesNot()
    {
        var sighting = Render<ListingCard>(p => p.Add(c => c.Item, new ListingSummaryWire { Id = _listingId, Title = "Found cat", Type = "Found", Species = "Cat", SightingOnly = true }));
        var found = Render<ListingCard>(p => p.Add(c => c.Item, new ListingSummaryWire { Id = _listingId, Title = "Found cat", Type = "Found", Species = "Cat" }));

        sighting.Find("[data-sighting-label]").TextContent.ShouldBe("Sighting - not in custody");
        found.FindAll("[data-sighting-label]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S4")]
    public void MyListings_Sighting_ShowsTheLabel()
    {
        _main.Setup(m => m.GetMyListingsAsync(It.IsAny<int>(), 20, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<MyListingsWire>.Success(new MyListingsWire
        {
            Total = 2,
            Page = 1,
            PageSize = 20,
            Items =
            [
                new MyListingWire { Id = _listingId, Title = "Found cat", Type = "Found", Species = "Cat", Status = "Active", AreaText = "Vilnius", SightingOnly = true },
                new MyListingWire { Id = _listingId, Title = "Found dog", Type = "Found", Species = "Dog", Status = "Active", AreaText = "Vilnius", WhereNowKind = "Shelter" },
            ],
        }));
        Services.GetRequiredService<NavigationManager>().NavigateTo("/my/listings");

        var cut = Render<MyListings>(p => p.AddCascadingValue(_http));

        cut.FindAll("[data-sighting-label]").Count.ShouldBe(1);
        cut.FindAll(".my-card")[0].QuerySelector("[data-sighting-label]")!.TextContent.ShouldBe("Sighting - not in custody");
    }
}
