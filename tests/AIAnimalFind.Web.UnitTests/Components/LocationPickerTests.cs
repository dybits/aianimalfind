using AIAnimalFind.Web.Components.Listings;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.Places;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;

namespace AIAnimalFind.Web.UnitTests.Components;

/// <summary>The static markup of the place picker (ADR-0019): what a visitor without JavaScript and a screen reader get, and the hooks the script reads.</summary>
public sealed class LocationPickerTests : WebTestContext
{
    private IRenderedComponent<LocationPicker> Render(
        ListingFormInput? input = null,
        ListingFormErrors? errors = null,
        IReadOnlyList<PlaceSuggestion>? suggestions = null,
        string? message = null) =>
        Render<LocationPicker>(p => p
            .Add(x => x.Input, input ?? new ListingFormInput())
            .Add(x => x.Errors, errors ?? ListingFormErrors.None)
            .Add(x => x.Suggestions, suggestions ?? [])
            .Add(x => x.PlaceMessage, message));

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S11")]
    public void Render_TheFieldsAreAlwaysThere_WithLabels_AndNeverHidden()
    {
        var cut = Render(new ListingFormInput { Latitude = "54.68716", Longitude = "25.27971" });

        foreach (var (id, label, name) in new[] { ("latitude", "Latitude", "Input.Latitude"), ("longitude", "Longitude", "Input.Longitude"), ("radiusMetres", "How far could it be?, in metres", "Input.RadiusMetres"), ("areaText", "Area name", "Input.AreaText") })
        {
            cut.Find($"label[for={id}]").TextContent.ShouldBe(label);
            var input = cut.Find($"#{id}");
            input.GetAttribute("name").ShouldBe(name);
            input.HasAttribute("hidden").ShouldBeFalse();
        }

        cut.Find("#latitude").GetAttribute("value").ShouldBe("54.68716");
        cut.Find("#longitude").GetAttribute("value").ShouldBe("25.27971");
        cut.Find("#radiusMetres").GetAttribute("value").ShouldBe("500");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S11")]
    public void Render_TheMapHasAnAccessibleNameAndTheInstruction()
    {
        var cut = Render();

        var map = cut.Find("[data-map]");
        map.GetAttribute("role").ShouldBe("application");
        map.GetAttribute("aria-label").ShouldBe("Map: choose the place");
        map.GetAttribute("aria-describedby").ShouldBe("map-instruction");
        cut.Find("#map-instruction").TextContent.ShouldBe("Use the coordinates fields as an alternative to dragging the pin.");
        map.HasAttribute("hidden").ShouldBeTrue("the script shows the map; without it nothing empty is shown");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S10")]
    public void Render_WithoutJavaScript_TheTextExplainsWhatToDo()
    {
        var cut = Render();

        cut.Find("[data-map-fallback]").TextContent.ShouldBe("The map needs JavaScript. Enter the address and press Search, or type the coordinates.");
        cut.Find("[data-map-fallback]").HasAttribute("hidden").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S10")]
    public void Render_MapSwitchedOff_ShowsTheTextAndTheFieldsAndNoMap()
    {
        SetMap(enabled: false);

        var cut = Render();

        cut.FindAll("[data-map]").ShouldBeEmpty();
        cut.FindAll("[data-map-attribution]").ShouldBeEmpty();
        cut.Find("[data-location-picker]").GetAttribute("data-map-enabled").ShouldBe("false");
        cut.Find("[data-location-picker]").HasAttribute("data-tile-url").ShouldBeFalse();
        cut.Find("[data-map-fallback]").TextContent.ShouldContain("The map needs JavaScript");
        cut.FindAll("#latitude, #longitude, #radiusMetres, #placeQuery").Count.ShouldBe(4);
        cut.Markup.ShouldNotContain("sees your IP address");
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Policy")]
    public void Render_ShowsTheOpenStreetMapAttributionAsALink_AndTheIpSentence()
    {
        var cut = Render();

        var link = cut.Find("a[data-map-attribution]");
        link.TextContent.ShouldBe("(c) OpenStreetMap contributors");
        link.GetAttribute("href").ShouldBe("https://www.openstreetmap.org/copyright");
        cut.Markup.ShouldContain("The map is loaded from OpenStreetMap, which sees your IP address.");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S2")]
    public void Render_TheRootCarriesTheDataTheScriptReads()
    {
        var cut = Render();

        var root = cut.Find("[data-location-picker]");
        root.GetAttribute("data-mode").ShouldBe("listing");
        root.GetAttribute("data-decimals").ShouldBe("5");
        root.GetAttribute("data-radius-unit").ShouldBe("metres");
        root.GetAttribute("data-latitude-input").ShouldBe("latitude");
        root.GetAttribute("data-longitude-input").ShouldBe("longitude");
        root.GetAttribute("data-radius-input").ShouldBe("radiusMetres");
        root.GetAttribute("data-area-input").ShouldBe("areaText");
        root.GetAttribute("data-map-enabled").ShouldBe("true");
        root.GetAttribute("data-tile-url").ShouldBe("https://tile.openstreetmap.org/{z}/{x}/{y}.png");
        root.GetAttribute("data-center-lat").ShouldBe("54.6872");
        root.GetAttribute("data-center-lon").ShouldBe("25.2797");
        root.GetAttribute("data-zoom").ShouldBe("12");
        root.GetAttribute("data-icon-path").ShouldBe("/lib/leaflet/images/");
        root.GetAttribute("data-search-url").ShouldBe("/places/search");
        root.GetAttribute("data-too-short-text").ShouldBe("Type at least 3 characters.");
        root.GetAttribute("data-no-results-text").ShouldBe("No places found. Click the map or try a different spelling.");
        root.GetAttribute("data-unavailable-text").ShouldBe("Address search is temporarily unavailable. Click the map instead.");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S2")]
    public void Render_ACustomTileTemplate_GoesToTheScript()
    {
        SetMap(enabled: true, tileUrlTemplate: "https://tiles.example.org/{z}/{x}/{y}.png");

        Render().Find("[data-location-picker]").GetAttribute("data-tile-url").ShouldBe("https://tiles.example.org/{z}/{x}/{y}.png");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S1")]
    public void Render_TheSearchBoxAndButton_WorkAsAFormPostWithoutUploadingPhotos()
    {
        var cut = Render(new ListingFormInput { PlaceQuery = "Gedimino pr 1" });

        cut.Find("label[for=placeQuery]").TextContent.ShouldBe("Search address or place");
        var box = cut.Find("input#placeQuery");
        box.GetAttribute("type").ShouldBe("search");
        box.GetAttribute("name").ShouldBe("Input.PlaceQuery");
        box.GetAttribute("value").ShouldBe("Gedimino pr 1");
        box.GetAttribute("maxlength").ShouldBe("100");
        box.GetAttribute("autocomplete").ShouldBe("off");
        cut.Find("#placeQuery-hint").TextContent.ShouldBe("Type a street or place, not personal details.");
        box.GetAttribute("aria-describedby").ShouldBe("placeQuery-hint");

        var button = cut.Find("button[data-place-search]");
        button.TextContent.ShouldBe("Search");
        button.GetAttribute("type").ShouldBe("submit");
        button.GetAttribute("name").ShouldBe("Input.PlaceAction");
        button.GetAttribute("value").ShouldBe("search");
        button.GetAttribute("formenctype").ShouldBe("application/x-www-form-urlencoded");
        button.HasAttribute("formnovalidate").ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S11")]
    public void Render_TheResultsListIsHiddenUntilTheScriptFillsIt()
    {
        Render().Find("ul[data-place-results]").HasAttribute("hidden").ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S1")]
    public void Render_AddressSearchSwitchedOff_HasNoSearchBoxAndNoSearchAddress()
    {
        SetGeocoding(enabled: false);

        var cut = Render();

        cut.FindAll("#placeQuery, [data-place-search], [data-place-results]").ShouldBeEmpty();
        cut.Find("[data-location-picker]").HasAttribute("data-search-url").ShouldBeFalse();
        cut.FindAll("#latitude, #longitude").Count.ShouldBe(2);
        cut.Find("[data-map]").ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S1")]
    public void Render_TheStatusRegionIsPolite_AndShowsTheMessageOfAFormSearch()
    {
        var cut = Render(message: "Too many searches. Wait a minute.");

        var status = cut.Find("#place-status");
        status.GetAttribute("role").ShouldBe("status");
        status.GetAttribute("aria-live").ShouldBe("polite");
        status.TextContent.ShouldBe("Too many searches. Wait a minute.");
        cut.Find("#location-status").GetAttribute("aria-live").ShouldBe("polite");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S10")]
    public void Render_SuggestionsOfAFormSearch_AreRadioButtons_AndThePageSaysPhotosMustBeChosenAgain()
    {
        PlaceSuggestion[] items = [new("Gedimino prospektas 1, Vilnius", "Gedimino prospektas", 54.68569, 25.28628)];

        var cut = Render(new ListingFormInput { PlaceQuery = "gedimino" }, suggestions: items);

        cut.FindAll("input[type=radio][name='Input.PlaceChoice']").Count.ShouldBe(1);
        cut.Markup.ShouldContain("Photos you chose before the search are not kept. Choose them again before you publish.");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S10")]
    public void Render_WithoutASearch_NoPhotosNoteIsShown()
    {
        Render().Markup.ShouldNotContain("not kept");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-2/S3")]
    public void Render_TheLocationButton_IsHiddenWithoutJavaScript_AndNothingAsksForThePositionOnLoad()
    {
        var cut = Render();

        var button = cut.Find("button[data-location-button]");
        button.GetAttribute("type").ShouldBe("button");
        button.HasAttribute("hidden").ShouldBeTrue();
        button.TextContent.ShouldBe("Use my current location");
        button.GetAttribute("data-decimals").ShouldBe("5");
        button.GetAttribute("data-latitude-input").ShouldBe("latitude");
        button.GetAttribute("data-longitude-input").ShouldBe("longitude");
        button.GetAttribute("data-status").ShouldBe("location-status");
        cut.Markup.ShouldNotContain("getCurrentPosition");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-2/S2")]
    [Trait("AC", "FEAT-008/US-2/S4")]
    public void Render_TheLocationButton_CarriesTheStoryTexts()
    {
        var button = Render().Find("button[data-location-button]");

        button.GetAttribute("data-wait-text").ShouldBe("Finding your location...");
        button.GetAttribute("data-done-text").ShouldBe("Location filled in. Check the pin and set the radius.");
        button.GetAttribute("data-approximate-text").ShouldBe("Location is approximate. Please check the pin.");
        button.GetAttribute("data-denied-text").ShouldBe("We could not get your location. Click the map or search an address.");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S6")]
    public void Render_AnInvalidPoint_ShowsTheMessagesNextToTheFields()
    {
        var errors = new ListingFormErrors(
            new Dictionary<string, string[]> { ["latitude"] = ["Choose a place on the map or enter valid coordinates"], ["longitude"] = ["Choose a place on the map or enter valid coordinates"] },
            []);

        var cut = Render(errors: errors);

        foreach (var field in new[] { "latitude", "longitude" })
        {
            var input = cut.Find($"#{field}");
            input.GetAttribute("aria-invalid").ShouldBe("true");
            input.GetAttribute("aria-describedby").ShouldBe($"{field}-error");
            cut.Find($"#{field}-error").TextContent.ShouldContain("Choose a place on the map or enter valid coordinates");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S7")]
    public void Render_ASearchTextError_IsLinkedToTheBox()
    {
        var errors = new ListingFormErrors(new Dictionary<string, string[]> { ["placeQuery"] = ["Type at least 3 characters."] }, []);

        var cut = Render(errors: errors);

        cut.Find("#placeQuery").GetAttribute("aria-invalid").ShouldBe("true");
        cut.Find("#placeQuery").GetAttribute("aria-describedby").ShouldBe("placeQuery-error placeQuery-hint");
        cut.Find("#placeQuery-error").TextContent.ShouldContain("Type at least 3 characters.");
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Security")]
    public void Render_HostileSearchTextAndMessage_AreEncoded_AndTheMarkupHasNoInlineStyleScriptOrHandler()
    {
        var hostile = "\"><script>alert(1)</script><img src=x onerror=alert(1)>";

        var cut = Render(new ListingFormInput { PlaceQuery = hostile }, message: hostile);

        cut.FindAll("script").ShouldBeEmpty();
        cut.Find("#placeQuery").GetAttribute("value").ShouldBe(hostile);
        cut.Find("#place-status").TextContent.ShouldBe(hostile);
        foreach (var element in cut.FindAll("*"))
        {
            element.Attributes.Select(a => a.Name).ShouldNotContain("style");
            element.Attributes.Select(a => a.Name).ShouldAllBe(name => !name.StartsWith("on", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Security")]
    public void Render_ThePickerLoadsNoScriptOrStyleOfItsOwn_AndNoThirdPartyHostButTheCopyrightLink()
    {
        var cut = Render();

        cut.FindAll("script, link, style, iframe, img").ShouldBeEmpty();
        cut.FindAll("[src], [href]").Select(e => e.GetAttribute("href") ?? e.GetAttribute("src")).ShouldBe(["https://www.openstreetmap.org/copyright"]);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S3")]
    public void Render_TheEditPage_ShowsTheSavedPoint()
    {
        var cut = Render(new ListingFormInput { Latitude = "54.687157", Longitude = "25.279652", RadiusMetres = "800" });

        cut.Find("#latitude").GetAttribute("value").ShouldBe("54.687157");
        cut.Find("#longitude").GetAttribute("value").ShouldBe("25.279652");
        cut.Find("#radiusMetres").GetAttribute("value").ShouldBe("800");
    }

    // ---- FEAT-039 T4: the place on the poster ----

    [Fact]
    [Trait("AC", "FEAT-039/US-4")]
    public void Render_TheMapStandsInTheLeftColumn_AndTheFieldsInTheRightOne_AndTheAreaNameIsThereOnce()
    {
        var cut = Render();

        cut.Find("fieldset[data-location-picker] > .lp-place > .lp-place-map [data-map]").ShouldNotBeNull();
        var fields = cut.Find("fieldset[data-location-picker] > .lp-place > .lp-place-fields");
        foreach (var id in new[] { "placeQuery", "areaText", "radiusMetres", "latitude", "longitude" })
        {
            fields.QuerySelector($"#{id}").ShouldNotBeNull(id);
        }

        cut.FindAll("#areaText").Count.ShouldBe(1);
        cut.FindAll("[name='Input.AreaText']").Count.ShouldBe(1);
        cut.Find("#areaText").GetAttribute("maxlength").ShouldBe("100");
        cut.Find("#areaText-hint").TextContent.ShouldBe("For example: Vilnius, Antakalnis. 3 to 100 characters.");
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-4")]
    public void Render_TheRadiusAsksHowFarItCouldBe_TheNumberIsTheOnlyPostedRadius_AndTheSliderIsHiddenWithoutAName()
    {
        var cut = Render();

        var label = cut.Find("label[for=radiusMetres]");
        label.FirstChild!.TextContent.ShouldBe("How far could it be?");
        label.QuerySelector(".visually-hidden")!.TextContent.ShouldBe(", in metres");
        var number = cut.Find("#radiusMetres");
        (number.GetAttribute("type"), number.GetAttribute("min"), number.GetAttribute("max"), number.GetAttribute("name")).ShouldBe(("number", "50", "10000", "Input.RadiusMetres"));
        cut.Find(".lp-unit").GetAttribute("aria-hidden").ShouldBe("true");
        cut.Find("#radius-hint").TextContent.ShouldBe("From 50 m to 10 000 m: how far from the point the pet may have been.");

        var slider = cut.Find("input[type=range][data-radius-range]");
        slider.HasAttribute("hidden").ShouldBeTrue("the script shows it; without the script only the number is there");
        slider.HasAttribute("name").ShouldBeFalse("never posted: two values for one radius could contradict each other");
        slider.HasAttribute("id").ShouldBeFalse();
        slider.GetAttribute("aria-label").ShouldBe("Radius, from 50 to 10 000 metres");
        cut.FindAll("[name='Input.RadiusMetres']").Count.ShouldBe(1);
        cut.FindAll("input[type=range]").Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-4")]
    public void Render_TheMapTipIsDecorationShownByTheScript()
    {
        var withMap = Render(new ListingFormInput { Type = ListingFormInput.TypeLost });

        var tip = withMap.Find("[data-map-tip]");
        tip.GetAttribute("aria-hidden").ShouldBe("true");
        tip.HasAttribute("hidden").ShouldBeTrue();
        tip.TextContent.ShouldBe("Click the map where it was last seen");
        Render(new ListingFormInput { Type = ListingFormInput.TypeFound }).Find("[data-map-tip]").TextContent.ShouldBe("Click the map where it was found");
        Render().Find("[data-map-tip]").TextContent.ShouldBe("Click the map to choose the place");
        withMap.Find(".lp-map-wrap").QuerySelector("[data-map]").ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-4")]
    public void Render_WithoutAMap_NoTipNoMapAndTheCoordinatesAreOpen()
    {
        SetMap(enabled: false);
        var noMap = Render();

        noMap.FindAll("[data-map], [data-map-tip], .lp-map-wrap").ShouldBeEmpty();
        noMap.Find("details[data-coords]").HasAttribute("open").ShouldBeTrue();
        noMap.Find("[data-map-fallback]").ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-4")]
    public void Render_WithoutTheAddressSearch_TheBoxIsGone_AndEverythingElseStays()
    {
        SetGeocoding(enabled: false);

        var cut = Render();

        cut.FindAll("#placeQuery, [data-place-search], [data-place-results]").ShouldBeEmpty();
        cut.Find("#areaText").ShouldNotBeNull();
        cut.Find("#radiusMetres").ShouldNotBeNull();
        cut.Find("[data-location-button]").ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-4")]
    public void Render_HostileAreaTextAndQueryAreEncoded()
    {
        var cut = Render(new ListingFormInput { AreaText = "\"><script>alert(1)</script>", PlaceQuery = "<img src=x onerror=alert(1)>" });

        cut.FindAll("script, img, [onerror]").ShouldBeEmpty();
        cut.Find("#areaText").GetAttribute("value").ShouldBe("\"><script>alert(1)</script>");
        cut.Find("#placeQuery").GetAttribute("value").ShouldBe("<img src=x onerror=alert(1)>");
    }
}
