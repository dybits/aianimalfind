using Main.Domain;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;

namespace Main.UnitTests.Domain;

/// <summary>Where-now on the aggregate: create, edit, and the sighting toggle (FEAT-008 US-4).</summary>
public sealed class ListingWhereNowTests
{
    private static readonly DateTimeOffset _later = ListingBuilder.Now.AddHours(2);

    private static ListingEdit EditOf(bool sightingOnly, WhereNowKind? kind, string? name, int added = 0) => new(
        new DateOnly(2026, 10, 14), "Vilnius, Antakalnis", GeoPoint.Create(54.7234, 25.3321), 500, "Text", null, null, null, null,
        CollarInfo.Unknown, sightingOnly, false, null, [], [.. Enumerable.Range(1, added).Select(_ => new NewListingPhoto(Guid.NewGuid(), 800, 600, 1, 1))],
        kind, name);

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S2")]
    public void Create_FoundAtAShelter_StoresKindAndName()
    {
        var listing = Listing.Create(ListingBuilder.New(whereNow: WhereNowKind.Shelter, whereNowName: " Vilnius city shelter "), ListingBuilder.Now);

        listing.WhereNow.ShouldBe(WhereNowKind.Shelter);
        listing.WhereNowName.ShouldBe("Vilnius city shelter");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S1")]
    public void Create_FoundWithTheFinder_StoresNoName()
    {
        var listing = Listing.Create(ListingBuilder.New(whereNow: WhereNowKind.WithFinder, whereNowName: "dropped"), ListingBuilder.Now);

        listing.WhereNow.ShouldBe(WhereNowKind.WithFinder);
        listing.WhereNowName.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S1")]
    public void Create_FoundNotSightingWithoutWhereNow_IsRefused()
    {
        var data = ListingBuilder.New() with { WhereNow = null };

        Should.Throw<DomainException>(() => Listing.Create(data, ListingBuilder.Now)).Code.ShouldBe(DomainErrorCodes.WhereNowRequired);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S4")]
    public void Create_Sighting_HasNoWhereNowAndRefusesOne()
    {
        var sighting = Listing.Create(ListingBuilder.New(sightingOnly: true), ListingBuilder.Now);
        sighting.SightingOnly.ShouldBeTrue();
        sighting.WhereNow.ShouldBeNull();
        sighting.WhereNowName.ShouldBeNull();

        var data = ListingBuilder.New(sightingOnly: true) with { WhereNow = WhereNowKind.WithFinder };
        Should.Throw<DomainException>(() => Listing.Create(data, ListingBuilder.Now)).Code.ShouldBe(DomainErrorCodes.WhereNowNotAllowed);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S5")]
    public void Create_SightingWithoutAPhoto_IsRefused()
    {
        var data = ListingBuilder.New(photos: 0, sightingOnly: true);

        Should.Throw<DomainException>(() => Listing.Create(data, ListingBuilder.Now)).Code.ShouldBe(DomainErrorCodes.PhotosFoundNeedsOne);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S9")]
    public void Create_Lost_HasNoWhereNowAndRefusesOne()
    {
        Listing.Create(ListingBuilder.New(ListingType.Lost, photos: 0), ListingBuilder.Now).WhereNow.ShouldBeNull();

        var data = ListingBuilder.New(ListingType.Lost, photos: 0) with { WhereNow = WhereNowKind.Shelter, WhereNowName = "Vilnius city shelter" };
        Should.Throw<DomainException>(() => Listing.Create(data, ListingBuilder.Now)).Code.ShouldBe(DomainErrorCodes.WhereNowNotAllowed);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S8")]
    public void Edit_ShelterToWithFinder_RemovesTheName()
    {
        var listing = Listing.Create(ListingBuilder.New(whereNow: WhereNowKind.Shelter, whereNowName: "Vilnius city shelter"), ListingBuilder.Now);

        listing.Edit(EditOf(false, WhereNowKind.WithFinder, null), _later);

        listing.WhereNow.ShouldBe(WhereNowKind.WithFinder);
        listing.WhereNowName.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S8")]
    public void Edit_WithFinderToClinic_NeedsAName_AndNothingChangesOnFailure()
    {
        var listing = ListingBuilder.Created();

        Should.Throw<DomainException>(() => listing.Edit(EditOf(false, WhereNowKind.VetClinic, " "), _later)).Code.ShouldBe(DomainErrorCodes.WhereNowNameRequired);

        listing.WhereNow.ShouldBe(WhereNowKind.WithFinder);
        listing.UpdatedAt.ShouldBe(ListingBuilder.Now);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S4")]
    public void Edit_SightingOn_ClearsWhereNow_AndOffRequiresIt()
    {
        var listing = Listing.Create(ListingBuilder.New(whereNow: WhereNowKind.Shelter, whereNowName: "Vilnius city shelter"), ListingBuilder.Now);

        listing.Edit(EditOf(true, null, null), _later);
        listing.SightingOnly.ShouldBeTrue();
        listing.WhereNow.ShouldBeNull();
        listing.WhereNowName.ShouldBeNull();

        Should.Throw<DomainException>(() => listing.Edit(EditOf(false, null, null), _later)).Code.ShouldBe(DomainErrorCodes.WhereNowRequired);
        listing.Edit(EditOf(false, WhereNowKind.VetClinic, "Antakalnis vet clinic"), _later);
        listing.SightingOnly.ShouldBeFalse();
        (listing.WhereNow, listing.WhereNowName).ShouldBe((WhereNowKind.VetClinic, "Antakalnis vet clinic"));
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S4")]
    public void Edit_SightingOnWithAWhereNowSent_IsRefused()
    {
        var listing = ListingBuilder.Created();

        Should.Throw<DomainException>(() => listing.Edit(EditOf(true, WhereNowKind.WithFinder, null), _later)).Code.ShouldBe(DomainErrorCodes.WhereNowNotAllowed);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S9")]
    public void Edit_LostListing_RefusesWhereNow()
    {
        var listing = ListingBuilder.Created(ListingType.Lost, photos: 0);

        Should.Throw<DomainException>(() => listing.Edit(EditOf(false, WhereNowKind.WithFinder, null), _later)).Code.ShouldBe(DomainErrorCodes.WhereNowNotAllowed);
        listing.Edit(EditOf(false, null, null), _later);
        listing.WhereNow.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-4/S12")]
    public void Edit_FoundLeftWithoutAPhoto_NeedsOneBeforeItCanBeSaved()
    {
        var listing = ListingBuilder.Created(photos: 1);
        var photoId = listing.Photos[0].Id;

        var failure = Should.Throw<DomainException>(() => listing.Edit(EditOf(false, WhereNowKind.WithFinder, null) with { RemovePhotoIds = [photoId] }, _later));

        failure.Code.ShouldBe(DomainErrorCodes.PhotosFoundNeedsOne);
        listing.Edit(EditOf(false, WhereNowKind.WithFinder, null, added: 1) with { RemovePhotoIds = [photoId] }, _later);
        listing.Photos.Count.ShouldBe(1);
    }
}
