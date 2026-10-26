using System.Globalization;
using AIAnimalFind.Web.Hosting;
using AIAnimalFind.Web.Main;
using AIAnimalFind.Web.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Template;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace AIAnimalFind.Web.UnitTests.Main;

/// <summary>QA edge cases of the Web side of PR 1: form input boundaries, the photo proxy route, the upload gate.</summary>
public sealed class ListingEdgeCaseTests
{
    private const string Listing = "5f0c2b7e-3a41-4d6f-9c1e-2b8a7d4e6f10";
    private const string Photo = "a3d9e1c4-7b52-4f08-8e63-1c0d5a9b2e47";

    private static ListingFormInput Valid(string type = "Found") => new()
    {
        Type = type,
        Species = "Cat",
        OccurredOn = "2026-10-14",
        AreaText = "Vilnius, Antakalnis",
        Latitude = "54.7234",
        Longitude = "25.3321",
        RadiusMetres = "500",
        WhereNow = type == "Found" ? "WithFinder" : null,
    };

    private static ListingFormErrors Check(ListingFormInput input, DateTimeOffset? now = null, params long[] photos) =>
        new ListingInputValidator(new FakeTimeProvider(now ?? new DateTimeOffset(2026, 10, 14, 12, 0, 0, TimeSpan.Zero))).Validate(input, photos);

