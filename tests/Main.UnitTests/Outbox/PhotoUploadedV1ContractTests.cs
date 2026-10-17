using System.Reflection;
using System.Text.Json;
using AIAnimalFind.Contracts.Photos;

namespace Main.UnitTests.Outbox;

/// <summary>
/// The approved JSON of <c>PhotoUploadedV1</c>: a property that is renamed, retyped, added or removed fails this test, because the
/// later consumer (AiAnalysis) reads exactly this shape (a new property is a new contract version).
/// </summary>
public sealed class PhotoUploadedV1ContractTests
{
    private const string ApprovedJson =
        """
        {"messageId":"01993f6c-8f1e-7a00-8000-000000000001","occurredAt":"2026-10-14T12:00:00+00:00","listingId":"11111111-2222-3333-4444-555555555555","photoId":"00000000-0000-0000-0000-000000000001","blobName":"listings/11111111222233334444555555555555/00000000000000000000000000000001/full.jpg","listingType":"Found","species":"Cat","location":{"latitude":54.7234,"longitude":25.3321},"occurredOn":"2026-10-14","traits":{"size":"Small","colour":"Grey","breed":"Domestic shorthair","collar":"Unknown","hasChip":true}}
        """;

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    private static PhotoUploadedV1 Sample() => new(
        Guid.Parse("01993f6c-8f1e-7a00-8000-000000000001"),
        new DateTimeOffset(2026, 10, 14, 12, 0, 0, TimeSpan.Zero),
        Guid.Parse("11111111-2222-3333-4444-555555555555"),
        Guid.Parse("00000000-0000-0000-0000-000000000001"),
        "listings/11111111222233334444555555555555/00000000000000000000000000000001/full.jpg",
        "Found",
        "Cat",
        new GeoPointV1(54.7234, 25.3321),
        new DateOnly(2026, 10, 14),
        new ListingTraitsV1("Small", "Grey", "Domestic shorthair", "Unknown", HasChip: true));

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    [Trait("AC", "FEAT-005/BR-12")]
    public void Serialize_MatchesTheApprovedSnapshot()
    {
        JsonSerializer.Serialize(Sample(), _json).ShouldBe(ApprovedJson);
    }

    [Fact]
    [Trait("AC", "FEAT-005/BR-12")]
    public void Deserialize_ApprovedSnapshot_RoundTrips()
    {
        JsonSerializer.Deserialize<PhotoUploadedV1>(ApprovedJson, _json).ShouldBe(Sample());
    }

    [Fact]
    [Trait("AC", "FEAT-005/BR-12")]
    public void TheContract_HasNoPersonalOrPrivateFields()
    {
        var names = ContractTypes()
            .SelectMany(type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            .Select(property => property.Name)
            .ToList();

        foreach (var forbidden in new[] { "Author", "Email", "Phone", "Contact", "ChipNumber", "Description", "Comment", "Reason", "User" })
        {
            names.ShouldNotContain(name => name.Contains(forbidden, StringComparison.OrdinalIgnoreCase), forbidden);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-005/BR-12")]
    public void TheContract_ExposesExactlyTheDocumentedProperties()
    {
        typeof(PhotoUploadedV1).GetProperties().Select(property => property.Name).ShouldBe(
            ["MessageId", "OccurredAt", "ListingId", "PhotoId", "BlobName", "ListingType", "Species", "Location", "OccurredOn", "Traits"]);
        typeof(GeoPointV1).GetProperties().Select(property => property.Name).ShouldBe(["Latitude", "Longitude"]);
        typeof(ListingTraitsV1).GetProperties().Select(property => property.Name).ShouldBe(["Size", "Colour", "Breed", "Collar", "HasChip"]);
    }

    [Fact]
    public void TheContract_TypeNamesCarryTheVersionSuffix()
    {
        typeof(PhotoUploadedV1).Name.ShouldEndWith("V1");
        typeof(GeoPointV1).Name.ShouldEndWith("V1");
        typeof(ListingTraitsV1).Name.ShouldEndWith("V1");
    }

    private static IEnumerable<Type> ContractTypes() => [typeof(PhotoUploadedV1), typeof(GeoPointV1), typeof(ListingTraitsV1)];
}
