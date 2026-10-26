using Main.Domain;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;

namespace Main.UnitTests.Domain;

/// <summary>Editing, closing, reopening and deleting the aggregate, and the contact consent (US-2, US-3).</summary>
public sealed class ListingManageTests
{
    private static readonly DateTimeOffset _later = ListingBuilder.Now.AddHours(3);

    private static Listing Active(ListingType type = ListingType.Found, int photos = 2) => ListingBuilder.Created(type, photos);

    private static ListingEdit Edit(
        Listing listing,
        string area = "Vilnius, Zverynas",
        double latitude = 54.7234,
        double longitude = 25.3321,
        string? description = "New text",
        bool showEmail = false,
        string? phone = null,
        bool sightingOnly = false,
        IReadOnlyCollection<Guid>? remove = null,
        IReadOnlyList<NewListingPhoto>? added = null,
        WhereNowKind? whereNow = null,
        string? whereNowName = null) =>
        new(
            new DateOnly(2026, 10, 13),
            area,
            GeoPoint.Create(latitude, longitude),
            800,
            description,
            "Breed B",
            "Colour C",
            AnimalSize.Large,
            null,
            CollarInfo.Yes,
            sightingOnly,
            showEmail,
            phone,
            remove ?? [],
            added ?? [],
            whereNow ?? (listing.Type == ListingType.Found && !sightingOnly ? WhereNowKind.WithFinder : null),
            whereNowName);

    private static NewListingPhoto NewPhoto(int n) => new(new Guid($"99999999-0000-0000-0000-{n:D12}"), 800, 600, 100_000, 10_000);

    // ---- edit ----

