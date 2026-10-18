using System.Globalization;
using System.Reflection;
using System.Text.Json;
using AIAnimalFind.Contracts.Ai;
using Main.Domain.Listings;
using Main.Infrastructure.Outbox;
using Main.UnitTests.TestSupport;

namespace Main.UnitTests.Outbox;

/// <summary>The approved JSON of the listing state document (ADR-0016) and what must never be in it.</summary>
public sealed class ListingStateDocumentBuilderTests
{
    private static readonly byte[] _rowVersion = [0, 0, 0, 0, 0, 0, 0x07, 0xD1];

    private static Listing Stored(int photos = 2, ListingType type = ListingType.Found)
    {
        var listing = Listing.Create(ListingBuilder.New(type, photos, chip: "985112345678901", description: "Very secret description"), ListingBuilder.Now);
        typeof(Listing).GetProperty(nameof(Listing.Version))!.SetValue(listing, _rowVersion);
        return listing;
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S1")]
    public void Build_ActiveListing_CarriesTheStatePublicPointPhotosInOrderAndTheAuthorRef()
    {
        var listing = Stored();

        var document = ListingStateDocumentBuilder.Build(listing, ListingBuilder.Now, "00-trace-parent-01");

        document.SchemaVersion.ShouldBe(1);
        document.ListingId.ShouldBe(listing.Id);
        document.Version.ShouldBe(2001);
        document.Status.ShouldBe("Active");
        document.ListingType.ShouldBe("Found");
        document.Species.ShouldBe("Cat");
        document.OccurredOn.ShouldBe(listing.OccurredOn);
        document.PublicLocation.ShouldBe(new ListingStatePointV1(listing.PublicLocation.Latitude, listing.PublicLocation.Longitude));
        document.PublicLocation.ShouldNotBe(new ListingStatePointV1(listing.Location.Latitude, listing.Location.Longitude));
        document.Photos!.Select(photo => photo.PhotoId).ShouldBe(listing.Photos.OrderBy(photo => photo.Position).Select(photo => photo.Id));
        document.Photos![0].BlobName.ShouldBe($"listings/{listing.Id:N}/{listing.Photos[0].Id:N}/full.jpg");
        document.AuthorRef.ShouldBe(ListingStateDocumentBuilder.AuthorRef(listing.AuthorId));
        document.TraceParent.ShouldBe("00-trace-parent-01");
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S1")]
    public void Build_Document_NeverContainsPersonalOrPrivateData()
    {
        var listing = Stored();

        var json = JsonSerializer.Serialize(ListingStateDocumentBuilder.Build(listing, ListingBuilder.Now, null), AiContractJson.Options);

        json.ShouldNotContain("985112345678901");
        json.ShouldNotContain("secret");
        json.ShouldNotContain(listing.AuthorId.ToString());
        json.ShouldNotContain(listing.Title);
        json.ShouldNotContain(listing.AreaText);
        json.ShouldNotContain("@");
        json.ShouldNotContain(listing.Location.Latitude.ToString(CultureInfo.InvariantCulture));
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S1")]
    public void Build_ContractType_HasNoPersonalOrPrivateMembers()
    {
        var names = new[] { typeof(ListingStateV1), typeof(ListingStatePhotoV1), typeof(ListingStatePointV1) }
            .SelectMany(type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            .Select(property => property.Name)
            .ToList();

        foreach (var forbidden in new[] { "Email", "Phone", "Contact", "ChipNumber", "Description", "Title", "Area", "Breed", "Colour", "AuthorId", "ExactLocation" })
        {
            names.ShouldNotContain(name => name.Contains(forbidden, StringComparison.OrdinalIgnoreCase), forbidden);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S2")]
    public void Build_DeletedListing_IsATombstoneWithoutPointPhotosOrAuthor()
    {
        var listing = Stored();
        listing.Delete(ListingBuilder.Now);

        var document = ListingStateDocumentBuilder.Build(listing, ListingBuilder.Now, "00-trace-parent-01");
        var json = JsonSerializer.Serialize(document, AiContractJson.Options);

        document.Status.ShouldBe("Deleted");
        document.PublicLocation.ShouldBeNull();
        document.Photos.ShouldBeNull();
        document.AuthorRef.ShouldBeNull();
        document.TraceParent.ShouldBeNull();
        json.ShouldBe($"{{\"schemaVersion\":1,\"listingId\":\"{listing.Id}\",\"version\":2001,\"changedAt\":\"2026-10-14T12:00:00+00:00\",\"status\":\"Deleted\"}}");
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S1")]
    public void Build_ClosedAndRemovedListings_UseTheirOwnStatusSince()
    {
        var closed = Stored();
        closed.Close(CloseReason.Reunited, ListingBuilder.Now.AddDays(1));
        var removed = Stored();
        removed.Remove("Spam", ListingBuilder.Now.AddDays(2));

        var closedDocument = ListingStateDocumentBuilder.Build(closed, ListingBuilder.Now, null);
        var removedDocument = ListingStateDocumentBuilder.Build(removed, ListingBuilder.Now, null);

        closedDocument.Status.ShouldBe("Closed");
        closedDocument.StatusSince.ShouldBe(ListingBuilder.Now.AddDays(1));
        removedDocument.Status.ShouldBe("Removed");
        removedDocument.StatusSince.ShouldBe(ListingBuilder.Now.AddDays(2));
    }

    [Fact]
    public void VersionOf_ReadsTheRowVersionBigEndian_AndRejectsOtherLengths()
    {
        ListingStateDocumentBuilder.VersionOf(_rowVersion).ShouldBe(2001);
        ListingStateDocumentBuilder.VersionOf([0, 0, 0, 0, 0, 0, 0, 1]).ShouldBe(1);
        Should.Throw<ArgumentException>(() => ListingStateDocumentBuilder.VersionOf([1, 2, 3]));
    }

    [Fact]
    public void AuthorRef_IsStableHexAndDiffersPerAuthor()
    {
        var first = ListingStateDocumentBuilder.AuthorRef(Guid.Parse("11111111-1111-1111-1111-111111111111"));

        first.Length.ShouldBe(64);
        first.ShouldBe(first.ToLowerInvariant());
        first.ShouldBe(ListingStateDocumentBuilder.AuthorRef(Guid.Parse("11111111-1111-1111-1111-111111111111")));
        first.ShouldNotBe(ListingStateDocumentBuilder.AuthorRef(Guid.Parse("22222222-2222-2222-2222-222222222222")));
    }
}
