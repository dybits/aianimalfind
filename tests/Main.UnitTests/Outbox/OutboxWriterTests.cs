using System.Text.Json;
using AIAnimalFind.Contracts.Listings;
using AIAnimalFind.Contracts.Photos;
using Main.Domain.Listings;
using Main.Infrastructure.Outbox;
using Main.Infrastructure.Persistence;
using Main.UnitTests.TestSupport;

namespace Main.UnitTests.Outbox;

public sealed class OutboxWriterTests : IDisposable
{
    private static readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    private readonly MainDbContext _db = new DesignTimeMainDbContextFactory().CreateDbContext([]);

    public void Dispose() => _db.Dispose();

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S6")]
    public void AddListingErased_WritesOneRowWithTheContractNameAndTheListingIdOnly()
    {
        var listingId = Guid.Parse("11111111-2222-3333-4444-555555555555");

        new OutboxWriter(_db).AddListingErased(listingId, ListingBuilder.Now);

        var row = _db.OutboxMessages.Local.ShouldHaveSingleItem();
        row.Type.ShouldBe("ListingErasedV1");
        row.OccurredAt.ShouldBe(ListingBuilder.Now);
        row.DispatchedAt.ShouldBeNull();
        var message = JsonSerializer.Deserialize<ListingErasedV1>(row.Payload, _json)!;
        message.ListingId.ShouldBe(listingId);
        message.MessageId.ShouldBe(row.MessageId);
        message.OccurredAt.ShouldBe(ListingBuilder.Now);
        row.Payload.ShouldNotContain(ListingBuilder.AuthorId.ToString());
        row.Payload.ShouldNotContain("@");
        row.Payload.ShouldNotContain("latitude");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S6")]
    public void AddListingErased_TwoListings_GetDifferentMessageIds()
    {
        var writer = new OutboxWriter(_db);

        writer.AddListingErased(Guid.NewGuid(), ListingBuilder.Now);
        writer.AddListingErased(Guid.NewGuid(), ListingBuilder.Now);

        _db.OutboxMessages.Local.Select(row => row.MessageId).Distinct().Count().ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-1/S1")]
    [Trait("AC", "FEAT-005/BR-12")]
    public void AddPhotoUploaded_OneRowPerPhoto_WithTheContractNameAndTheBlobName()
    {
        var listing = Listing.Create(ListingBuilder.New(photos: 2, chip: "985112345678901"), ListingBuilder.Now);
        var writer = new OutboxWriter(_db);

        foreach (var photo in listing.Photos)
        {
            writer.AddPhotoUploaded(listing, photo, ListingBuilder.Now);
        }

        var rows = _db.OutboxMessages.Local.ToList();
        rows.Count.ShouldBe(2);
        rows.ShouldAllBe(row => row.Type == "PhotoUploadedV1" && row.OccurredAt == ListingBuilder.Now && row.DispatchedAt == null && row.Attempts == 0);
        rows.Select(row => row.MessageId).Distinct().Count().ShouldBe(2);

        var messages = rows.Select(row => JsonSerializer.Deserialize<PhotoUploadedV1>(row.Payload, _json)!).ToList();
        messages.Select(message => message.PhotoId).ShouldBe(listing.Photos.Select(photo => photo.Id));
        messages.ShouldAllBe(message => message.ListingId == listing.Id);
        messages[0].BlobName.ShouldBe($"listings/{listing.Id:N}/{listing.Photos[0].Id:N}/full.jpg");
        messages[0].ListingType.ShouldBe("Found");
        messages[0].Species.ShouldBe("Cat");
        messages[0].Traits.HasChip.ShouldBeTrue();
        messages[0].MessageId.ShouldBe(rows[0].MessageId);
    }

    [Fact]
    [Trait("AC", "FEAT-005/BR-12")]
    public void AddPhotoUploaded_Payload_NeverContainsPersonalOrPrivateData()
    {
        var listing = Listing.Create(ListingBuilder.New(chip: "985112345678901", description: "Very secret description"), ListingBuilder.Now);

        new OutboxWriter(_db).AddPhotoUploaded(listing, listing.Photos[0], ListingBuilder.Now);

        var payload = _db.OutboxMessages.Local.Single().Payload;
        payload.ShouldNotContain("985112345678901");
        payload.ShouldNotContain("secret");
        payload.ShouldNotContain(ListingBuilder.AuthorId.ToString());
        payload.ShouldNotContain("@");
        payload.ShouldContain("\"hasChip\":true");
    }

    [Fact]
    [Trait("AC", "FEAT-005/BR-12")]
    public void AddPhotoUploaded_CarriesTheExactPointForTheLaterMatchingOnly()
    {
        var listing = ListingBuilder.Created();

        new OutboxWriter(_db).AddPhotoUploaded(listing, listing.Photos[0], ListingBuilder.Now);

        var message = JsonSerializer.Deserialize<PhotoUploadedV1>(_db.OutboxMessages.Local.Single().Payload, _json)!;
        message.Location.ShouldBe(new GeoPointV1(listing.Location.Latitude, listing.Location.Longitude));
        message.Location.ShouldNotBe(new GeoPointV1(listing.PublicLocation.Latitude, listing.PublicLocation.Longitude));
    }

    [Fact]
    public void AddPhotoUploaded_MessageId_IsAVersionSevenGuid()
    {
        var listing = ListingBuilder.Created();

        new OutboxWriter(_db).AddPhotoUploaded(listing, listing.Photos[0], ListingBuilder.Now);

        _db.OutboxMessages.Local.Single().MessageId.Version.ShouldBe(7);
    }

    [Fact]
    public void AddPhotoUploaded_NullArguments_Throw()
    {
        var listing = ListingBuilder.Created();
        var writer = new OutboxWriter(_db);

        Should.Throw<ArgumentNullException>(() => writer.AddPhotoUploaded(null!, listing.Photos[0], ListingBuilder.Now));
        Should.Throw<ArgumentNullException>(() => writer.AddPhotoUploaded(listing, null!, ListingBuilder.Now));
    }
}
