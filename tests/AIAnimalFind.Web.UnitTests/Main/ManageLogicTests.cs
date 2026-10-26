using AIAnimalFind.Web.Auth;
using AIAnimalFind.Web.Hosting;
using AIAnimalFind.Web.Main;
using Microsoft.Extensions.Time.Testing;

namespace AIAnimalFind.Web.UnitTests.Main;

/// <summary>The pure parts of PR 2: texts for Main's new codes, the edit and contact checks of the form, the fields of an edit, the edit path.</summary>
public sealed class ManageLogicTests
{
    private static readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 10, 14, 12, 0, 0, TimeSpan.Zero));

    private static MainFailure Failure(int status, string? code = null, Dictionary<string, string[]>? errors = null, TimeSpan? retryAfter = null) =>
        new(status, code, errors ?? [], retryAfter, "00-trace", null);

    // ---- mapper ----

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S4")]
    public void MapCreate_PhoneInvalid_IsTheStoryText()
    {
        var errors = MainProblemMapper.MapCreate(Failure(400, errors: new() { ["phone"] = ["phone.invalid"] }), 0);

        errors.Fields["phone"].ShouldBe(["Enter a valid phone number (7-15 digits, optional +)"]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S7")]
    public void MapEdit_FoundNeedsOnePhoto_IsTheEditStoryTextWhileCreateKeepsItsOwn()
    {
        var failure = Failure(400, errors: new() { ["photos"] = ["photos.found-needs-one"] });

        MainProblemMapper.MapEdit(failure, 0).Fields["photos"].ShouldBe(["A found listing needs at least 1 photo"]);
        MainProblemMapper.MapCreate(failure, 0).Fields["photos"].ShouldBe(["Add at least 1 photo of the animal"]);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-3/S3")]
    [Trait("AC", "FEAT-005/US-3/S8")]
    [InlineData("listing-not-editable", "This listing is closed")]
    [InlineData("listing-modified", "This listing was changed elsewhere. Reload and try again.")]
    [InlineData("something-new", "Something went wrong. Please reload the page and try again.")]
    public void MapEdit_Conflicts_AreWebsOwnTexts(string code, string text)
    {
        var errors = MainProblemMapper.MapEdit(Failure(409, code), 1);

        errors.Summary.ShouldBe([text.StartsWith("Something", StringComparison.Ordinal) ? UiText.ReloadAndTryAgain : text]);
        errors.ReselectPhotos.ShouldBeTrue();
    }

    [Fact]
    public void MapEdit_OutagesAndOtherStatuses()
    {
        MainProblemMapper.MapEdit(MainFailure.Unavailable(MainUnavailableReason.Timeout), 0).Summary.ShouldBe([UiText.ManageUnavailable]);
        MainProblemMapper.MapEdit(Failure(503, "image-processing-busy"), 0).Summary.ShouldBe([UiText.ManageUnavailable]);
        MainProblemMapper.MapEdit(Failure(413), 0).Summary.ShouldBe([UiText.UploadTooLarge]);
        MainProblemMapper.MapEdit(Failure(429, retryAfter: TimeSpan.FromSeconds(30)), 0).Summary.ShouldBe(["Too many requests. Try again in 30 seconds."]);
        MainProblemMapper.MapEdit(Failure(418), 0).Summary.ShouldBe([UiText.ReloadAndTryAgain]);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-3/S2")]
    [InlineData(409, "listing-not-active", "Only an active listing can be closed.")]
    [InlineData(409, "listing-not-closed", "Only a closed listing can be reopened.")]
    [InlineData(409, "active-listing-limit", "You can have at most 20 active listings. Close one first.")]
    [InlineData(409, "try-again", "Your previous request is still being processed. Please try again in a moment.")]
    [InlineData(409, "listing-modified", "This listing was changed elsewhere. Reload and try again.")]
    [InlineData(503, "database-unavailable", "This is temporarily unavailable. Please try again in a moment.")]
    public void MapManage_UsesOnlyWebsOwnWords(int status, string code, string text)
    {
        MainProblemMapper.MapManage(Failure(status, code)).ShouldBe(text);
    }

    [Fact]
    public void MapManage_RemainingCases()
    {
        MainProblemMapper.MapManage(Failure(400, errors: new() { ["reason"] = ["reason.invalid"] })).ShouldBe(UiText.CloseReasonRequired);
        MainProblemMapper.MapManage(Failure(400)).ShouldBe(UiText.BadRequest);
        MainProblemMapper.MapManage(Failure(429)).ShouldBe(UiText.TooManyRequestsWithoutWait);
        MainProblemMapper.MapManage(Failure(429, retryAfter: TimeSpan.FromMinutes(2))).ShouldContain("Try again in");
        MainProblemMapper.MapManage(MainFailure.Unavailable(MainUnavailableReason.ConnectionFailed)).ShouldBe(UiText.ManageUnavailable);
        MainProblemMapper.MapManage(Failure(503, MainFailure.AuthKeysUnavailableCode)).ShouldBe(UiText.ManageUnavailable);
        MainProblemMapper.MapManage(Failure(418)).ShouldBe(UiText.ReloadAndTryAgain);
        Should.Throw<ArgumentNullException>(() => MainProblemMapper.MapManage(null!));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S6")]
    public void MapContact_ThrottledUnavailableAndNotFound()
    {
        MainProblemMapper.MapContact(Failure(429, retryAfter: TimeSpan.FromHours(1))).ShouldBe("Contact details are temporarily unavailable. Try again later.");
        MainProblemMapper.MapContact(Failure(404)).ShouldBeNull();
        MainProblemMapper.MapContact(Failure(500)).ShouldBe(UiText.ContactUnavailable);
        MainProblemMapper.MapContact(MainFailure.Unavailable(MainUnavailableReason.Timeout)).ShouldBe(UiText.ContactUnavailable);
        MainProblemMapper.MapContact(Failure(503, MainFailure.AuthKeysUnavailableCode)).ShouldBe(UiText.ContactUnavailable);
        Should.Throw<ArgumentNullException>(() => MainProblemMapper.MapContact(null!));
    }

    // ---- validator ----

    private static ListingFormInput Valid() => new()
    {
        Type = "Found",
        Species = "Cat",
        OccurredOn = "2026-10-14",
        AreaText = "Vilnius, Zverynas",
        Latitude = "54.7234",
        Longitude = "25.3321",
        RadiusMetres = "500",
        Version = "AAAAAAAAB9E=",
        WhereNow = "WithFinder",
    };

    private static ListingInputValidator Validator() => new(_time);

    [Theory]
    [Trait("AC", "FEAT-005/US-2/S4")]
    [InlineData("+37060000000", true)]
    [InlineData("1234567", true)]
    [InlineData("123456789012345", true)]
    [InlineData("+123456789012345", true)]
    [InlineData("abc", false)]
    [InlineData("123456", false)]
    [InlineData("1234567890123456", false)]
    [InlineData("+12", false)]
    [InlineData("12 345 67", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Validate_PhoneIsCheckedOnlyWhileItIsShared(string? phone, bool valid)
    {
        var shared = Valid();
        shared.ShowPhone = true;
        shared.Phone = phone;
        var notShared = Valid();
        notShared.Phone = phone;

        (Validator().Validate(shared, [100]).First("phone") is null).ShouldBe(valid);
        Validator().Validate(notShared, [100]).First("phone").ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public void ValidateEdit_AValidFormWithoutTypeAndSpecies_HasNoErrors()
    {
        var input = Valid();
        input.Type = null;
        input.Species = null;

        Validator().ValidateEdit(input, isFound: true, existingPhotos: 2, removedPhotos: 0, []).Any.ShouldBeFalse();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-3/S7")]
    [InlineData(true, 1, 1, 0, "A found listing needs at least 1 photo")]
    [InlineData(true, 2, 2, 0, "A found listing needs at least 1 photo")]
    [InlineData(true, 1, 1, 1, null)]
    [InlineData(false, 1, 1, 0, null)]
    [InlineData(true, 4, 0, 2, "You can add up to 5 photos")]
    [InlineData(true, 4, 0, 1, null)]
    [InlineData(true, 5, 5, 5, null)]
    public void ValidateEdit_PhotoArithmetic(bool found, int existing, int removed, int added, string? message)
    {
        var errors = Validator().ValidateEdit(Valid(), found, existing, removed, [.. Enumerable.Repeat(1000L, added)]);

        errors.First("photos").ShouldBe(message);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S2")]
    public void ValidateEdit_NewFilesAreCheckedBySize()
    {
        var errors = Validator().ValidateEdit(Valid(), isFound: true, existingPhotos: 1, removedPhotos: 0, [6_000_000, 0]);

        errors.Fields["photos"].ShouldBe(["Photo 1: Each photo must be 5 MB or smaller", "Photo 2: This file is not a valid image"]);
    }

    [Fact]
    public void ValidateEdit_FieldErrorsAndAMissingVersion()
    {
        var input = Valid();
        input.AreaText = ",,";
        input.Version = null;
        input.ShowPhone = true;
        input.Phone = "x";

        var errors = Validator().ValidateEdit(input, true, 1, 0, []);

        errors.Fields.Keys.ShouldBe(["areaText", "phone", "version"], ignoreOrder: true);
        Should.Throw<ArgumentNullException>(() => Validator().ValidateEdit(null!, true, 1, 0, []));
        Should.Throw<ArgumentNullException>(() => Validator().ValidateEdit(Valid(), true, 1, 0, null!));
    }

    // ---- fields ----

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S3")]
    public void ToFields_ContactConsent_IsSentOnlyWhenTicked()
    {
        var off = Valid();
        off.Phone = "+37060000000";
        off.Version = null;
        var on = Valid();
        on.ShowEmail = true;
        on.ShowPhone = true;
        on.Phone = " +37060000000 ";

        off.ToFields().Keys.ShouldNotContain("showEmail");
        off.ToFields().Keys.ShouldNotContain("showPhone");
        off.ToFields().Keys.ShouldNotContain("phone");
        on.ToFields()["showEmail"].ShouldBe("true");
        on.ToFields()["showPhone"].ShouldBe("true");
        on.ToFields()["phone"].ShouldBe("+37060000000");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public void ToEditFields_HasTheVersionAndNeitherTypeNorSpecies_AndKeepsSightingOnlyForFoundOnly()
    {
        var input = Valid();
        input.SightingOnly = true;

        var found = input.ToEditFields(isFound: true);
        var lost = input.ToEditFields(isFound: false);

        found.Keys.ShouldNotContain("type");
        found.Keys.ShouldNotContain("species");
        found["version"].ShouldBe("AAAAAAAAB9E=");
        found["sightingOnly"].ShouldBe("true");
        lost.Keys.ShouldNotContain("sightingOnly");
        found["areaText"].ShouldBe("Vilnius, Zverynas");
    }

    // ---- paths ----

    [Theory]
    [Trait("AC", "FEAT-005/US-3/S1")]
    [InlineData("/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10/edit", true)]
    [InlineData("/LISTINGS/5F0C2B7E-3A41-4D6F-9C1E-2B8A7D4E6F10/EDIT", true)]
    [InlineData("/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10/edit/", false)]
    [InlineData("/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10/editx", false)]
    [InlineData("/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10/edit/extra", false)]
    [InlineData("/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10/close", false)]
    [InlineData("/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10", false)]
    [InlineData("/listings/not-a-guid/edit", false)]
    [InlineData("/listings/5f0c2b7e3a414d6f9c1e2b8a7d4e6f10/edit", false)]
    [InlineData("/x/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10/edit", false)]
    [InlineData("/listings/new", true)]
    [InlineData("/listings/new/", false)]
    [InlineData("/", false)]
    public void EditPath_GetsTheUploadGateAndTheLocationProfileOnlyExactly(string path, bool expected)
    {
        ListingPaths.IsUploadPath(path).ShouldBe(expected);
        ListingPaths.UsesLocationProfile(path).ShouldBe(expected);
    }

    [Fact]
    public void EditPath_IsBuiltFromTheCanonicalGuid()
    {
        var id = Guid.Parse("5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10");

        ListingPaths.Edit(id).ShouldBe("/listings/5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10/edit");
        ListingPaths.IsUploadPath(ListingPaths.Edit(id)).ShouldBeTrue();
        ListingPaths.IsUploadPath(default).ShouldBeFalse();
        ListingPaths.UsesLocationProfile(default).ShouldBeFalse();
    }
}
