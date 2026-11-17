using Main.Domain;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;

namespace Main.UnitTests.Domain;

public sealed class ListingCreateTests
{
    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public void Create_FoundWithTwoPhotos_IsActiveWithPhotosInOrderAndTitle()
    {
        var listing = Listing.Create(ListingBuilder.New(ListingType.Found, photos: 2), ListingBuilder.Now);

        listing.Status.ShouldBe(ListingStatus.Active);
        listing.IsDeleted.ShouldBeFalse();
        listing.Title.ShouldBe("Found cat - Antakalnis");
        listing.AreaText.ShouldBe("Vilnius, Antakalnis");
        listing.Photos.Select(photo => photo.Position).ShouldBe([0, 1]);
        listing.Photos.ShouldAllBe(photo => photo.ListingId == ListingBuilder.ListingId);
        listing.CreatedAt.ShouldBe(ListingBuilder.Now);
        listing.UpdatedAt.ShouldBe(ListingBuilder.Now);
        listing.ShowEmail.ShouldBeFalse();
        listing.ContactPhone.ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    [Trait("AC", "FEAT-005/BR-4")]
    public void Create_ComputesThePublicLocationFromTheExactPoint()
    {
        var listing = ListingBuilder.Created();

        listing.PublicLocation.ShouldBe(LocationFuzzer.Snap(listing.Location));
        listing.PublicLocation.ShouldNotBe(listing.Location);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S2")]
    public void Create_LostWithoutPhotos_IsAllowed()
    {
        var listing = Listing.Create(ListingBuilder.New(ListingType.Lost, photos: 0, species: Species.Dog, radius: 1000), ListingBuilder.Now);

        listing.Status.ShouldBe(ListingStatus.Active);
        listing.Photos.ShouldBeEmpty();
        listing.Title.ShouldBe("Lost dog - Antakalnis");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S3")]
    [Trait("AC", "FEAT-005/BR-8")]
    public void Create_FoundWithoutPhotos_IsRejectedWithTheFoundNeedsOneCode()
    {
        var failure = Should.Throw<DomainException>(() => Listing.Create(ListingBuilder.New(ListingType.Found, photos: 0), ListingBuilder.Now));

        failure.Field.ShouldBe("photos");
        failure.Code.ShouldBe(DomainErrorCodes.PhotosFoundNeedsOne);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S4")]
    [InlineData(5, true)]
    [InlineData(6, false)]
    public void Create_PhotoCountBoundary_FiveIsAllowedSixIsNot(int photos, bool allowed)
    {
        var create = () => Listing.Create(ListingBuilder.New(photos: photos), ListingBuilder.Now);

        if (allowed)
        {
            create().Photos.Count.ShouldBe(photos);
        }
        else
        {
            Should.Throw<DomainException>(create).Code.ShouldBe(DomainErrorCodes.PhotosTooMany);
        }
    }

    [Fact]
    public void Create_UsesTheConfiguredPhotoLimit()
    {
        var failure = Should.Throw<DomainException>(() => Listing.Create(ListingBuilder.New(photos: 3), ListingBuilder.Now, maxPhotos: 2));

        failure.Code.ShouldBe(DomainErrorCodes.PhotosTooMany);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S5")]
    [InlineData(49, false)]
    [InlineData(50, true)]
    [InlineData(10_000, true)]
    [InlineData(10_001, false)]
    public void Create_RadiusBoundaries_AreFiftyToTenThousand(int radius, bool allowed)
    {
        var create = () => Listing.Create(ListingBuilder.New(radius: radius), ListingBuilder.Now);

        if (allowed)
        {
            create().RadiusMetres.ShouldBe(radius);
        }
        else
        {
            Should.Throw<DomainException>(create).Code.ShouldBe(DomainErrorCodes.RadiusOutOfRange);
        }
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S5")]
    [InlineData(2000, true)]
    [InlineData(2001, false)]
    public void Create_DescriptionBoundary_TwoThousandCharacters(int length, bool allowed)
    {
        var create = () => Listing.Create(ListingBuilder.New(description: new string('a', length)), ListingBuilder.Now);

        if (allowed)
        {
            create().Description.Length.ShouldBe(length);
        }
        else
        {
            Should.Throw<DomainException>(create).Code.ShouldBe(DomainErrorCodes.DescriptionTooLong);
        }
    }

    [Fact]
    public void Create_SightingOnlyOnLost_IsRejected()
    {
        var failure = Should.Throw<DomainException>(() =>
            Listing.Create(ListingBuilder.New(ListingType.Lost, photos: 0, sightingOnly: true), ListingBuilder.Now));

        failure.Code.ShouldBe(DomainErrorCodes.SightingOnlyNotFound);
    }

    [Fact]
    public void Create_SightingOnlyOnFound_IsKept()
    {
        Listing.Create(ListingBuilder.New(sightingOnly: true), ListingBuilder.Now).SightingOnly.ShouldBeTrue();
    }

    [Fact]
    public void Create_BreedAndColourTooLong_AreRejected()
    {
        var data = ListingBuilder.New() with { Breed = new string('b', 61) };
        Should.Throw<DomainException>(() => Listing.Create(data, ListingBuilder.Now)).Code.ShouldBe(DomainErrorCodes.BreedTooLong);

        data = ListingBuilder.New() with { Colour = new string('c', 101) };
        Should.Throw<DomainException>(() => Listing.Create(data, ListingBuilder.Now)).Code.ShouldBe(DomainErrorCodes.ColourTooLong);
    }

    [Fact]
    public void Create_BlankOptionalTexts_BecomeNullAndDescriptionBecomesEmpty()
    {
        var data = ListingBuilder.New(description: "   ") with { Breed = "  ", Colour = "" };

        var listing = Listing.Create(data, ListingBuilder.Now);

        listing.Description.ShouldBe(string.Empty);
        listing.Breed.ShouldBeNull();
        listing.Colour.ShouldBeNull();
    }

    [Fact]
    public void Create_ChipNumber_IsTrimmedAndValidated()
    {
        Listing.Create(ListingBuilder.New(chip: " 985112345678901 "), ListingBuilder.Now).ChipNumber.ShouldBe("985112345678901");
        Listing.Create(ListingBuilder.New(chip: "  "), ListingBuilder.Now).ChipNumber.ShouldBeNull();
        Should.Throw<DomainException>(() => Listing.Create(ListingBuilder.New(chip: "98_5112"), ListingBuilder.Now))
            .Code.ShouldBe(DomainErrorCodes.ChipNumberCharacters);
    }

    [Fact]
    public void Create_AreaTextTooShort_IsRejected()
    {
        Should.Throw<DomainException>(() => Listing.Create(ListingBuilder.New(area: " ab "), ListingBuilder.Now))
            .Code.ShouldBe(DomainErrorCodes.AreaTextLength);
    }

    [Fact]
    public void Create_NullArguments_Throw()
    {
        Should.Throw<ArgumentNullException>(() => Listing.Create(null!, ListingBuilder.Now));
    }
}
