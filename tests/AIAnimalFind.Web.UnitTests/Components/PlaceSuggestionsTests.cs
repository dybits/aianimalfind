using AIAnimalFind.Web.Components.Listings;
using AIAnimalFind.Web.Places;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Bunit;

namespace AIAnimalFind.Web.UnitTests.Components;

public sealed class PlaceSuggestionsTests : WebTestContext
{
    private static readonly PlaceSuggestion[] _items =
    [
        new("Gedimino prospektas 1, Senamiestis, Vilnius", "Gedimino prospektas", 54.68569, 25.28628),
        new("Pylimo gatve, Vilnius", string.Empty, 54.6789, -25.1),
    ];

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S10")]
    public void Render_FormMode_ShowsRadioButtonsWithTheValueLatitudeLongitudeShortName()
    {
        var cut = Render<PlaceSuggestions>(p => p.Add(x => x.Items, _items));

        var radios = cut.FindAll("input[type=radio]");
        radios.Count.ShouldBe(2);
        radios.ShouldAllBe(r => r.GetAttribute("name") == "Input.PlaceChoice");
        radios[0].GetAttribute("value").ShouldBe("54.68569;25.28628;Gedimino prospektas");
        radios[1].GetAttribute("value").ShouldBe("54.6789;-25.1;");
        radios[0].HasAttribute("checked").ShouldBeTrue("the first place is chosen so the button works at once");
        radios[1].HasAttribute("checked").ShouldBeFalse();
        cut.FindAll("label.suggestion-choice span").Select(s => s.TextContent).ShouldBe(["Gedimino prospektas 1, Senamiestis, Vilnius", "Pylimo gatve, Vilnius"]);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S10")]
    public void Render_FormMode_TheUseButtonPostsWithoutUploadingPhotos_AndTheAttributionIsShown()
    {
        var cut = Render<PlaceSuggestions>(p => p.Add(x => x.Items, _items));

        var button = cut.Find("button");
        button.TextContent.ShouldBe("Use this place");
        button.GetAttribute("type").ShouldBe("submit");
        button.GetAttribute("name").ShouldBe("Input.PlaceAction");
        button.GetAttribute("value").ShouldBe("use");
        button.GetAttribute("formenctype").ShouldBe("application/x-www-form-urlencoded");
        button.HasAttribute("formnovalidate").ShouldBeTrue();
        cut.Markup.ShouldContain("Search by OpenStreetMap Nominatim, (c) OpenStreetMap contributors");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-1/S4")]
    public void Render_NoItems_RendersNothing()
    {
        Render<PlaceSuggestions>(p => p.Add(x => x.Items, [])).Markup.Trim().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-008/NFR-Security")]
    public void Render_HostileGeocoderText_IsEncodedInTheLabelAndInTheValue()
    {
        PlaceSuggestion[] hostile = [new("<script>alert(1)</script>\"><img src=x onerror=alert(1)>", "\"><b>x</b>", 54.1, 25.1)];

        var cut = Render<PlaceSuggestions>(p => p.Add(x => x.Items, hostile));

        cut.FindAll("script, img, b").ShouldBeEmpty();
        cut.Find("label span").TextContent.ShouldBe(hostile[0].Label);
        cut.Find("input[type=radio]").GetAttribute("value").ShouldBe("54.1;25.1;\"><b>x</b>");
        foreach (var element in cut.FindAll("*"))
        {
            element.Attributes.Select(a => a.Name).ShouldAllBe(name => !name.StartsWith("on", StringComparison.OrdinalIgnoreCase) && name != "style");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-3/S6")]
    public void Render_LinkMode_ShowsOneLinkPerPlace_WithTheAddressFromTheCallback()
    {
        var cut = Render<PlaceSuggestions>(p => p
            .Add(x => x.Items, _items)
            .Add(x => x.AsLinks, true)
            .Add(x => x.LinkFor, item => FormattableString.Invariant($"/listings?lat={item.Latitude:0.000}&lon={item.Longitude:0.000}")));

        cut.FindAll("input, button").ShouldBeEmpty();
        cut.FindAll("a.suggestion").Select(a => a.GetAttribute("href")).ShouldBe(["/listings?lat=54.686&lon=25.286", "/listings?lat=54.679&lon=-25.100"]);
        cut.FindAll("a.suggestion").Select(a => a.TextContent).ShouldBe(["Gedimino prospektas 1, Senamiestis, Vilnius", "Pylimo gatve, Vilnius"]);
    }
}
