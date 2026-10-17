using Main.Application.Listings.Search;
using Main.Domain.Listings;

namespace Main.UnitTests.Application;

/// <summary>Every boundary of the search parameters (US-4/S6): the answer is a code per field, never the value.</summary>
public sealed class SearchListingsValidatorTests
{
    private static readonly SearchListingsValidator _validator = new();

    private static string[] Codes(SearchListingsQuery query, string field)
    {
        var result = _validator.Validate(query);
        return [.. result.Errors.Where(e => e.PropertyName == field).Select(e => e.ErrorMessage)];
    }

    private static SearchListingsQuery Origin(double? lat = 54.7, double? lon = 25.3, double? radius = 5) =>
        new(Latitude: lat, Longitude: lon, RadiusKm: radius);

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S1")]
    public void Defaults_AreValid_PageOneSizeTwenty()
    {
        var query = new SearchListingsQuery();

        _validator.Validate(query).IsValid.ShouldBeTrue();
        (query.Page, query.PageSize, query.Sort).ShouldBe((1, 20, SearchSort.Newest));
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-4/S6")]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void Page_IsOneToHundred(int page, bool valid)
    {
        Codes(new SearchListingsQuery(Page: page), "page").Length.ShouldBe(valid ? 0 : 1);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-4/S6")]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(50, true)]
    [InlineData(51, false)]
    [InlineData(500, false)]
    public void PageSize_IsOneToFifty(int size, bool valid)
    {
        Codes(new SearchListingsQuery(PageSize: size), "pageSize").Length.ShouldBe(valid ? 0 : 1);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-4/S6")]
    [InlineData(0.5, false)]
    [InlineData(0.99, false)]
    [InlineData(1, true)]
    [InlineData(100, true)]
    [InlineData(101, false)]
    [InlineData(double.NaN, false)]
    [InlineData(double.PositiveInfinity, false)]
    public void RadiusKm_IsOneToHundred(double radius, bool valid)
    {
        Codes(Origin(radius: radius), "radiusKm").Length.ShouldBe(valid ? 0 : 1);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-4/S6")]
    [InlineData(null, 25.3, 5.0)]
    [InlineData(54.7, null, 5.0)]
    [InlineData(54.7, 25.3, null)]
    [InlineData(54.7, null, null)]
    public void Origin_PartialIsRejected(double? lat, double? lon, double? radius)
    {
        Codes(Origin(lat, lon, radius), "lat").ShouldContain("origin.incomplete");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S2")]
    public void Origin_AllThree_OrNone_IsValid()
    {
        _validator.Validate(Origin()).IsValid.ShouldBeTrue();
        _validator.Validate(new SearchListingsQuery()).IsValid.ShouldBeTrue();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-4/S6")]
    [InlineData(-90.1, "lat")]
    [InlineData(90.1, "lat")]
    [InlineData(double.NaN, "lat")]
    public void Latitude_OutOfRange_IsRejected(double lat, string field)
    {
        Codes(Origin(lat: lat), field).ShouldContain("lat.out-of-range");
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-4/S6")]
    [InlineData(-180.1)]
    [InlineData(180.1)]
    public void Longitude_OutOfRange_IsRejected(double lon)
    {
        Codes(Origin(lon: lon), "lon").ShouldContain("lon.out-of-range");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S6")]
    public void Origin_AtTheExtremes_IsValid()
    {
        _validator.Validate(Origin(-90, -180, 1)).IsValid.ShouldBeTrue();
        _validator.Validate(Origin(90, 180, 100)).IsValid.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S6")]
    public void Sort_Distance_NeedsAnOrigin()
    {
        Codes(new SearchListingsQuery(Sort: SearchSort.Distance), "sort").ShouldBe(["sort.needs-origin"]);
        _validator.Validate(Origin() with { Sort = SearchSort.Distance }).IsValid.ShouldBeTrue();
        _validator.Validate(new SearchListingsQuery(Sort: SearchSort.Newest)).IsValid.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S6")]
    public void UnknownEnumValues_AreRejected()
    {
        Codes(new SearchListingsQuery(Species: (Species)99), "species").ShouldBe(["species.invalid"]);
        Codes(new SearchListingsQuery(Type: (ListingType)0), "type").ShouldBe(["type.invalid"]);
        Codes(new SearchListingsQuery(Sort: (SearchSort)7), "sort").ShouldBe(["sort.invalid"]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S3")]
    public void DateRange_FromAfterTo_IsRejected_EqualIsFine()
    {
        var day = new DateOnly(2026, 10, 10);

        Codes(new SearchListingsQuery(From: day.AddDays(1), To: day), "to").ShouldBe(["to.before-from"]);
        _validator.Validate(new SearchListingsQuery(From: day, To: day)).IsValid.ShouldBeTrue();
        _validator.Validate(new SearchListingsQuery(From: day)).IsValid.ShouldBeTrue();
        _validator.Validate(new SearchListingsQuery(To: day)).IsValid.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S6")]
    public void Text_Is100CharactersAtMost()
    {
        _validator.Validate(new SearchListingsQuery(Text: new string('a', 100))).IsValid.ShouldBeTrue();
        Codes(new SearchListingsQuery(Text: new string('a', 101)), "q").ShouldBe(["q.too-long"]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S6")]
    public void Text_IsFiveWordsAtMost()
    {
        _validator.Validate(new SearchListingsQuery(Text: "a b c d e")).IsValid.ShouldBeTrue();
        Codes(new SearchListingsQuery(Text: "a b c d e f"), "q").ShouldBe(["q.too-many-words"]);
        _validator.Validate(new SearchListingsQuery(Text: "  a   a  A  ")).IsValid.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S6")]
    public void Words_AreDistinctAndSplitOnWhiteSpace()
    {
        new SearchListingsQuery(Text: "grey\tCat  grey cat").Words().ShouldBe(["grey", "Cat"]);
        new SearchListingsQuery(Text: "   ").Words().ShouldBeEmpty();
        new SearchListingsQuery().Words().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-4/S6")]
    public void Messages_AreCodesAndNeverEchoTheValue()
    {
        var result = _validator.Validate(new SearchListingsQuery(Text: new string('Z', 101), PageSize: 500));

        result.Errors.ShouldAllBe(error => !error.ErrorMessage.Contains("ZZZ", StringComparison.Ordinal) && !error.ErrorMessage.Contains("500", StringComparison.Ordinal));
    }
}