    // ------------------------------------------------------------------ form input

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S5")]
    [InlineData(" 54.7234 ", " 25.3321 ", true)]
    [InlineData("+54.7234", "+25.3321", true)]
    [InlineData("-0", "-0", true)]
    [InlineData("5.47234e1", "2.53321e1", true)]
    [InlineData("54.7234abc", "25", false)]
    [InlineData("0x10", "25", false)]
    [InlineData("1e400", "25", false)]
    [InlineData("Infinity", "25", false)]
    [InlineData("54.7234", "180.000001", false)]
    [InlineData("-90.0", "-180.0", true)]
    public void Validate_Coordinates_OddNotationsAreEitherCleanlyAcceptedOrRefused(string latitude, string longitude, bool valid)
    {
        var input = Valid("Lost");
        input.Latitude = latitude;
        input.Longitude = longitude;

        Check(input).Any.ShouldBe(!valid);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S5")]
    [InlineData("+500")]
    [InlineData("5 00")]
    [InlineData("1e3")]
    [InlineData("0x1F4")]
    [InlineData("500.0")]
    [InlineData("2147483648")]
    [InlineData("-50")]
    public void Validate_Radius_OnlyPlainAsciiDigitsPass(string radius)
    {
        var input = Valid();
        input.RadiusMetres = radius;

        Check(input).Fields.ShouldContainKey("radiusMetres");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S5")]
    public void Validate_Radius_FullWidthDigitsAreRefused()
    {
        var input = Valid();
        input.RadiusMetres = "１００";

        Check(input).Fields.ShouldContainKey("radiusMetres");
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S5")]
    [InlineData("2026-02-30")]
    [InlineData("2026-1-5")]
    [InlineData("2026/10/14")]
    [InlineData("20261014")]
    [InlineData("2026-10-14T00:00:00")]
    [InlineData("0000-00-00")]
    public void Validate_Date_OnlyIsoFormatPasses(string date)
    {
        var input = Valid();
        input.OccurredOn = date;

        Check(input).Fields.ShouldContainKey("occurredOn");
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S5")]
    [InlineData("2028-03-01T12:00:00+00:00", "2027-03-01", true)]
    [InlineData("2028-03-01T12:00:00+00:00", "2027-02-28", false)]
    [InlineData("2028-02-29T12:00:00+00:00", "2028-02-29", true)]
    [InlineData("2026-10-14T09:59:59+00:00", "2026-10-15", false)]
    [InlineData("2026-10-14T10:00:00+00:00", "2026-10-15", true)]
    public void Validate_Date_LeapDaysAndTheFourteenHourAllowance(string now, string date, bool valid)
    {
        var input = Valid();
        input.OccurredOn = date;

        Check(input, DateTimeOffset.Parse(now, CultureInfo.InvariantCulture)).Fields.ContainsKey("occurredOn").ShouldBe(!valid);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S5")]
    [InlineData("Šiauliai, Žaliakalnis")]
    [InlineData("Київ, Оболонь")]
    [InlineData("東京都渋谷区")]
    [InlineData("שלום עולם")]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("'; DROP TABLE Listings;--")]
    public void Validate_Area_AnyTextOfTheRightLengthIsAccepted_EncodingIsTheRendererJob(string area)
    {
        var input = Valid();
        input.AreaText = area;

        Check(input).Fields.ShouldNotContainKey("areaText");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S5")]
    public void Validate_Area_OfOnlyBlanksIsRefused()
    {
        var input = Valid();
        input.AreaText = "\t \n ";

        Check(input).Fields.ShouldContainKey("areaText");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public void Validate_FivePhotosOfExactlyFiveMegabytes_Pass_AndTheTotalStaysUnderTheThirtyMegabyteGate()
    {
        var five = Enumerable.Repeat(ListingInputValidator.MaxPhotoBytes, 5).ToArray();

        Check(Valid(), null, five).Any.ShouldBeFalse();
        five.Sum().ShouldBeLessThan(ListingInputValidator.MaxRequestBytes);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public void Validate_SevenOversizedPhotos_NeverNamesAPhotoBeyondTheFifth()
    {
        var messages = Check(Valid(), null, Enumerable.Repeat(ListingInputValidator.MaxPhotoBytes + 1, 7).ToArray()).Fields["photos"];

        messages.ShouldContain("You can add up to 5 photos");
        messages.Count(m => m.Contains('6') || m.Contains('7')).ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S4")]
    public void Validate_NegativeAndZeroLengthFiles_AreNotValidImages()
    {
        var messages = Check(Valid(), null, 0, -1).Fields["photos"];

        messages.Length.ShouldBe(2);
        messages.ShouldAllBe(m => m.Contains("valid image", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S7")]
    public void ToFields_NeverSendsWhatTheUserDidNotType_AndTrimsWhatTheyDid()
    {
        var input = Valid("Lost");
        input.SightingOnly = true;
        input.Description = "  ";
        input.AreaText = "  Vilnius  ";

        var fields = input.ToFields();

        fields.ShouldNotContainKey("sightingOnly");
        fields.ShouldNotContainKey("description");
        fields["areaText"].ShouldBe("Vilnius");
        fields.Keys.ShouldNotContain(k => k.Contains("author", StringComparison.OrdinalIgnoreCase) || k.Contains("email", StringComparison.OrdinalIgnoreCase));
    }

    // ------------------------------------------------------------------ photo proxy route

    private static bool RouteMatches(string path)
    {
        var template = TemplateParser.Parse(ListingPhotoProxyEndpoint.Route);
        var matcher = new TemplateMatcher(template, new RouteValueDictionary());
        var values = new RouteValueDictionary();
        if (!matcher.TryMatch(new PathString(path), values))
        {
            return false;
        }

        var resolver = new ServiceCollection().AddRouting().BuildServiceProvider().GetRequiredService<IInlineConstraintResolver>();
        foreach (var parameter in template.Parameters)
        {
            foreach (var policy in parameter.InlineConstraints)
            {
                var constraint = resolver.ResolveConstraint(policy.Constraint)!;
                if (!constraint.Match(new DefaultHttpContext(), new NullRouter(), parameter.Name!, values, RouteDirection.IncomingRequest))
                {
                    return false;
                }
            }
        }

        return true;
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-5/S4")]
    [InlineData($"/listing-photos/{Listing}/{Photo}/thumb", true)]
    [InlineData($"/listing-photos/{Listing}/{Photo}/full", true)]
    [InlineData($"/listing-photos/{Listing}/{Photo}/original", false)]
    [InlineData($"/listing-photos/{Listing}/{Photo}/Thumb", true)]
    [InlineData($"/listing-photos/{Listing}/{Photo}/thumb/extra", false)]
    [InlineData($"/listing-photos/{Listing}/{Photo}/..", false)]
    [InlineData($"/listing-photos/{Listing}/..%2F{Photo}/full", false)]
    [InlineData($"/listing-photos/../{Photo}/full", false)]
    [InlineData($"/listing-photos/{Listing}/not-a-guid/full", false)]
    [InlineData("/listing-photos/1/2/full", false)]
    [InlineData($"/listing-photos/{Listing}/{Photo}/full%0d%0aX-Evil:1", false)]
    public void ProxyRoute_AcceptsOnlyTwoGuidsAndTheTwoSizes_AnyLetterCase(string path, bool matches)
    {
        RouteMatches(path).ShouldBe(matches, path);
    }

    // ------------------------------------------------------------------ upload gate

    [Theory]
    [Trait("AC", "FEAT-005/US-8/S3")]
    [InlineData("PUT", "/listings/new")]
    [InlineData("PATCH", "/listings/new")]
    [InlineData("DELETE", "/listings/new")]
    [InlineData("OPTIONS", "/listings/new")]
    [InlineData("POST", "//listings/new")]
    [InlineData("POST", "/listings//new")]
    [InlineData("POST", "/listings/new ")]
    [InlineData("POST", "/listings/./new")]
    [InlineData("POST", "/my/listings")]
    [InlineData("POST", "/listing-photos/x")]
    [InlineData("POST", "/api/listings")]
    public async Task Gate_OtherMethodsAndLookAlikePaths_NeverGetTheLargeLimit_EvenSignedIn(string method, string path)
    {
        var context = new DefaultHttpContext { User = WebTestContext.User() };
        context.Request.Method = method;
        context.Request.Path = path;
        context.Response.Body = new MemoryStream();
        context.Features.Set<IHttpMaxRequestBodySizeFeature>(new BodyLimit());

        await new UploadBodySizeMiddleware(_ => Task.CompletedTask).InvokeAsync(context);

        context.Features.Get<IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize.ShouldBe(32 * 1024);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-8/S3")]
    public async Task Gate_ChunkedBodyWithoutAnnouncedLength_StillGetsTheBoundedFormOptions()
    {
        var context = new DefaultHttpContext { User = WebTestContext.User() };
        context.Request.Method = "POST";
        context.Request.Path = "/listings/new";
        context.Request.ContentLength = null;
        context.Features.Set<IHttpMaxRequestBodySizeFeature>(new BodyLimit());

        await new UploadBodySizeMiddleware(_ => Task.CompletedTask).InvokeAsync(context);

        context.Features.Get<IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize.ShouldBe(UploadBodySizeMiddleware.MaxBodyBytes);
        context.Features.Get<IFormFeature>().ShouldBeOfType<FormFeature>();
    }

    private sealed class BodyLimit : IHttpMaxRequestBodySizeFeature
    {
        public bool IsReadOnly { get; set; }

        public long? MaxRequestBodySize { get; set; } = 32 * 1024;
    }

    private sealed class NullRouter : IRouter
    {
        public VirtualPathData? GetVirtualPath(VirtualPathContext context) => null;

        public Task RouteAsync(RouteContext context) => Task.CompletedTask;
    }
}
