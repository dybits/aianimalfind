using Main.Domain;
using Main.Domain.Authors;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;

namespace Main.UnitTests.Domain;

public sealed class ValueObjectTests
{
    [Theory]
    [Trait("AC", "FEAT-005/US-1/S5")]
    [InlineData(49, false)]
    [InlineData(50, true)]
    [InlineData(10_000, true)]
    [InlineData(10_001, false)]
    public void Radius_Boundaries(int metres, bool valid)
    {
        if (valid)
        {
            Radius.Create(metres).Metres.ShouldBe(metres);
        }
        else
        {
            Should.Throw<DomainException>(() => Radius.Create(metres)).Code.ShouldBe(DomainErrorCodes.RadiusOutOfRange);
        }
    }

    [Theory]
    [InlineData(50, 300)]
    [InlineData(300, 300)]
    [InlineData(500, 500)]
    public void Radius_PublicRadius_IsNeverBelowTheGrid(int metres, int expected)
    {
        Radius.Create(metres).PublicMetres.ShouldBe(expected);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void AreaText_Boundaries(int length, bool valid)
    {
        var text = new string('a', length);

        if (valid)
        {
            AreaText.Create(text).Value.ShouldBe(text);
        }
        else
        {
            Should.Throw<DomainException>(() => AreaText.Create(text)).Code.ShouldBe(DomainErrorCodes.AreaTextLength);
        }
    }

    [Fact]
    public void AreaText_IsTrimmedBeforeTheLengthIsChecked()
    {
        AreaText.Create("  abc  ").Value.ShouldBe("abc");
        Should.Throw<DomainException>(() => AreaText.Create("  ab  "));
        Should.Throw<DomainException>(() => AreaText.Create(null));
    }

    [Theory]
    [InlineData("Vilnius, Antakalnis", "Antakalnis")]
    [InlineData("Antakalnis", "Antakalnis")]
    [InlineData("Park,", "Park")]
    public void AreaText_LastSegment(string text, string expected)
    {
        AreaText.Create(text).LastSegment.ShouldBe(expected);
    }

    [Theory]
    [InlineData(23, true)]
    [InlineData(24, false)]
    public void ChipNumber_LengthBoundary(int length, bool valid)
    {
        var text = new string('9', length);

        if (valid)
        {
            ChipNumber.Normalize(text).ShouldBe(text);
        }
        else
        {
            Should.Throw<DomainException>(() => ChipNumber.Normalize(text)).Code.ShouldBe(DomainErrorCodes.ChipNumberInvalid);
        }
    }

    [Theory]
    [InlineData("98-51")]
    [InlineData("98 51")]
    [InlineData("98_51")]
    [InlineData("98é51")]
    public void ChipNumber_OnlyAsciiLettersAndDigits(string input)
    {
        Should.Throw<DomainException>(() => ChipNumber.Normalize(input)).Code.ShouldBe(DomainErrorCodes.ChipNumberInvalid);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ChipNumber_Empty_MeansNoChip(string? input)
    {
        ChipNumber.Normalize(input).ShouldBeNull();
    }

    [Theory]
    [InlineData(-90.0, 0.0, true)]
    [InlineData(90.0, 0.0, true)]
    [InlineData(90.000001, 0.0, false)]
    [InlineData(-90.000001, 0.0, false)]
    [InlineData(0.0, 180.0, true)]
    [InlineData(0.0, -180.0, true)]
    [InlineData(0.0, 180.000001, false)]
    [InlineData(0.0, -180.000001, false)]
    [InlineData(54.123456, 25.654321, true)]
    [InlineData(54.1234567, 25.654321, false)]
    [InlineData(54.123456, 25.6543217, false)]
    public void GeoPoint_RangesAndPrecision(double latitude, double longitude, bool valid)
    {
        GeoPoint.TryCreate(latitude, longitude, out var point, out var field, out var code).ShouldBe(valid);

        if (valid)
        {
            point.Latitude.ShouldBe(latitude);
            point.Longitude.ShouldBe(longitude);
            field.ShouldBeNull();
            code.ShouldBeNull();
        }
        else
        {
            point.ShouldBe(default);
            field.ShouldNotBeNull();
            code.ShouldNotBeNull();
            Should.Throw<DomainException>(() => GeoPoint.Create(latitude, longitude)).Code.ShouldBe(code);
        }
    }

    [Theory]
    [InlineData(double.NaN, 0.0, "latitude", DomainErrorCodes.LatitudeOutOfRange)]
    [InlineData(0.0, double.NaN, "longitude", DomainErrorCodes.LongitudeOutOfRange)]
    [InlineData(double.PositiveInfinity, 0.0, "latitude", DomainErrorCodes.LatitudeOutOfRange)]
    [InlineData(91.0, 0.0, "latitude", DomainErrorCodes.LatitudeOutOfRange)]
    [InlineData(0.0, 181.0, "longitude", DomainErrorCodes.LongitudeOutOfRange)]
    [InlineData(1.0000001, 0.0, "latitude", DomainErrorCodes.LatitudePrecision)]
    [InlineData(0.0, 1.0000001, "longitude", DomainErrorCodes.LongitudePrecision)]
    public void GeoPoint_Violations_NameTheFieldAndCode(double latitude, double longitude, string field, string code)
    {
        var failure = Should.Throw<DomainException>(() => GeoPoint.Create(latitude, longitude));

        failure.Field.ShouldBe(field);
        failure.Code.ShouldBe(code);
    }

    [Fact]
    public void GeoPoint_ToString_UsesTheInvariantCulture()
    {
        GeoPoint.Create(54.7234, 25.3321).ToString().ShouldBe("54.7234,25.3321");
    }

    [Fact]
    public void DomainException_DefaultsAndMessages_AreFixedTexts()
    {
        new DomainException().Code.ShouldBe("listing.invalid");
        new DomainException("m").Message.ShouldBe("m");
        new DomainException("m", new InvalidOperationException()).InnerException.ShouldNotBeNull();
        new DomainException("photos", DomainErrorCodes.PhotosTooMany).Message.ShouldBe("The listing rule 'photos.too-many' was violated.");
    }

    [Fact]
    public void Author_CreateAndRefresh_TrimAndTrackTime()
    {
        var author = Author.Create(ListingBuilder.AuthorId, " anna@example.com ", ListingBuilder.Now);

        author.UserId.ShouldBe(ListingBuilder.AuthorId);
        author.Email.ShouldBe("anna@example.com");
        author.FirstSeenAt.ShouldBe(ListingBuilder.Now);

        author.Refresh("anna.k@example.com", ListingBuilder.Now.AddDays(1));

        author.Email.ShouldBe("anna.k@example.com");
        author.FirstSeenAt.ShouldBe(ListingBuilder.Now);
        author.UpdatedAt.ShouldBe(ListingBuilder.Now.AddDays(1));
    }

    [Fact]
    public void Author_InvalidInput_IsRejected()
    {
        Should.Throw<ArgumentException>(() => Author.Create(Guid.Empty, "a@example.com", ListingBuilder.Now));
        Should.Throw<ArgumentException>(() => Author.Create(ListingBuilder.AuthorId, " ", ListingBuilder.Now));
        Should.Throw<ArgumentException>(() => Author.Create(ListingBuilder.AuthorId, new string('a', 250) + "@x.com", ListingBuilder.Now));
    }
}
