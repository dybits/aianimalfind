using System.Reflection;
using System.Text.Json;
using AIAnimalFind.Contracts.Ai;
using AIAnimalFind.Contracts.Listings;

namespace Main.UnitTests.Outbox;

/// <summary>The approved JSON of <c>ListingErasedV1</c> (FEAT-010): the AI side reads exactly this shape.</summary>
public sealed class ListingErasedV1ContractTests
{
    private const string ApprovedJson =
        """
        {"messageId":"01993f6c-8f1e-7a00-8000-000000000002","occurredAt":"2026-10-27T10:15:00+00:00","listingId":"11111111-2222-3333-4444-555555555555"}
        """;

    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    private static readonly JsonSerializerOptions _jsonNoNulls = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    private static ListingErasedV1 Sample() => new(
        Guid.Parse("01993f6c-8f1e-7a00-8000-000000000002"),
        new DateTimeOffset(2026, 10, 27, 10, 15, 0, TimeSpan.Zero),
        Guid.Parse("11111111-2222-3333-4444-555555555555"));

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S6")]
    public void Serialize_MatchesTheApprovedSnapshot()
    {
        JsonSerializer.Serialize(Sample(), _json).ShouldBe(ApprovedJson);
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S6")]
    public void Deserialize_ApprovedSnapshot_RoundTrips()
    {
        JsonSerializer.Deserialize<ListingErasedV1>(ApprovedJson, _json).ShouldBe(Sample());
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S6")]
    public void TheContract_ExposesExactlyTheListingId_NoAuthorLocationOrText()
    {
        var names = typeof(ListingErasedV1).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).ToList();
        names.ShouldBe(["MessageId", "OccurredAt", "ListingId"]);
        foreach (var forbidden in new[] { "Author", "User", "Email", "Location", "Latitude", "Longitude", "Description", "Comment" })
        {
            names.ShouldNotContain(name => name.Contains(forbidden, StringComparison.OrdinalIgnoreCase), forbidden);
        }
    }

    [Fact]
    public void TheContract_TypeNameCarriesTheVersionSuffix()
    {
        typeof(ListingErasedV1).Name.ShouldEndWith("V1");
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-1/S2")]
    public void ErasedVersion_IsLongMaxValue_SoNothingCanSupersedeIt()
    {
        ListingStateV1.ErasedVersion.ShouldBe(long.MaxValue);
    }

    [Fact]
    [Trait("AC", "FEAT-026/US-1/S4")]
    public void ErasureTombstone_CarriesOnlyTheFiveMembers_AndTheMaxVersionRoundTrips()
    {
        var tombstone = new ListingStateV1
        {
            SchemaVersion = ListingStateV1.CurrentSchemaVersion,
            ListingId = Guid.Parse("11111111-2222-3333-4444-555555555555"),
            Version = ListingStateV1.ErasedVersion,
            ChangedAt = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero),
            Status = ListingStateV1.DeletedStatus,
        };

        var bytes = JsonSerializer.SerializeToUtf8Bytes(tombstone, AiContractJson.Options);
        using var document = JsonDocument.Parse(bytes);

        document.RootElement.EnumerateObject().Select(p => p.Name).ShouldBe(["schemaVersion", "listingId", "version", "changedAt", "status"], ignoreOrder: true);
        document.RootElement.GetProperty("version").GetInt64().ShouldBe(9223372036854775807);
        JsonSerializer.Deserialize<ListingStateV1>(bytes, AiContractJson.Options)!.Version.ShouldBe(long.MaxValue);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S1")]
    public void PurgedVersion_IsJustBelowTheErasureVersion_SoErasureOutranksIt()
    {
        ListingStateV1.PurgedVersion.ShouldBe(long.MaxValue - 1);
        ListingStateV1.PurgedVersion.ShouldBeLessThan(ListingStateV1.ErasedVersion);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S1")]
    public void PurgeTombstone_Json_HasOnlyIdVersionTimeAndStatus()
    {
        var tombstone = new ListingStateV1
        {
            SchemaVersion = ListingStateV1.CurrentSchemaVersion,
            ListingId = Guid.Parse("11111111-2222-3333-4444-555555555555"),
            Version = ListingStateV1.PurgedVersion,
            ChangedAt = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero),
            Status = ListingStateV1.DeletedStatus,
        };

        var json = JsonSerializer.Serialize(tombstone, _jsonNoNulls);

        json.ShouldBe("""{"schemaVersion":1,"listingId":"11111111-2222-3333-4444-555555555555","version":9223372036854775806,"changedAt":"2026-12-02T10:00:00+00:00","status":"Deleted"}""");
    }
}
