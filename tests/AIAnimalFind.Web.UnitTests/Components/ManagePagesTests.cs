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

/// <summary>Edit, close, delete and reopen pages, and the author actions of the detail page (US-3).</summary>
public sealed class ManagePagesTests : WebTestContext
{
    private static readonly Guid _listingId = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");
    private static readonly Guid _photoA = Guid.Parse("a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47");
    private static readonly Guid _photoB = Guid.Parse("b4e0f2d5-8c63-4a19-9f74-2d1e6b0c3f58");

    private readonly Mock<IMainApiClient> _main = new();
    private readonly Mock<IAuthenticationService> _authentication = new();
    private readonly DefaultHttpContext _http = new();

    public ManagePagesTests()
    {
        MainClientDefaults.NoMatches(_main);
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 10, 14, 12, 0, 0, TimeSpan.Zero));
        Services.AddSingleton(_main.Object);
        Services.AddSingleton<RedirectManager>();
        Services.AddSingleton<MainResultNavigation>();
        _main.Setup(m => m.GetContactEligibilityAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ContactEligibilityWire>.Success(new ContactEligibilityWire { State = "Available" }));
        Services.AddSingleton(new ListingInputValidator(time));
        Services.AddSingleton<TimeProvider>(time);
        _http.RequestServices = new ServiceCollection().AddSingleton(_authentication.Object).BuildServiceProvider();
        _http.Request.ContentType = "multipart/form-data; boundary=test";
        _http.Request.Form = new FormCollection([]);
    }

    private static MainFailure Failure(int status, string? code = null, Dictionary<string, string[]>? errors = null, TimeSpan? retryAfter = null) =>
        new(status, code, errors ?? [], retryAfter, null, null);

    private static ListingDetailsWire Author(string status = "Active", string type = "Found", bool author = true) => new()
    {
        Id = _listingId,
        Title = "Found cat - Antakalnis",
        Type = type,
        Species = "Cat",
        Status = status,
        AreaText = "Vilnius, Antakalnis",
        ApproximateLocation = new ApproximateLocationWire(54.7233, 25.3327, 500),
        OccurredOn = new DateOnly(2026, 10, 14),
        Description = "Friendly cat",
        Breed = "Domestic",
        Colour = "Grey",
        Size = "Small",
        Collar = "Yes",
        HasChip = true,
        ChipNumber = author ? "985112345678901" : null,
        Photos = [new PhotoWire(_photoA, 0), new PhotoWire(_photoB, 1)],
        WhereNow = type == "Found" ? new WhereNowWire("WithFinder", null) : null,
        Viewer = new ViewerWire(author, false),
        ExactLocation = author ? new ExactLocationWire(54.723412, 25.332198, 600) : null,
        Version = author ? "AAAAAAAAB9E=" : null,
        CloseReason = status == "Closed" ? "Reunited" : null,
        Removal = status == "Removed" ? new RemovalWire("Spam", null) : null,
    };

    private void ListingReturns(ListingDetailsWire listing) =>
        _main.Setup(m => m.GetListingAsync(_listingId, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingDetailsWire>.Success(listing));

    private void ListingFails(MainFailure failure) =>
        _main.Setup(m => m.GetListingAsync(_listingId, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingDetailsWire>.Failed(failure));

    private string Uri => Services.GetRequiredService<NavigationManager>().Uri;

    private static ListingFormInput InputOf(IRenderedComponent<EditListing> cut) =>
        typeof(EditListing).GetProperty("Input", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cut.Instance).ShouldBeOfType<ListingFormInput>();

    private IRenderedComponent<EditListing> RenderEdit(HttpContext? http = null)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/listings/{_listingId:D}/edit");
        return Render<EditListing>(p => p.Add(c => c.Id, _listingId).AddCascadingValue(http ?? _http));
    }

    // ---- edit page ----

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public void Edit_Render_PrefillsTheFormFromTheAuthorViewWithTheVersionInAHiddenField()
    {
        ListingReturns(Author());

        var cut = RenderEdit();

        cut.Find("h1 .visually-hidden").TextContent.ShouldBe("Edit listing");
        cut.Find("input[name='Input.Version']").GetAttribute("value").ShouldBe("AAAAAAAAB9E=");
        cut.Find("input[name='Input.Version']").GetAttribute("type").ShouldBe("hidden");
        cut.Find("#areaText").GetAttribute("value").ShouldBe("Vilnius, Antakalnis");
        cut.Find("#latitude").GetAttribute("value").ShouldBe("54.723412");
        cut.Find("#longitude").GetAttribute("value").ShouldBe("25.332198");
        cut.Find("#radiusMetres").GetAttribute("value").ShouldBe("600");
        cut.Find("#occurredOn").GetAttribute("value").ShouldBe("2026-10-14");
        cut.Find("#description").TextContent.ShouldBe("Friendly cat");
        cut.Find("#chipNumber").GetAttribute("value").ShouldBe("985112345678901");
        cut.Find("form").GetAttribute("enctype").ShouldBe("multipart/form-data");
        cut.Find("button[type=submit]:not([name])").TextContent.ShouldBe("Save changes");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public void Edit_TypeAndSpecies_AreTextNotFields()
    {
        ListingReturns(Author());

        var cut = RenderEdit();

        cut.FindAll("#type").ShouldBeEmpty();
        cut.FindAll("#species").ShouldBeEmpty();
        cut.Find("#kind-fixed").TextContent.ShouldContain("cannot be changed");
        cut.Markup.ShouldNotContain("Input.Type");
        cut.Markup.ShouldNotContain("Input.Species");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public void Edit_ShowsTheCurrentPhotosWithARemoveCheckboxEach()
    {
        ListingReturns(Author());

        var cut = RenderEdit();

        var boxes = cut.FindAll("input[name='removePhotoIds']");
        boxes.Select(box => box.GetAttribute("value")).ShouldBe([_photoA.ToString("D"), _photoB.ToString("D")]);
        cut.FindAll(".photo-previews img").Select(img => img.GetAttribute("src")).ShouldContain($"/listing-photos/{_listingId:D}/{_photoA:D}/thumb");
        cut.Markup.ShouldContain("Remove photo 1");
        cut.Find("input[type=file]").HasAttribute("multiple").ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-3/S3")]
    [Trait("AC", "FEAT-005/US-3/S6")]
    [InlineData("Closed", "This listing is closed")]
    [InlineData("Removed", "This listing was removed by a moderator")]
    public void Edit_ClosedOrRemovedListing_ShowsTheMessageAndNoForm(string status, string message)
    {
        ListingReturns(Author(status));

        var cut = RenderEdit();

        cut.Find(".notice").TextContent.ShouldBe(message);
        cut.FindAll("form").ShouldBeEmpty();
        cut.FindAll("button[type=submit]").ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-039/US-5")]
    [InlineData("Active", "Found", "found")]
    [InlineData("Active", "Lost", "lost")]
    [InlineData("Closed", "Found", "found")]
    [InlineData("Removed", "Lost", "lost")]
    public void Edit_EveryStateOfTheListing_StandsOnThePosterOfItsType_WithOneH1(string status, string type, string kind)
    {
        ListingReturns(Author(status, type));

        var cut = RenderEdit();

        cut.FindAll("h1").Count.ShouldBe(1);
        cut.Find("h1 .lp-word").TextContent.ShouldBe("Edit listing");
        cut.Find("div.lp-paper").GetAttribute("data-kind").ShouldBe(kind);
        (cut.FindAll("div.lp-paper form").Count == 1).ShouldBe(status == "Active");
        cut.FindAll("div.lp-paper .notice").Count.ShouldBeGreaterThanOrEqualTo(status == "Active" ? 0 : 1);
        _http.Response.StatusCode.ShouldBe(200);
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-5")]
    public void Edit_MainOutage_StandsOnTheNeutralPoster_With503()
    {
        ListingFails(Failure(503, "database-unavailable"));

        var cut = RenderEdit();

        cut.Find("div.lp-paper").GetAttribute("data-kind").ShouldBe("none");
        cut.Find("div.lp-paper .notice").TextContent.ShouldBe(UiText.ListingsUnavailable);
        _http.Response.StatusCode.ShouldBe(503);
    }

    [Fact]
    [Trait("AC", "FEAT-039/US-5")]
    public void Edit_NotMineAndUnknown_HaveNoPoster_AndTheSameMarkup()
    {
        ListingReturns(Author(author: false));
        var notMine = RenderEdit().Markup;

        ListingFails(Failure(404));
        var unknown = RenderEdit().Markup;

        notMine.ShouldBe(unknown);
        notMine.ShouldNotContain("lp-paper");
        notMine.ShouldContain("lost-stage");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S5")]
    public void Edit_ListingOfSomeoneElse_LooksLikeAnUnknownListing()
    {
        ListingReturns(Author(author: false));

        var cut = RenderEdit();

        cut.Find("h1").TextContent.ShouldBe(UiText.PageNotFound);
        cut.FindAll("form").ShouldBeEmpty();
        _http.Response.StatusCode.ShouldBe(404);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-3/S5")]
    [InlineData(404)]
    [InlineData(410)]
    public void Edit_UnknownListing_Is404(int status)
    {
        ListingFails(Failure(status));

        RenderEdit().Find("h1").TextContent.ShouldBe(UiText.PageNotFound);
        _http.Response.StatusCode.ShouldBe(404);
    }

    [Fact]
    public void Edit_MainOutage_Is503WithACalmText()
    {
        ListingFails(Failure(503, "database-unavailable"));

        RenderEdit().Find(".notice").TextContent.ShouldBe(UiText.ListingsUnavailable);
        _http.Response.StatusCode.ShouldBe(503);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S5")]
    public void Edit_RefusedToken_EndsTheSessionAndComesBackToTheEditPage()
    {
        ListingFails(Failure(401));

        RenderEdit();

        Uri.ShouldContain($"/login?returnUrl={System.Uri.EscapeDataString($"/listings/{_listingId:D}/edit")}&reason=session-ended");
    }

    private static void Change(IRenderedComponent<EditListing> cut, Action<ListingFormInput> change) => change(InputOf(cut));

    [Theory]
    [Trait("AC", "FEAT-017/US-3/S1")]
    [Trait("AC", "FEAT-017/US-3/S2")]
    [InlineData(true, "/possible-match")]
    [InlineData(false, "")]
    public async Task EditListing_ChipMatchFound_DecidesTheRedirect(bool found, string suffix)
    {
        ListingReturns(Author());
        _main.Setup(m => m.EditListingAsync(It.IsAny<EditListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingDetailsWire>.Success(new ListingDetailsWire { Id = _listingId, Title = "t", Type = "Found", Species = "Cat", Status = "Active", ChipMatchFound = found }));
        var cut = RenderEdit();

        await cut.Find("form").SubmitAsync();

        Uri.ShouldEndWith($"/listings/{_listingId:D}{suffix}");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public async Task Edit_Submit_SendsTheVersionTheRemovedPhotosAndTheEditFieldsThenGoesToTheListing()
    {
        ListingReturns(Author());
        EditListingRequest? sent = null;
        _main.Setup(m => m.EditListingAsync(It.IsAny<EditListingRequest>(), It.IsAny<CancellationToken>()))
            .Callback<EditListingRequest, CancellationToken>((r, _) => sent = r)
            .ReturnsAsync(MainResult<ListingDetailsWire>.Success(Author()));
        _http.Request.Form = new FormCollection(new Dictionary<string, Microsoft.Extensions.Primitives.StringValues> { ["removePhotoIds"] = _photoA.ToString("D") });
        var cut = RenderEdit();
        Change(cut, input => input.Description = "New text");

        await cut.Find("form").SubmitAsync();

        Uri.ShouldEndWith($"/listings/{_listingId:D}");
        var request = sent.ShouldNotBeNull();
        request.ListingId.ShouldBe(_listingId);
        request.RemovePhotoIds.ShouldBe([_photoA]);
        request.Fields["version"].ShouldBe("AAAAAAAAB9E=");
        request.Fields["description"].ShouldBe("New text");
        request.Fields.Keys.ShouldNotContain("type");
        request.Fields.Keys.ShouldNotContain("species");
        request.Photos.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S7")]
    public async Task Edit_RemovingEveryPhotoOfAFoundListing_IsRefusedBeforeMainIsCalled()
    {
        ListingReturns(Author());
        _http.Request.Form = new FormCollection(new Dictionary<string, Microsoft.Extensions.Primitives.StringValues>
        {
            ["removePhotoIds"] = new[] { _photoA.ToString("D"), _photoB.ToString("D") },
        });
        var cut = RenderEdit();

        await cut.Find("form").SubmitAsync();

        cut.Find("#photos-error").TextContent.ShouldContain("A found listing needs at least 1 photo");
        cut.Find("#listing-errors").TextContent.ShouldContain(UiText.CorrectMarkedFields);
        _main.Verify(m => m.EditListingAsync(It.IsAny<EditListingRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        cut.FindAll("input[name='removePhotoIds'][checked]").Count.ShouldBe(2);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-3/S8")]
    [Trait("AC", "FEAT-005/US-3/S3")]
    [InlineData("listing-modified", "This listing was changed elsewhere. Reload and try again.")]
    [InlineData("listing-not-editable", "This listing is closed")]
    public async Task Edit_Main409_ShowsWebsTextAndKeepsWhatWasTyped(string code, string text)
    {
        ListingReturns(Author());
        _main.Setup(m => m.EditListingAsync(It.IsAny<EditListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingDetailsWire>.Failed(Failure(409, code)));
        var cut = RenderEdit();
        Change(cut, input => input.Description = "My new text");

        await cut.Find("form").SubmitAsync();

        cut.Find("#listing-errors").TextContent.ShouldContain(text);
        cut.Find("#description").TextContent.ShouldBe("My new text");
        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<AuthenticationProperties>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S7")]
    public async Task Edit_MainFieldError_IsShownOnTheField()
    {
        ListingReturns(Author());
        _main.Setup(m => m.EditListingAsync(It.IsAny<EditListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingDetailsWire>.Failed(Failure(400, errors: new() { ["photos"] = ["photos.found-needs-one"] })));
        var cut = RenderEdit();

        await cut.Find("form").SubmitAsync();

        cut.Find("#photos-error").TextContent.ShouldContain("A found listing needs at least 1 photo");
    }

    [Fact]
    public async Task Edit_Main404OnSave_BecomesTheNotFoundPage()
    {
        ListingReturns(Author());
        _main.Setup(m => m.EditListingAsync(It.IsAny<EditListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingDetailsWire>.Failed(Failure(404)));
        var cut = RenderEdit();

        await cut.Find("form").SubmitAsync();

        cut.Find("h1").TextContent.ShouldBe(UiText.PageNotFound);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S5")]
    public async Task Edit_RefusedTokenOnSave_EndsTheSession()
    {
        ListingReturns(Author());
        _main.Setup(m => m.EditListingAsync(It.IsAny<EditListingRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingDetailsWire>.Failed(Failure(401)));
        var cut = RenderEdit();

        await cut.Find("form").SubmitAsync();

        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), SessionCookie.Scheme, It.IsAny<AuthenticationProperties>()), Times.Once);
        Uri.ShouldContain("reason=session-ended");
    }

    // ---- close page ----

    private IRenderedComponent<CloseListing> RenderClose()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/listings/{_listingId:D}/close");
        return Render<CloseListing>(p => p.Add(c => c.Id, _listingId).AddCascadingValue(_http));
    }

    private static CloseListingInput CloseInputOf(IRenderedComponent<CloseListing> cut) =>
        typeof(CloseListing).GetProperty("Input", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(cut.Instance).ShouldBeOfType<CloseListingInput>();

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S2")]
    public void Close_Render_OffersTheFourReasons()
    {
        ListingReturns(Author());

        var cut = RenderClose();

        cut.Find("h1").TextContent.ShouldBe("Close listing");
        cut.FindAll("input[type=radio][name='Input.Reason']").Select(radio => radio.GetAttribute("value")).ShouldBe(["Reunited", "FoundElsewhere", "NoLongerSearching", "Other"]);
        cut.Markup.ShouldContain("Reunited with my pet");
        cut.Find("button[type=submit]").TextContent.ShouldBe("Close listing");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S2")]
    public async Task Close_Submit_ClosesAndGoesToMyListings()
    {
        ListingReturns(Author());
        _main.Setup(m => m.CloseListingAsync(_listingId, "Reunited", It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingDetailsWire>.Success(Author("Closed")));
        var cut = RenderClose();
        CloseInputOf(cut).Reason = "Reunited";

        await cut.Find("form").SubmitAsync();

        Uri.ShouldEndWith("/my/listings");
        _main.Verify(m => m.CloseListingAsync(_listingId, "Reunited", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Because")]
    public async Task Close_WithoutAValidReason_AsksForOneAndCallsNothing(string? reason)
    {
        ListingReturns(Author());
        var cut = RenderClose();
        CloseInputOf(cut).Reason = reason;

        await cut.Find("form").SubmitAsync();

        cut.Find("#close-errors").TextContent.ShouldContain(UiText.CloseReasonRequired);
        _main.Verify(m => m.CloseListingAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void Close_AlreadyClosed_SaysSoAndHasNoForm()
    {
        ListingReturns(Author("Closed"));

        var cut = RenderClose();

        cut.Find(".notice").TextContent.ShouldBe(UiText.OnlyActiveCanBeClosed);
        cut.FindAll("form").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S5")]
    public void Close_ListingOfSomeoneElseOrUnknown_IsNotFound()
    {
        ListingReturns(Author(author: false));
        RenderClose().Find("h1").TextContent.ShouldBe(UiText.PageNotFound);

        ListingFails(Failure(404));
        RenderClose().Find("h1").TextContent.ShouldBe(UiText.PageNotFound);

        ListingFails(Failure(503));
        RenderClose().Find(".notice").TextContent.ShouldBe(UiText.ManageUnavailable);
    }

    [Theory]
    [InlineData(409, "listing-not-active", "Only an active listing can be closed.")]
    [InlineData(503, "database-unavailable", "This is temporarily unavailable. Please try again in a moment.")]
    public async Task Close_RefusedByMain_ShowsWebsTextAndNoSessionEnd(int status, string code, string text)
    {
        ListingReturns(Author());
        _main.Setup(m => m.CloseListingAsync(_listingId, It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingDetailsWire>.Failed(Failure(status, code)));
        var cut = RenderClose();
        CloseInputOf(cut).Reason = "Other";

        await cut.Find("form").SubmitAsync();

        cut.Find("#close-errors").TextContent.ShouldContain(text);
        _authentication.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<AuthenticationProperties>()), Times.Never);
    }

    [Fact]
    public async Task Close_Main401And404OnSave()
    {
        ListingReturns(Author());
        _main.SetupSequence(m => m.CloseListingAsync(_listingId, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ListingDetailsWire>.Failed(Failure(404)))
            .ReturnsAsync(MainResult<ListingDetailsWire>.Failed(Failure(401)));
        var notFound = RenderClose();
        CloseInputOf(notFound).Reason = "Other";
        await notFound.Find("form").SubmitAsync();
        notFound.Find("h1").TextContent.ShouldBe(UiText.PageNotFound);

        var ended = RenderClose();
        CloseInputOf(ended).Reason = "Other";
        await ended.Find("form").SubmitAsync();
        Uri.ShouldContain("reason=session-ended");
    }

    // ---- delete page ----

    private IRenderedComponent<DeleteListing> RenderDelete()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/listings/{_listingId:D}/delete");
        return Render<DeleteListing>(p => p.Add(c => c.Id, _listingId).AddCascadingValue(_http));
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-4/S2")]
    public void DeleteWarning_SaysItIsFinal_AndWhatStays()
    {
        UiText.DeleteWarning.ShouldBe("This cannot be undone. Your listing and photos are deleted; reports keep only ids and a reason code, and moderators' own records of their actions stay.");
        UiText.DeleteWarning.ShouldNotContain("stay hidden");
        UiText.DeleteWarning.ShouldNotContain("until you delete your account");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-4/S2")]
    public void NoUiText_StillSaysADeletedListingStaysHidden()
    {
        typeof(UiText).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .ShouldNotContain(text => text.Contains("stay hidden until you delete your account", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    [Trait("AC", "FEAT-015/Q-A")]
    public void ExactPointTexts_DoNotClaimOnlyTheOwnerSeesIt()
    {
        UiText.PickerHint.ShouldBe("Click the map, search for an address or place, or enter the coordinates. The exact point is not shown publicly.");
        UiText.AuthSideLocation.ShouldBe("The exact point of a listing is not shown publicly.");
        UiText.AuthSideTitle.ShouldBe("Your contact details stay off listings.");
        UiText.AuthSideEmail.ShouldBe("Your e-mail goes to another user only if both people agree.");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S5")]
    public void Delete_Render_IsAConfirmationWithTheWarning()
    {
        ListingReturns(Author());

        var cut = RenderDelete();

        cut.Find("h1").TextContent.ShouldBe("Delete listing");
        cut.Markup.ShouldContain(UiText.DeleteWarning);
        cut.Find("button[type=submit]").TextContent.ShouldBe("Delete listing");
        cut.Find("a[href$='/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10']").TextContent.ShouldBe("Cancel");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S5")]
    public async Task Delete_Submit_DeletesAndGoesToMyListings()
    {
        ListingReturns(Author());
        _main.Setup(m => m.DeleteListingAsync(_listingId, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<bool>.Success(true));
        var cut = RenderDelete();

        await cut.Find("form").SubmitAsync();

        Uri.ShouldEndWith("/my/listings");
        _main.Verify(m => m.DeleteListingAsync(_listingId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void Delete_ListingOfSomeoneElseUnknownOrOutage()
    {
        ListingReturns(Author(author: false));
        RenderDelete().Find("h1").TextContent.ShouldBe(UiText.PageNotFound);

        ListingFails(Failure(404));
        RenderDelete().Find("h1").TextContent.ShouldBe(UiText.PageNotFound);

        ListingFails(Failure(500));
        RenderDelete().Find(".notice").TextContent.ShouldBe(UiText.ManageUnavailable);

        ListingFails(Failure(401));
        RenderDelete();
        Uri.ShouldContain("reason=session-ended");
    }

    [Theory]
    [InlineData(404)]
    [InlineData(401)]
    [InlineData(503)]
    public async Task Delete_RefusedByMainOnSave(int status)
    {
        ListingReturns(Author());
        _main.Setup(m => m.DeleteListingAsync(_listingId, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<bool>.Failed(Failure(status)));
        var cut = RenderDelete();

        await cut.Find("form").SubmitAsync();

        if (status == 404)
        {
            cut.Find("h1").TextContent.ShouldBe(UiText.PageNotFound);
        }
        else if (status == 401)
        {
            Uri.ShouldContain("reason=session-ended");
        }
        else
        {
            cut.Find("#delete-errors").TextContent.ShouldContain(UiText.ManageUnavailable);
        }
    }

    // ---- detail page: author actions ----

    private IRenderedComponent<ListingDetails> RenderDetails(bool signedIn = true)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/listings/{_listingId:D}");
        return Render<ListingDetails>(p => p.Add(c => c.Id, _listingId).AddCascadingValue(_http).AddCascadingValue(State(signedIn ? User() : Anonymous())));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public void Details_ActiveListing_ShowsEditCloseAndDeleteToTheAuthorOnly()
    {
        ListingReturns(Author());
        var own = RenderDetails();

        own.Find("[data-author-actions] a[href$='/edit']").TextContent.ShouldBe("Edit");
        own.Find("[data-author-actions] a[href$='/close']").TextContent.ShouldBe("Close");
        own.Find("[data-author-actions] a[href$='/delete']").TextContent.ShouldBe("Delete");
        own.FindAll("form").ShouldBeEmpty();

        ListingReturns(Author(author: false));
        var other = RenderDetails();

        other.FindAll("[data-author-actions]").ShouldBeEmpty();
        other.Markup.ShouldNotContain("/edit");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S4")]
    public void Details_ClosedListing_OffersReopenAsAPostFormWithTheAntiforgeryTokenAndNoEdit()
    {
        ListingReturns(Author("Closed"));

        var cut = RenderDetails();

        cut.FindAll("[data-author-actions] a[href$='/edit']").ShouldBeEmpty();
        var form = cut.Find("form");
        form.GetAttribute("method").ShouldBe("post");
        cut.Find("form button[type=submit]").TextContent.ShouldBe("Reopen");
        form.HasAttribute("data-submit-once").ShouldBeTrue();
        File.ReadAllText(Path.Combine(SourceTree.WebProject, "Components", "Pages", "Listings", "ListingDetails.razor")).ShouldContain("FormName=\"reopen\"");
        cut.Markup.ShouldContain("Reunited with my pet");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S6")]
    public void Details_RemovedListing_ShowsTheReasonWithoutEditOrReopen()
    {
        ListingReturns(Author("Removed"));

        var cut = RenderDetails();

        cut.Markup.ShouldContain("Removed by a moderator - Spam");
        cut.FindAll("[data-author-actions] a[href$='/edit']").ShouldBeEmpty();
        cut.FindAll("form").ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S4")]
    public async Task Details_Reopen_CallsMainAndReloadsTheListing()
    {
        ListingReturns(Author("Closed"));
        _main.Setup(m => m.ReopenListingAsync(_listingId, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingDetailsWire>.Success(Author()));
        var cut = RenderDetails();

        await cut.Find("form").SubmitAsync();

        _main.Verify(m => m.ReopenListingAsync(_listingId, It.IsAny<CancellationToken>()), Times.Once);
        Uri.ShouldEndWith($"/listings/{_listingId:D}");
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-8/S1")]
    [InlineData(409, "active-listing-limit", "You can have at most 20 active listings. Close one first.")]
    [InlineData(409, "listing-not-closed", "Only a closed listing can be reopened.")]
    [InlineData(503, "database-unavailable", "This is temporarily unavailable. Please try again in a moment.")]
    public async Task Details_ReopenRefused_ShowsTheTextAboveTheActions(int status, string code, string text)
    {
        ListingReturns(Author("Closed"));
        _main.Setup(m => m.ReopenListingAsync(_listingId, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingDetailsWire>.Failed(Failure(status, code)));
        var cut = RenderDetails();

        await cut.Find("form").SubmitAsync();

        cut.Find("[data-action-message]").TextContent.ShouldBe(text);
    }

    [Fact]
    public async Task Details_ReopenWithARefusedToken_EndsTheSession()
    {
        ListingReturns(Author("Closed"));
        _main.Setup(m => m.ReopenListingAsync(_listingId, It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<ListingDetailsWire>.Failed(Failure(401)));
        var cut = RenderDetails();

        await cut.Find("form").SubmitAsync();

        Uri.ShouldContain("reason=session-ended");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("AC", "FEAT-008/US-5/S1")]
    public void Details_ContactButton_HasNoContactDetailAndOnlyAsksMainForTheState(bool signedIn)
    {
        ListingReturns(Author(author: false));
        _main.Setup(m => m.GetContactEligibilityAsync(_listingId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MainResult<ContactEligibilityWire>.Success(new ContactEligibilityWire { State = "Available" }));

        var cut = RenderDetails(signedIn);

        cut.Markup.ShouldNotContain("coming soon", Case.Insensitive);
        cut.Markup.ShouldNotContain("mailto:", Case.Insensitive);
        cut.Markup.ShouldNotContain("tel:", Case.Insensitive);
        cut.FindAll("[data-contact]").ShouldBeEmpty();
        cut.Find("[data-contact-section]").ShouldNotBeNull();
        _main.Verify(m => m.GetListingAsync(_listingId, It.IsAny<CancellationToken>()), Times.Once);
        _main.Verify(m => m.GetContactEligibilityAsync(_listingId, It.IsAny<CancellationToken>()), signedIn ? Times.Once() : Times.Never());
        _main.VerifyNoOtherCalls();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S2")]
    public void Edit_Form_HasNoShowEmailShowPhoneOrPhoneControls()
    {
        ListingReturns(Author());

        var cut = RenderEdit();

        cut.FindAll("#showEmail, #showPhone, #phone, input[type=tel]").ShouldBeEmpty();
        cut.Markup.ShouldNotContain("Show my email", Case.Insensitive);
        cut.Markup.ShouldNotContain("Show my phone", Case.Insensitive);
        cut.Markup.ShouldNotContain("Input.ShowEmail");
        cut.Markup.ShouldNotContain("Input.ShowPhone");
        cut.Markup.ShouldNotContain("Input.Phone");
    }

    // ---- my listings ----

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S2")]
    public void MyListings_ShowsEditAndCloseForActiveListingsAndTheModeratorReasonForRemovedOnes()
    {
        var list = new MyListingsWire
        {
            Total = 3,
            Page = 1,
            PageSize = 20,
            Items =
            [
                new MyListingWire { Id = _listingId, Title = "A", Status = "Active", AreaText = "X", OccurredOn = new DateOnly(2026, 10, 1) },
                new MyListingWire { Id = Guid.NewGuid(), Title = "B", Status = "Closed", AreaText = "X", OccurredOn = new DateOnly(2026, 10, 1), CloseReason = "Reunited" },
                new MyListingWire { Id = Guid.NewGuid(), Title = "C", Status = "Removed", AreaText = "X", OccurredOn = new DateOnly(2026, 10, 1), RemovalReason = "Spam" },
            ],
        };
        _main.Setup(m => m.GetMyListingsAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync(MainResult<MyListingsWire>.Success(list));
        Services.GetRequiredService<NavigationManager>().NavigateTo("/my/listings");

        var cut = Render<MyListings>(p => p.AddCascadingValue(_http));

        cut.FindAll(".my-card")[0].QuerySelector($"a[href$='/edit']").ShouldNotBeNull();
        cut.FindAll(".my-card")[0].QuerySelector("a[href$='/close']").ShouldNotBeNull();
        cut.FindAll(".my-archive li")[0].QuerySelector("a[href$='/edit']").ShouldBeNull();
        cut.FindAll(".my-archive li")[0].TextContent.ShouldContain("Reunited with my pet");
        cut.FindAll(".my-archive li")[1].QuerySelector("[data-removal-reason]")!.TextContent.ShouldBe("Removed by a moderator - Spam");
    }

    // ---- FEAT-016: the AI notice on the edit form ----

    [Fact]
    [Trait("AC", "FEAT-016/US-3/S1")]
    public void EditListing_Renders_TheSameNotice()
    {
        ListingReturns(Author());

        var cut = RenderEdit();

        cut.Find("#description-ai-notice").TextContent.ShouldBe(UiText.AuthorTextAiNotice);
        cut.Find("#description").GetAttribute("aria-describedby").ShouldBe("description-ai-notice");
        cut.Find("#description-ai-notice").HasAttribute("role").ShouldBeFalse();
    }
}
