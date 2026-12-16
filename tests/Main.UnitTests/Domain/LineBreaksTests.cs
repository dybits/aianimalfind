using Main.Api.Features.Listings;
using Main.Api.Hosting;
using Main.Domain;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;

namespace Main.UnitTests.Domain;

/// <summary>FEAT-035, D4: one line-break rule (CRLF and CR become LF) in the aggregate and in the form readers of create and edit, so other API clients get it too.</summary>
public sealed class LineBreaksTests
{
    [Theory]
    [Trait("AC", "FEAT-035/US-3")]
    [InlineData("a\r\nb", "a\nb")]
    [InlineData("a\rb", "a\nb")]
    [InlineData("a\r\rb", "a\n\nb")]
    [InlineData("a\r\r\nb", "a\n\nb")]
    [InlineData("a\n\rb", "a\n\nb")]
    [InlineData("a\nb", "a\nb")]
    [InlineData("", "")]
    public void ToLf_CrlfThenLoneCr(string text, string expected) => LineBreaks.ToLf(text).ShouldBe(expected);

    [Fact]
    [Trait("AC", "FEAT-035/US-3")]
    public void ToLf_NullStaysNull_AndOtherSeparatorsAreLeftForTheUnsafeTextCheck()
    {
        LineBreaks.ToLf(null).ShouldBeNull();
        LineBreaks.ToLf("a\u0085b\u2028c\u2029d").ShouldBe("a\u0085b\u2028c\u2029d");

        var unsafeText = () => Listing.Create(ListingBuilder.New(description: "bad\u0085text"), ListingBuilder.Now);
        Should.Throw<DomainException>(unsafeText).Code.ShouldBe(DomainErrorCodes.DescriptionUnsafe);
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-3")]
    public void Create_StoresLf_AndOneThousandNineHundredNinetyWithTwentyBreaksPasses_TwoThousandAndOneFails()
    {
        var breaks = string.Concat(Enumerable.Repeat("x\r\n", 20));

        var listing = Listing.Create(ListingBuilder.New(description: breaks + new string('y', 1950)), ListingBuilder.Now);

        listing.Description.ShouldNotContain("\r");
        listing.Description.Length.ShouldBe(1990);

        var tooLong = () => Listing.Create(ListingBuilder.New(description: breaks + new string('y', 1961)), ListingBuilder.Now);
        Should.Throw<DomainException>(tooLong).Code.ShouldBe(DomainErrorCodes.DescriptionTooLong);
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-3")]
    public async Task TheCreateReader_GivesTheCommandAnLfDescription()
    {
        var fields = MultipartRequest.ValidFields();
        fields["description"] = "one\r\ntwo\rthree";
        var context = await MultipartRequest.BuildAsync(fields, 0, null);
        var form = await context.Request.ReadFormAsync(TestContext.Current.CancellationToken);

        var result = CreateListingFormReader.Read(form, new CurrentUser(ListingBuilder.AuthorId, "anna@example.com"));

        result.Command.ShouldNotBeNull().Description.ShouldBe("one\ntwo\nthree");
    }

    [Fact]
    [Trait("AC", "FEAT-035/US-3")]
    public async Task TheEditReader_GivesTheCommandAnLfDescription()
    {
        var fields = new Dictionary<string, string>
        {
            ["version"] = Convert.ToBase64String(ManageListingFixture.Version),
            ["occurredOn"] = "2026-10-14",
            ["areaText"] = "Vilnius, Zverynas",
            ["latitude"] = "54.7234",
            ["longitude"] = "25.3321",
            ["radiusMetres"] = "600",
            ["description"] = "one\r\ntwo\rthree",
        };
        var context = await MultipartRequest.BuildAsync(fields, repeated: []);
        var form = await context.Request.ReadFormAsync(TestContext.Current.CancellationToken);

        var result = EditListingFormReader.Read(form, ListingBuilder.ListingId, new CurrentUser(ListingBuilder.AuthorId, "anna@example.com"));

        result.Command.ShouldNotBeNull().Description.ShouldBe("one\ntwo\nthree");
    }
}