    [Fact]
    public void Touch_AlwaysMovesUpdatedAtForward_EvenWithTheSameClock()
    {
        var listing = ManageListingFixture.StoredListing();
        var before = listing.UpdatedAt;

        listing.Touch(before);
        var sameClock = listing.UpdatedAt;
        listing.Touch(before.AddHours(1));

        sameClock.ShouldBeGreaterThan(before);
        listing.UpdatedAt.ShouldBe(before.AddHours(1));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public void Edit_ChangesTheFieldsAndAddsAPhotoWithinFive()
    {
        var listing = Active(photos: 2);

        var removed = listing.Edit(Edit(listing, added: [NewPhoto(1)]), _later);

        removed.ShouldBeEmpty();
        listing.Description.ShouldBe("New text");
        listing.AreaText.ShouldBe("Vilnius, Zverynas");
        listing.Title.ShouldBe("Found cat - Zverynas");
        listing.RadiusMetres.ShouldBe(800);
        listing.Breed.ShouldBe("Breed B");
        listing.Size.ShouldBe(AnimalSize.Large);
        listing.Collar.ShouldBe(CollarInfo.Yes);
        listing.OccurredOn.ShouldBe(new DateOnly(2026, 10, 13));
        listing.UpdatedAt.ShouldBe(_later);
        listing.CreatedAt.ShouldBe(ListingBuilder.Now);
        listing.Photos.Select(photo => photo.Position).ShouldBe([0, 1, 2]);
        listing.Photos[2].Id.ShouldBe(NewPhoto(1).Id);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public void Edit_NeverChangesTypeSpeciesOwnerOrStatus()
    {
        var listing = Active();
        var authorId = listing.AuthorId;

        listing.Edit(Edit(listing), _later);

        (listing.Type, listing.Species, listing.AuthorId, listing.Status, listing.Id).ShouldBe((ListingType.Found, Species.Cat, authorId, ListingStatus.Active, ListingBuilder.ListingId));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public void Edit_ChangedPoint_RecomputesThePublicLocation_UnchangedPointKeepsIt()
    {
        var listing = Active();
        var before = listing.PublicLocation;

        listing.Edit(Edit(listing), _later);
        listing.PublicLocation.ShouldBe(before);

        listing.Edit(Edit(listing, latitude: 54.9, longitude: 25.5), _later);

        listing.Location.ShouldBe(GeoPoint.Create(54.9, 25.5));
        listing.PublicLocation.ShouldBe(LocationFuzzer.Snap(GeoPoint.Create(54.9, 25.5)));
        listing.PublicLocation.ShouldNotBe(before);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public void Edit_RemovingPhotos_ReturnsTheirIdsAndClosesTheGaps()
    {
        var listing = Active(photos: 3);
        var first = listing.Photos[0].Id;
        var third = listing.Photos[2].Id;

        var removed = listing.Edit(Edit(listing, remove: [first], added: [NewPhoto(7)]), _later);

        removed.ShouldBe([first]);
        listing.Photos.Select(photo => photo.Id).ShouldBe([listing.Photos[0].Id, third, NewPhoto(7).Id]);
        listing.Photos.Select(photo => photo.Position).ShouldBe([0, 1, 2]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S7")]
    [Trait("AC", "FEAT-005/BR-8")]
    public void Edit_RemovingTheLastPhotoOfAFoundListing_IsRefusedAndNothingChanges()
    {
        var listing = Active(photos: 1);

        var failure = Should.Throw<DomainException>(() => listing.Edit(Edit(listing, remove: [listing.Photos[0].Id]), _later));

        (failure.Field, failure.Code).ShouldBe(("photos", DomainErrorCodes.PhotosFoundNeedsOne));
        listing.Photos.Count.ShouldBe(1);
        listing.Description.ShouldBe("Friendly grey cat");
        listing.UpdatedAt.ShouldBe(ListingBuilder.Now);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S7")]
    public void Edit_ReplacingTheOnlyPhotoOfAFoundListing_IsAllowed()
    {
        var listing = Active(photos: 1);

        listing.Edit(Edit(listing, remove: [listing.Photos[0].Id], added: [NewPhoto(2)]), _later);

        listing.Photos.Select(photo => photo.Id).ShouldBe([NewPhoto(2).Id]);
        listing.Photos[0].Position.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public void Edit_LostListing_MayEndWithoutPhotos()
    {
        var listing = Active(ListingType.Lost, photos: 1);

        listing.Edit(Edit(listing, remove: [listing.Photos[0].Id]), _later);

        listing.Photos.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S2")]
    public void Edit_FourExistingPlusTwoNew_IsTooMany_FiveIsFine()
    {
        var listing = Active(photos: 4);

        var failure = Should.Throw<DomainException>(() => listing.Edit(Edit(listing, added: [NewPhoto(1), NewPhoto(2)]), _later));
        failure.Code.ShouldBe(DomainErrorCodes.PhotosTooMany);
        listing.Photos.Count.ShouldBe(4);

        listing.Edit(Edit(listing, added: [NewPhoto(1)]), _later);
        listing.Photos.Count.ShouldBe(5);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S1")]
    public void Edit_RemovingAPhotoThatIsNotOfTheListing_IsRefused()
    {
        var listing = Active();

        var failure = Should.Throw<DomainException>(() => listing.Edit(Edit(listing, remove: [Guid.NewGuid()]), _later));

        (failure.Field, failure.Code).ShouldBe(("removePhotoIds", DomainErrorCodes.RemovePhotoIdsInvalid));
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-3/S3")]
    [InlineData(ListingStatus.Closed)]
    [InlineData(ListingStatus.Removed)]
    public void Edit_ClosedOrRemovedListing_IsNotEditableAndNothingChanges(ListingStatus status)
    {
        var listing = Active();
        SetStatus(listing, status);

        var failure = Should.Throw<DomainException>(() => listing.Edit(Edit(listing), _later));

        failure.Code.ShouldBe(DomainErrorCodes.ListingNotEditable);
        DomainErrorCodes.IsStateConflict(failure.Code).ShouldBeTrue();
        listing.Description.ShouldBe("Friendly grey cat");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S3")]
    public void Edit_DeletedListing_IsNotEditable()
    {
        var listing = Active();
        listing.Delete(_later);

        Should.Throw<DomainException>(() => listing.Edit(Edit(listing), _later.AddHours(1))).Code.ShouldBe(DomainErrorCodes.ListingNotEditable);
    }

    [Fact]
    public void Delete_ErasesTheSharedContact()
    {
        var listing = Listing.Create(ListingBuilder.New() with { ShowEmail = true, ContactPhone = "+37060000000" }, ListingBuilder.Now);

        listing.Delete(_later);

        listing.IsDeleted.ShouldBeTrue();
        (listing.ShowEmail, listing.ContactPhone).ShouldBe((false, null));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S5")]
    public void Edit_InvalidFields_AreRefusedWithTheCreateCodes()
    {
        var listing = Active();

        Should.Throw<DomainException>(() => listing.Edit(Edit(listing, area: ",,,"), _later)).Code.ShouldBe(DomainErrorCodes.AreaTextLength);
        Should.Throw<DomainException>(() => listing.Edit(Edit(listing, description: new string('a', 2001)), _later)).Code.ShouldBe(DomainErrorCodes.DescriptionTooLong);
        Should.Throw<DomainException>(() => listing.Edit(Edit(listing, sightingOnly: false) with { RadiusMetres = 10 }, _later)).Code.ShouldBe(DomainErrorCodes.RadiusOutOfRange);
        Should.Throw<DomainException>(() => listing.Edit(Edit(listing, sightingOnly: false) with { Breed = new string('b', 61) }, _later)).Code.ShouldBe(DomainErrorCodes.BreedTooLong);
        Should.Throw<DomainException>(() => listing.Edit(Edit(listing, sightingOnly: false) with { Colour = new string('c', 101) }, _later)).Code.ShouldBe(DomainErrorCodes.ColourTooLong);
        Should.Throw<DomainException>(() => listing.Edit(Edit(listing, sightingOnly: false) with { ChipNumber = "98 51" }, _later)).Code.ShouldBe(DomainErrorCodes.ChipNumberInvalid);
        listing.Description.ShouldBe("Friendly grey cat");
    }

    [Fact]
    public void Edit_SightingOnlyOnALostListing_IsRefused()
    {
        var listing = Active(ListingType.Lost, photos: 0);

        Should.Throw<DomainException>(() => listing.Edit(Edit(listing, sightingOnly: true), _later)).Code.ShouldBe(DomainErrorCodes.SightingOnlyNotFound);
    }

    [Fact]
    public void Edit_NullArguments_Throw()
    {
        var listing = Active();

        Should.Throw<ArgumentNullException>(() => listing.Edit(null!, _later));
        Should.Throw<ArgumentNullException>(() => listing.Edit(Edit(listing) with { RemovePhotoIds = null! }, _later));
        Should.Throw<ArgumentNullException>(() => listing.Edit(Edit(listing) with { NewPhotos = null! }, _later));
    }

    // ---- contact consent ----

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S1")]
    public void Create_WithoutAnyContactOption_SharesNothing()
    {
        var listing = Active();

        (listing.ShowEmail, listing.ContactPhone).ShouldBe((false, null));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S2")]
    [Trait("AC", "FEAT-005/US-2/S3")]
    public void Create_WithConsent_StoresTheEmailFlagAndTheTrimmedPhone()
    {
        var listing = Listing.Create(ListingBuilder.New() with { ShowEmail = true, ContactPhone = " +37060000000 " }, ListingBuilder.Now);

        (listing.ShowEmail, listing.ContactPhone).ShouldBe((true, "+37060000000"));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S4")]
    public void Create_WithAnInvalidPhone_IsRefused()
    {
        var failure = Should.Throw<DomainException>(() => Listing.Create(ListingBuilder.New() with { ContactPhone = "abc" }, ListingBuilder.Now));

        (failure.Field, failure.Code).ShouldBe(("phone", DomainErrorCodes.PhoneInvalid));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S5")]
    public void Edit_WithdrawingConsent_ErasesTheEmailFlagAndThePhoneAtOnce()
    {
        var listing = Listing.Create(ListingBuilder.New() with { ShowEmail = true, ContactPhone = "+37060000000" }, ListingBuilder.Now);

        listing.Edit(Edit(listing, showEmail: false, phone: null), _later);

        (listing.ShowEmail, listing.ContactPhone).ShouldBe((false, null));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S3")]
    public void Edit_SharingAPhone_StoresIt_AndAnInvalidOneIsRefusedWithoutChange()
    {
        var listing = Active();

        listing.Edit(Edit(listing, showEmail: true, phone: "0037060000000"), _later);
        (listing.ShowEmail, listing.ContactPhone).ShouldBe((true, "0037060000000"));

        var failure = Should.Throw<DomainException>(() => listing.Edit(Edit(listing, phone: "12ab"), _later.AddHours(1)));
        failure.Code.ShouldBe(DomainErrorCodes.PhoneInvalid);
        (listing.ShowEmail, listing.ContactPhone).ShouldBe((true, "0037060000000"));
    }

    [Fact]
    public void SetContact_KeepsThePhoneOnlyWhileShared()
    {
        var listing = Active();

        listing.SetContact(showEmail: true, " 1234567 ");
        listing.ContactPhone.ShouldBe("1234567");

        listing.SetContact(showEmail: false, phone: null);
        (listing.ShowEmail, listing.ContactPhone).ShouldBe((false, null));
        Should.Throw<DomainException>(() => listing.SetContact(true, "bad"));
    }

    // ---- status transitions ----

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S2")]
    public void Close_ActiveListing_BecomesClosedWithTheReason()
    {
        var listing = Active();

        listing.Close(CloseReason.Reunited, _later);

        (listing.Status, listing.CloseReason, listing.ClosedAt, listing.UpdatedAt).ShouldBe((ListingStatus.Closed, CloseReason.Reunited, _later, _later));
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-3/S2")]
    [InlineData(ListingStatus.Closed)]
    [InlineData(ListingStatus.Removed)]
    public void Close_NotActive_IsAConflict(ListingStatus status)
    {
        var listing = Active();
        SetStatus(listing, status);

        Should.Throw<DomainException>(() => listing.Close(CloseReason.Other, _later)).Code.ShouldBe(DomainErrorCodes.ListingNotActive);
    }

    [Fact]
    public void Close_UnknownReason_IsRefused()
    {
        var failure = Should.Throw<DomainException>(() => Active().Close((CloseReason)99, _later));

        (failure.Field, failure.Code).ShouldBe(("reason", DomainErrorCodes.ReasonInvalid));
        DomainErrorCodes.IsStateConflict(failure.Code).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S4")]
    public void Reopen_ClosedListing_IsActiveAgainWithoutTheReason()
    {
        var listing = Active();
        listing.Close(CloseReason.FoundElsewhere, _later);

        listing.Reopen(_later.AddHours(1));

        (listing.Status, listing.CloseReason, listing.ClosedAt, listing.UpdatedAt).ShouldBe((ListingStatus.Active, null, null, _later.AddHours(1)));
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-3/S6")]
    [InlineData(ListingStatus.Active)]
    [InlineData(ListingStatus.Removed)]
    public void Reopen_NotClosed_IsAConflict_AndARemovedListingStaysRemoved(ListingStatus status)
    {
        var listing = Active();
        SetStatus(listing, status);

        Should.Throw<DomainException>(() => listing.Reopen(_later)).Code.ShouldBe(DomainErrorCodes.ListingNotClosed);
        listing.Status.ShouldBe(status);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S5")]
    public void Delete_IsASoftDelete_AndDeletingTwiceChangesNothing()
    {
        var listing = Active();

        listing.Delete(_later);
        listing.Delete(_later.AddHours(5));

        (listing.IsDeleted, listing.DeletedAt, listing.UpdatedAt).ShouldBe((true, _later, _later));
        listing.Photos.Count.ShouldBe(2);
    }

    [Fact]
    public void Reopen_DeletedClosedListing_IsRefused()
    {
        var listing = Active();
        listing.Close(CloseReason.Other, _later);
        listing.Delete(_later);

        Should.Throw<DomainException>(() => listing.Reopen(_later)).Code.ShouldBe(DomainErrorCodes.ListingNotClosed);
    }

    [Theory]
    [InlineData(DomainErrorCodes.ListingNotEditable, true)]
    [InlineData(DomainErrorCodes.ListingNotActive, true)]
    [InlineData(DomainErrorCodes.ListingNotClosed, true)]
    [InlineData(DomainErrorCodes.ListingModified, true)]
    [InlineData(DomainErrorCodes.PhotosTooMany, false)]
    [InlineData(DomainErrorCodes.PhoneInvalid, false)]
    public void IsStateConflict_SeparatesStatesFromInput(string code, bool conflict)
    {
        DomainErrorCodes.IsStateConflict(code).ShouldBe(conflict);
    }

    private static void SetStatus(Listing listing, ListingStatus status) =>
        typeof(Listing).GetProperty(nameof(Listing.Status))!.SetValue(listing, status);
}
