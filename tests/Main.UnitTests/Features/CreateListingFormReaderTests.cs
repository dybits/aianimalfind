using Main.Api.Features.Listings;
using Main.Api.Hosting;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http;

namespace Main.UnitTests.Features;

/// <summary>Reading the multipart form: exact field names, unknown fields ignored, a bad value becomes a code and is never echoed.</summary>
public sealed class CreateListingFormReaderTests
{
    private static readonly CurrentUser _user = new(ListingBuilder.AuthorId, "anna@example.com");

    private static async Task<CreateListingFormReader.FormReadResult> ReadAsync(Action<Dictionary<string, string>>? change = null, int photos = 0, string? otherFileField = null)
    {
        var fields = MultipartRequest.ValidFields();
        change?.Invoke(fields);
        var context = await MultipartRequest.BuildAsync(fields, photos, otherFileField);
        var form = await context.Request.ReadFormAsync(TestContext.Current.CancellationToken);
        return CreateListingFormReader.Read(form, _user);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public async Task Read_AValidForm_BecomesACommandWithTheTokenUserAndEmail()
    {
        var result = await ReadAsync(photos: 2);

        var command = result.Command.ShouldNotBeNull();
        result.Errors.ShouldBeEmpty();
        command.UserId.ShouldBe(ListingBuilder.AuthorId);
        command.Email.ShouldBe("anna@example.com");
        command.Type.ShouldBe(ListingType.Found);
        command.Species.ShouldBe(Species.Cat);
        command.OccurredOn.ShouldBe(new DateOnly(2026, 10, 14));
        command.AreaText.ShouldBe("Vilnius, Antakalnis");
        (command.Latitude, command.Longitude, command.RadiusMetres).ShouldBe((54.7234, 25.3321, 500));
        command.Description.ShouldBe("Friendly grey cat");
        command.Size.ShouldBe(AnimalSize.Small);
        command.Collar.ShouldBe(CollarInfo.Unknown);
        command.SightingOnly.ShouldBeFalse();
        command.Photos.Count.ShouldBe(2);
        command.Photos.ShouldAllBe(photo => photo.Length > 0);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    public async Task Read_PhotoStreams_AreOpenedOnDemandAndAreReadable()
    {
        var command = (await ReadAsync(photos: 1)).Command.ShouldNotBeNull();

        await using var stream = command.Photos[0].Open();

        stream.CanRead.ShouldBeTrue();
        stream.Length.ShouldBe(command.Photos[0].Length);
    }

    [Fact]
    public async Task Read_OnlyFilesInTheFieldPhotosAreTaken_AndUnknownFieldsAreIgnored()
    {
        var result = await ReadAsync(fields => fields["isAdmin"] = "true", photos: 1, otherFileField: "attachment");

        result.Command.ShouldNotBeNull().Photos.Count.ShouldBe(1);
        result.Errors.ShouldBeEmpty();
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S5")]
    [InlineData("type", "type.required")]
    [InlineData("species", "species.required")]
    [InlineData("occurredOn", "occurredOn.required")]
    [InlineData("latitude", "latitude.required")]
    [InlineData("longitude", "longitude.required")]
    [InlineData("radiusMetres", "radiusMetres.required")]
    public async Task Read_MissingRequiredField_IsACodeForThatField(string field, string code)
    {
        var result = await ReadAsync(fields => fields.Remove(field));

        result.Command.ShouldBeNull();
        result.Errors[field].ShouldBe([code]);
    }

    [Theory]
    [Trait("AC", "FEAT-005/US-1/S5")]
    [InlineData("type", "7", "type.invalid")]
    [InlineData("type", "Stolen", "type.invalid")]
    [InlineData("species", "Dragon", "species.invalid")]
    [InlineData("species", "-1", "species.invalid")]
    [InlineData("size", "Huge", "size.invalid")]
    [InlineData("collar", "Maybe", "collar.invalid")]
    [InlineData("occurredOn", "14.10.2026", "occurredOn.invalid")]
    [InlineData("occurredOn", "2026-13-40", "occurredOn.invalid")]
    [InlineData("occurredOn", "2026-10-14T10:00:00", "occurredOn.invalid")]
    [InlineData("latitude", "54,7234", "latitude.invalid")]
    [InlineData("latitude", "north", "latitude.invalid")]
    [InlineData("latitude", "NaN", "latitude.invalid")]
    [InlineData("longitude", "Infinity", "longitude.invalid")]
    [InlineData("radiusMetres", "5.5", "radiusMetres.invalid")]
    [InlineData("radiusMetres", "lots", "radiusMetres.invalid")]
    [InlineData("sightingOnly", "maybe", "sightingOnly.invalid")]
    public async Task Read_UnparsableValue_IsACodeAndTheValueIsNeverEchoed(string field, string value, string code)
    {
        var result = await ReadAsync(fields => fields[field] = value);

        result.Command.ShouldBeNull();
        result.Errors[field].ShouldBe([code]);
        result.Errors.Values.SelectMany(codes => codes).ShouldAllBe(c => !c.Contains(value, StringComparison.OrdinalIgnoreCase) || c == code);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S5")]
    public async Task Read_SeveralBadFields_AreAllReported()
    {
        var result = await ReadAsync(fields =>
        {
            fields["type"] = "x";
            fields["latitude"] = "y";
            fields.Remove("species");
        });

        result.Errors.Keys.ShouldBe(["type", "species", "latitude"], ignoreOrder: true);
    }

    [Theory]
    [InlineData("type", "found", ListingType.Found)]
    [InlineData("type", "LOST", ListingType.Lost)]
    [InlineData("type", " Found ", ListingType.Found)]
    public async Task Read_EnumNamesAreCaseInsensitiveAndTrimmed(string field, string value, ListingType expected)
    {
        var result = await ReadAsync(fields => fields[field] = value);

        result.Command.ShouldNotBeNull().Type.ShouldBe(expected);
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("on", true)]
    [InlineData("1", true)]
    [InlineData("TRUE", true)]
    [InlineData("false", false)]
    [InlineData("off", false)]
    [InlineData("0", false)]
    [InlineData("", false)]
    public async Task Read_SightingOnlyFlag(string value, bool expected)
    {
        var result = await ReadAsync(fields => fields["sightingOnly"] = value);

        result.Command.ShouldNotBeNull().SightingOnly.ShouldBe(expected);
    }

    [Fact]
    public async Task Read_OptionalFieldsMissing_AreNullOrDefault()
    {
        var result = await ReadAsync(fields =>
        {
            fields.Remove("description");
            fields.Remove("breed");
            fields.Remove("colour");
            fields.Remove("size");
            fields.Remove("collar");
            fields.Remove("sightingOnly");
        });

        var command = result.Command.ShouldNotBeNull();
        command.Description.ShouldBeNull();
        command.Breed.ShouldBeNull();
        command.Size.ShouldBeNull();
        command.Collar.ShouldBe(CollarInfo.Unknown);
        command.SightingOnly.ShouldBeFalse();
    }

    [Fact]
    public async Task Read_MissingAreaText_BecomesEmptySoTheValidatorReportsItsLengthRule()
    {
        var result = await ReadAsync(fields => fields.Remove("areaText"));

        result.Command.ShouldNotBeNull().AreaText.ShouldBe(string.Empty);
    }

    [Fact]
    public async Task Read_NullArguments_Throw()
    {
        var context = await MultipartRequest.BuildAsync(MultipartRequest.ValidFields());
        var form = await context.Request.ReadFormAsync(TestContext.Current.CancellationToken);

        Should.Throw<ArgumentNullException>(() => CreateListingFormReader.Read(null!, _user));
        Should.Throw<ArgumentNullException>(() => CreateListingFormReader.Read(form, null!));
    }
}
