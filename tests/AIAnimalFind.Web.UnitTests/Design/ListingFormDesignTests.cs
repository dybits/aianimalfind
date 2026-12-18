using System.Reflection;
using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Components.Account;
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

/// <summary>FEAT-014 slice 8: the listing form in the order a person thinks, with folded questions and a visible waiting state.</summary>
public sealed class ListingFormDesignTests : WebTestContext
{
    private static readonly string[] _pageOrder =
        ["type-lost", "photos", "species-dog", "occurredOn", "description", "breed", "collar", "chipNumber", "placeQuery", "latitude", "radiusMetres", "areaText", "whereNow-withfinder", "whereNowName"];

    private readonly Mock<IMainApiClient> _main = new();
    private readonly DefaultHttpContext _http = new() { User = VerifiedUser() };

    public ListingFormDesignTests()
    {
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        Services.AddSingleton(new ListingInputValidator(new FakeTimeProvider(new DateTimeOffset(2026, 10, 14, 12, 0, 0, TimeSpan.Zero))));
        Services.AddSingleton<TimeProvider>(new FakeTimeProvider(new DateTimeOffset(2026, 10, 14, 12, 0, 0, TimeSpan.Zero)));
    }

    private IRenderedComponent<NewListing> RenderNew(string uri = "/listings/new")
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(uri);
        return Render<NewListing>(p => p.AddCascadingValue(_http));
    }

    private IRenderedComponent<ListingFormFields> RenderFields(ListingFormInput input, ListingFormErrors? errors = null, bool editing = false) =>
        Render<ListingFormFields>(p => p.Add(f => f.Input, input).Add(f => f.Errors, errors ?? ListingFormErrors.None).Add(f => f.Editing, editing));

    private IRenderedComponent<TypeSwitch> RenderSwitch(ListingFormInput input, ListingFormErrors? errors = null, string? focus = null) =>
        Render<TypeSwitch>(p => p.Add(f => f.Input, input).Add(f => f.Errors, errors ?? ListingFormErrors.None).Add(f => f.FocusField, focus));

    private static ListingFormErrors ErrorOn(string field) => new(new Dictionary<string, string[]> { [field] = ["Something is wrong."] }, []);

    [Theory]
    [Trait("AC", "FEAT-039/US-1")]
    [InlineData("/listings/new?type=lost", "type-lost")]
    [InlineData("/listings/new?type=found", "type-found")]
    public void Type_FromTheLink_IsTheSwitchWithTheChoiceChecked_AndNothingIsFoldedAway(string uri, string checkedId)
    {
        var cut = RenderNew(uri);

        cut.FindAll("details.type-change").ShouldBeEmpty();
        cut.FindAll("select").Select(select => select.Id).ShouldNotContain("type");
        cut.FindAll("input[name='Input.Type']:checked").Select(radio => radio.Id).ShouldBe([checkedId]);
        var group = cut.Find("fieldset#type");
        group.GetAttribute("role").ShouldBe("radiogroup");
        group.QuerySelector("legend")!.ClassList.ShouldContain("visually-hidden");
    }

    [Theory]
    [Trait("AC", "FEAT-039/US-1")]
    [InlineData("/listings/new")]
    [InlineData("/listings/new?type=bird")]
    public void Type_WithoutAChoice_IsTheSwitchWithAVisibleQuestion_AndNothingChecked(string uri)
    {
        var cut = RenderNew(uri);

        cut.FindAll("input[name='Input.Type']:checked").ShouldBeEmpty();
        var legend = cut.Find("fieldset#type legend");
        legend.ClassList.ShouldContain("lp-switch-question");
        legend.TextContent.ShouldBe("Is the pet lost or found?");
        cut.Find("fieldset#type").ClassList.ShouldContain("lp-switch-open");
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-1")]
    public void Type_WithAnError_ShowsTheQuestionAndPutsTheErrorAndTheFocusOnTheGroup()
    {
        var cut = RenderSwitch(new ListingFormInput { Type = ListingFormInput.TypeLost }, ErrorOn("type"), focus: "type");

        cut.Find("legend").ClassList.ShouldContain("lp-switch-question");
        var group = cut.Find("fieldset#type");
        group.GetAttribute("aria-invalid").ShouldBe("true");
        group.GetAttribute("aria-describedby").ShouldBe("type-error");
        cut.Find("#type-error").TextContent.ShouldContain("Something is wrong.");
        cut.Find("#type-lost").HasAttribute("autofocus").ShouldBeTrue();
        cut.Find("#type-found").HasAttribute("autofocus").ShouldBeFalse();
        cut.FindAll("input[type=radio]").Any(radio => radio.HasAttribute("aria-invalid")).ShouldBeFalse("a radio may not carry aria-invalid");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S8")]
    public void MoreDetails_AreClosedWhenEmpty_AndHoldTheFiveOptionalFields()
    {
        var cut = RenderFields(new ListingFormInput());

        var details = cut.Find("details.more-details");
        details.HasAttribute("open").ShouldBeFalse();
        details.QuerySelector("summary")!.TextContent.ShouldBe("More details that help people recognise them (optional)");
        details.QuerySelectorAll("#breed, #colour, #size, #collar, #chipNumber").Length.ShouldBe(5);
        cut.Find("#description").Closest("details").ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-3")]
    public void Description_HasTheCounterAndTheCutMessage_HiddenInTheServerMarkup()
    {
        var cut = RenderFields(new ListingFormInput { Description = "abc" });

        var field = cut.Find("#description");
        field.GetAttribute("maxlength").ShouldBe("2000");
        field.GetAttribute("data-char-count").ShouldBe("description-count");
        field.GetAttribute("data-char-cut").ShouldBe("description-cut");
        field.GetAttribute("data-cut-text").ShouldBe(UiText.DescriptionCutNotice);
        var counter = cut.Find("#description-count");
        counter.HasAttribute("hidden").ShouldBeTrue();
        counter.TextContent.ShouldBe("3 / 2000");
        counter.HasAttribute("aria-live").ShouldBeFalse();
        counter.HasAttribute("role").ShouldBeFalse();
        var status = cut.Find("#description-cut");
        status.GetAttribute("role").ShouldBe("status");
        status.TextContent.ShouldBeEmpty();
        status.HasAttribute("hidden").ShouldBeFalse();
        cut.Markup.ShouldNotContain("style=");
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-3")]
    public void FormsScript_CountsWithTextLength_AndAnnouncesACutPasteOrDropInTheStatusLine()
    {
        var script = File.ReadAllText(Path.Combine(SourceTree.WebProject, "wwwroot", "js", "forms.js"));

        script.ShouldContain("textarea[data-char-count]");
        script.ShouldContain("field.textLength");
        script.ShouldContain("addEventListener('paste'");
        script.ShouldContain("addEventListener('drop'");
        script.ShouldContain("output.hidden = false;");
        script.ShouldNotContain(".value");
        script.ShouldNotContain("aria-live");
    }

    [Theory]
    [Trait("AC", "FEAT-014/S8")]
    [InlineData("breed")]
    [InlineData("colour")]
    [InlineData("size")]
    [InlineData("collar")]
    [InlineData("chipNumber")]
    public void MoreDetails_AreOpenWhenAFieldHasAValue(string field)
    {
        var input = new ListingFormInput();
        switch (field)
        {
            case "breed": input.Breed = "Mixed"; break;
            case "colour": input.Colour = "Grey"; break;
            case "size": input.Size = "Small"; break;
            case "collar": input.Collar = "Yes"; break;
            default: input.ChipNumber = "985112345678901"; break;
        }

        RenderFields(input).Find("details.more-details").HasAttribute("open").ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-014/S8")]
    [InlineData("breed")]
    [InlineData("colour")]
    [InlineData("size")]
    [InlineData("collar")]
    [InlineData("chipNumber")]
    public void MoreDetails_AreOpenWhenAFieldHasAnError_SoAFocusedErrorIsNeverHidden(string field)
    {
        var cut = RenderFields(new ListingFormInput(), ErrorOn(field));

        cut.Find("details.more-details").HasAttribute("open").ShouldBeTrue();
        cut.Find($"#{field}").GetAttribute("aria-invalid").ShouldBe("true");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S8")]
    public void MoreDetails_TheDefaultCollarAloneDoesNotOpenThem()
    {
        RenderFields(new ListingFormInput { Collar = ListingFormInput.DefaultCollar }).Find("details.more-details").HasAttribute("open").ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-014/S8")]
    public void Form_FollowsTheOrderOfThePage_PhotosFirstAndTheHiddenSubmitBeforeThem()
    {
        var cut = RenderNew("/listings/new?type=found");

        var all = cut.FindAll("button, input, select, textarea").ToList();
        var positions = _pageOrder
            .Select(id => all.FindIndex(e => e.Id == id))
            .ToArray();

        positions.ShouldAllBe(p => p >= 0);
        positions.ShouldBe(positions.Order().ToArray());
        all[0].ClassList.ShouldContain("visually-hidden");
        all[0].TextContent.ShouldBe("Publish listing");
        cut.FindAll("form h2.visually-hidden").Select(h => h.TextContent).ShouldBe(["Photos", "The pet"]);
        cut.Find("fieldset[data-location-picker] > legend.lp-legend").TextContent.ShouldBe(UiText.PlaceFound);
        cut.Find("[data-found-only]").ParentElement!.LocalName.ShouldBe("form");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S8")]
    public void Location_CoordinatesAreInAnOpenDisclosureWithoutIcons_AndTheRadiusStaysVisible()
    {
        var cut = RenderFields(new ListingFormInput());

        var coords = cut.Find("details.coords[data-coords]");
        coords.HasAttribute("open").ShouldBeTrue();
        coords.QuerySelector("summary")!.TextContent.ShouldBe("Enter coordinates instead");
        coords.QuerySelectorAll("#latitude, #longitude").Length.ShouldBe(2);
        coords.QuerySelector("#radiusMetres").ShouldBeNull();
        cut.Find("#radiusMetres").Closest("details").ShouldBeNull();
        cut.Find("fieldset[data-location-picker]").QuerySelectorAll("svg").Length.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S8")]
    public void Photos_StatusLineIsSeenByEveryone_AndTheReselectNoticeIsAWarning()
    {
        var cut = Render<PhotoPicker>(p => p.Add(x => x.Errors, ListingFormErrors.None with { ReselectPhotos = true }));

        var status = cut.Find("[data-photos-messages]");
        status.ClassList.ShouldContain("hint");
        status.ClassList.ShouldContain("photo-status");
        status.ClassList.ShouldNotContain("visually-hidden");
        status.GetAttribute("role").ShouldBe("status");
        status.GetAttribute("aria-live").ShouldBe("polite");
        cut.Find("p.notice").ClassList.ShouldContain("notice-warn");
    }

    [Fact]
    [Trait("AC", "FEAT-014/S8")]
    public void Publishing_OnlyTheUploadFormHasAWaitLabel_AndAStatusLineBesideIt()
    {
        var cut = RenderNew();

        var button = cut.Find("button[data-wait-label]");
        button.GetAttribute("data-wait-label").ShouldBe("Publishing, please wait...");
        button.TextContent.ShouldBe("Publish listing");
        button.NextElementSibling!.GetAttribute("data-submit-status").ShouldNotBeNull();
        button.NextElementSibling.GetAttribute("role").ShouldBe("status");
        button.NextElementSibling.ClassList.ShouldContain("visually-hidden");
        cut.FindAll("button[data-wait-text]").Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S8")]
    public void Publishing_OtherFormsHaveNoWaitLabel()
    {
        var cut = Render<SubmitButton>(p => p.Add(b => b.Label, "Sign in"));

        cut.Find("button").HasAttribute("data-wait-label").ShouldBeFalse();
        cut.FindAll("[data-submit-status]").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-014/S8")]
    public void FieldOrder_FollowsThePage_AndEditUsesTheSame()
    {
        string[] expected =
        [
            "type", "photos", "species", "occurredOn", "description", "breed", "colour", "size", "collar", "chipNumber",
            "placeQuery", "areaText", "radiusMetres", "latitude", "longitude", "sightingOnly", "whereNow", "whereNowName",
        ];

        NewListing.FieldOrder.ShouldBe(expected);
        typeof(EditListing).GetField("_fieldOrder", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null).ShouldBe(expected);
    }

    [Fact]
    [Trait("AC", "FEAT-014/S8")]
    public void FormsScript_SwapsTheLabelWithCreateElementOnly_AndRestoresItOnTheBackButton()
    {
        var code = File.ReadAllText(Path.Combine(SourceTree.WebProject, "wwwroot", "js", "forms.js"));

        code.ShouldContain("button[data-wait-label]");
        code.ShouldContain("document.createElement('span')");
        code.ShouldContain("spinner.className = 'spinner'");
        code.ShouldContain("event.submitter?.name !== 'Input.PlaceAction'");
        code.ShouldContain("restoreWaiting(form);");
        code.ShouldContain("[data-submit-status]");
        code.ShouldNotContain("innerHTML");
        code.ShouldNotContain("data-wait-text=");
    }
}
