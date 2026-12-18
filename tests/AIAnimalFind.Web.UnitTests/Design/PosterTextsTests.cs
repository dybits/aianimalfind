using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Listings;
using AIAnimalFind.Web.Components.Pages.Listings;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace AIAnimalFind.Web.UnitTests.Design;

/// <summary>FEAT-039 T2: the texts of the poster by type (Lost, Found, none), the radio buttons that replace the two lists, and what a returning form keeps.</summary>
public sealed class PosterTextsTests : WebTestContext
{
    private readonly DefaultHttpContext _http = new() { User = VerifiedUser() };

    public PosterTextsTests()
    {
        Services.AddSingleton(new Mock<IMainApiClient>().Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 10, 14, 12, 0, 0, TimeSpan.Zero));
        Services.AddSingleton(new ListingInputValidator(time));
        Services.AddSingleton<TimeProvider>(time);
        _http.Request.ContentType = "multipart/form-data; boundary=test";
        _http.Request.Form = new FormCollection([]);
    }

    private IRenderedComponent<NewListing> RenderNew(string uri)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(uri);
        return Render<NewListing>(p => p.AddCascadingValue(_http));
    }

    [Theory]
    [Trait("AC", "FEAT-039/US-1")]
    [InlineData("/listings/new?type=lost", "lost", "LOST", "I lost a pet", "When was it lost?", "Last seen here", "A photo helps others recognise the animal.")]
    [InlineData("/listings/new?type=found", "found", "FOUND", "I found a pet", "When was it found?", "Found here", "A found pet needs at least one photo.")]
    [InlineData("/listings/new", "none", "New listing", "New listing", "Date the pet was lost or found", "Where was the pet lost or found?", "A photo helps others recognise the animal.")]
    public void New_TheTextsFollowTheType_AndAreNeutralBeforeAChoice(string uri, string kind, string word, string heading, string date, string place, string photoHint)
    {
        var cut = RenderNew(uri);

        cut.Find("div.lp-paper").GetAttribute("data-kind").ShouldBe(kind);
        cut.Find("h1 .lp-word").TextContent.ShouldBe(word);
        cut.Find("h1 .visually-hidden").TextContent.ShouldBe(heading);
        cut.Find("label[for=occurredOn]").TextContent.ShouldBe(date);
        cut.Find("fieldset[data-location-picker] > legend").TextContent.ShouldBe(place);
        cut.Find("#photos-hint").TextContent.ShouldBe(photoHint);
        cut.Find("fieldset#species legend").TextContent.ShouldBe("Who is it?");
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-1")]
    public void New_WithoutAType_TheWordIsNeverLost()
    {
        var cut = RenderNew("/listings/new");

        cut.Find("h1 .lp-word").TextContent.ShouldBe("New listing");
        cut.Find("div.lp-paper").TextContent.ShouldNotContain("LOST", Case.Sensitive);
        cut.Find("div.lp-paper").TextContent.ShouldNotContain("FOUND", Case.Sensitive);
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-1")]
    public void New_EveryTextThatFollowsTheType_CarriesBothTexts()
    {
        var cut = RenderNew("/listings/new?type=found");

        var texts = cut.FindAll("[data-kind-text]");
        texts.Count.ShouldBe(7, "the word, the heading, the date, the place, the map tip, the photo hint and the photo line of the note, nothing else");
        foreach (var text in texts)
        {
            text.GetAttribute("data-lost").ShouldNotBeNullOrWhiteSpace();
            text.GetAttribute("data-found").ShouldNotBeNullOrWhiteSpace();
        }

        cut.Find("label[for=occurredOn] [data-kind-text]").GetAttribute("data-lost").ShouldBe("When was it lost?");
        cut.Find("label[for=occurredOn] [data-kind-text]").GetAttribute("data-found").ShouldBe("When was it found?");
        cut.Find("fieldset[data-location-picker] > legend [data-kind-text]").GetAttribute("data-lost").ShouldBe("Last seen here");
        cut.Find("#photos-hint [data-kind-text]").GetAttribute("data-found").ShouldBe("A found pet needs at least one photo.");
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-1")]
    public void New_TheSwitchAndTheTilesAreNativeRadios_WithTheIdsAndValuesOfTheDesign()
    {
        var cut = RenderNew("/listings/new");

        cut.FindAll("input[name='Input.Type']").Select(radio => (radio.Id, radio.GetAttribute("value"), radio.GetAttribute("type")))
            .ShouldBe([("type-lost", "Lost", "radio"), ("type-found", "Found", "radio")]);
        cut.FindAll("input[name='Input.Species']").Select(radio => (radio.Id, radio.GetAttribute("value"), radio.GetAttribute("type")))
            .ShouldBe([("species-dog", "Dog", "radio"), ("species-cat", "Cat", "radio"), ("species-bird", "Bird", "radio"), ("species-other", "Other", "radio")]);
        cut.Find("fieldset#species").GetAttribute("role").ShouldBe("radiogroup");
        cut.FindAll("select#type, select#species, option[value=Lost], option[value=Dog]").ShouldBeEmpty();
        cut.FindAll("input[name='Input.Type']:checked, input[name='Input.Species']:checked").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-1")]
    public void New_TheTilesHaveDecorativePictures_WithSizes_AndTheBirdAndThePawComeFromTheSprite()
    {
        var cut = RenderNew("/listings/new");

        foreach (var picture in cut.FindAll(".lp-tile img"))
        {
            picture.GetAttribute("alt").ShouldBe(string.Empty);
            picture.GetAttribute("width").ShouldBe("84");
            picture.GetAttribute("height").ShouldBe("84");
        }

        cut.Find("label:has(#species-bird) use").GetAttribute("href").ShouldBe("/img/icons.svg#i-bird");
        cut.Find("label:has(#species-other) use").GetAttribute("href").ShouldBe("/img/icons.svg#i-paw");
        File.ReadAllText(Path.Combine(SourceTree.WebProject, "wwwroot", "img", "icons.svg")).ShouldContain("<symbol id=\"i-bird\" viewBox=\"0 0 24 24\">");
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-1")]
    public async Task New_AReturningForm_KeepsTheTypeAndTheSpecies_AndMarksTheMissingSpeciesOnTheGroup()
    {
        var cut = RenderNew("/listings/new?type=lost");

        await cut.Find("form").SubmitAsync();

        cut.FindAll("input[name='Input.Type']:checked").Select(radio => radio.Id).ShouldBe(["type-lost"]);
        var group = cut.Find("fieldset#species");
        group.GetAttribute("aria-invalid").ShouldBe("true");
        group.GetAttribute("aria-describedby").ShouldBe("species-error");
        cut.Find("#species-dog").HasAttribute("autofocus").ShouldBeTrue();
        cut.Find("#species-cat").HasAttribute("autofocus").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-1")]
    public void Edit_Fields_KeepTheTypeAndTheSpeciesAsText_WithoutTheSwitchOrTheTiles()
    {
        var cut = Render<ListingFormFields>(p => p.Add(f => f.Input, new ListingFormInput { Type = "Found", Species = "Cat" }).Add(f => f.Editing, true));

        cut.Find("#kind-fixed").TextContent.ShouldStartWith("Found cat:");
        cut.FindAll("input[type=radio][name='Input.Type'], input[type=radio][name='Input.Species'], fieldset#species").ShouldBeEmpty();
        cut.Find("label[for=occurredOn]").TextContent.ShouldBe("When was it found?");
        cut.FindAll("[data-kind-text]").ShouldBeEmpty("the type cannot change here, so no text swaps");
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-1")]
    public void New_HostileTextInTheFormIsEncoded()
    {
        var input = new ListingFormInput { Type = "Lost", AreaText = "<script>alert(1)</script>", Description = "<img src=x onerror=alert(1)>", Breed = "\"><b>x</b>" };
        var cut = Render<ListingFormFields>(p => p.Add(f => f.Input, input));

        cut.FindAll("script, img[onerror], b").ShouldBeEmpty("text becomes text, never markup");
        cut.Find("#areaText").GetAttribute("value").ShouldBe("<script>alert(1)</script>");
        cut.Find("#description").TextContent.ShouldBe("<img src=x onerror=alert(1)>");
    }
}
