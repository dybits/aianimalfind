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

    private static Listing Stored(int photos = 2, ListingType type = ListingType.Found) =>
        StoredFrom(ListingBuilder.New(type, photos, chip: "985112345678901", description: "Very secret description"));

    private static Listing StoredFrom(NewListing data)
    {
        var listing = Listing.Create(data, ListingBuilder.Now);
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
        json.ShouldContain("Very secret description"); // the description now travels (ADR-0026); the title, chip and exact point do not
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
        // ListingStateAuthorTextV1 is the one place for the author text; its members are pinned in the AiAnalysis contract tests.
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
    [Trait("AC", "FEAT-026/BR-8")]
    public void BuildErased_IsADeletedDocumentAtTheErasedVersionWithNothingElse()
    {
        var id = Guid.Parse("11111111-2222-3333-4444-555555555555");

        var document = ListingStateDocumentBuilder.BuildErased(id, ListingBuilder.Now);
        var json = JsonSerializer.Serialize(document, AiContractJson.Options);

        json.ShouldBe("{\"schemaVersion\":1,\"listingId\":\"11111111-2222-3333-4444-555555555555\",\"version\":9223372036854775807,\"changedAt\":\"2026-10-14T12:00:00+00:00\",\"status\":\"Deleted\"}");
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

    private static ListingStateAuthorTextV1? TextOf(NewListing data) =>
        ListingStateDocumentBuilder.Build(StoredFrom(data), ListingBuilder.Now, null).AuthorText;

    [Fact]
    [Trait("AC", "FEAT-016/US-1/S1")]
    public void Build_ActiveWithPhotoAndAllFiveFields_CarriesCleanedAuthorText()
    {
        var data = ListingBuilder.New(photos: 2, description: "Limps on the left hind leg, red harness") with
        {
            Breed = "Beagle",
            Colour = "tricolour",
            Size = AnimalSize.Medium,
            Collar = CollarInfo.Yes,
        };

        TextOf(data).ShouldBe(new ListingStateAuthorTextV1 { Description = "Limps on the left hind leg, red harness", Breed = "Beagle", Colour = "tricolour", Size = "Medium", Collar = "Yes" });
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-1/S2")]
    public void Build_OnlyFilledFields_AreSent()
    {
        var data = ListingBuilder.New(photos: 1, description: "") with { Breed = null, Colour = "black", Size = null, Collar = CollarInfo.Unknown };

        var text = TextOf(data).ShouldNotBeNull();

        text.ShouldBe(new ListingStateAuthorTextV1 { Colour = "black" });
        JsonSerializer.Serialize(text, AiContractJson.Options).ShouldBe("{\"colour\":\"black\"}");
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-1/S3")]
    public void Build_NothingFilledIn_HasNoAuthorTextMember()
    {
        var data = ListingBuilder.New(photos: 1, description: null) with { Breed = null, Colour = "  ", Size = null, Collar = CollarInfo.Unknown };

        var document = ListingStateDocumentBuilder.Build(StoredFrom(data), ListingBuilder.Now, null);

        document.AuthorText.ShouldBeNull();
        JsonSerializer.Serialize(document, AiContractJson.Options).ShouldNotContain("authorText");
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-1/S4")]
    public void Build_TitleChipAreaExactLocation_NeverInTheDocument()
    {
        var data = ListingBuilder.New(photos: 1, area: "Sentinelstreet 5, Vilnius", chip: "985112345678901", description: "grey cat");
        var listing = StoredFrom(data);

        var json = JsonSerializer.Serialize(ListingStateDocumentBuilder.Build(listing, ListingBuilder.Now, null), AiContractJson.Options);

        json.ShouldNotContain("Sentinelstreet");
        json.ShouldNotContain(listing.Title);
        json.ShouldNotContain("985112345678901");
        json.ShouldNotContain(listing.Location.Latitude.ToString(CultureInfo.InvariantCulture));
        json.ShouldContain("grey cat");
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-1/S5")]
    public void Build_ClosedRemovedDeleted_CarryNoAuthorText()
    {
        var closed = Stored();
        closed.Close(CloseReason.Reunited, ListingBuilder.Now.AddDays(1));
        var removed = Stored();
        removed.Remove("Spam", ListingBuilder.Now.AddDays(2));
        var deleted = Stored();
        deleted.Delete(ListingBuilder.Now);

        foreach (var listing in new[] { closed, removed, deleted })
        {
            var json = JsonSerializer.Serialize(ListingStateDocumentBuilder.Build(listing, ListingBuilder.Now, null), AiContractJson.Options);
            json.ShouldNotContain("authorText");
            json.ShouldNotContain("secret");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-5/S1")]
    public void Build_ActiveWithoutPhotos_CarriesNoAuthorText()
    {
        TextOf(ListingBuilder.New(ListingType.Lost, photos: 0, description: "A full description")).ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-2/S4")]
    public void Build_DescriptionWithContacts_IsCleanedButListingIsNotChanged()
    {
        var listing = StoredFrom(ListingBuilder.New(photos: 1, description: "call 123 456 789 now"));

        var document = ListingStateDocumentBuilder.Build(listing, ListingBuilder.Now, null);

        document.AuthorText!.Description.ShouldBe("call now");
        listing.Description.ShouldBe("call 123 456 789 now");
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-2/S3")]
    public void Build_TextThatIsOnlyAPhone_IsAbsent()
    {
        var data = ListingBuilder.New(photos: 1, description: "+48 123 456 789") with { Breed = null, Colour = null, Size = null, Collar = CollarInfo.Unknown };

        TextOf(data).ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-016/BR-7")]
    public void BuildWithReport_ReportsFieldsAndRemovedCountsAndNoValues()
    {
        var data = ListingBuilder.New(photos: 1, description: "mail a@b.com or 555 123 4567") with { Breed = "www.shop.example", Colour = "grey" };

        var (_, report) = ListingStateDocumentBuilder.BuildWithReport(StoredFrom(data), ListingBuilder.Now, null);

        report.FieldsSent.ShouldBe(3);
        report.SentFields.ShouldBe(["description", "colour", "size"], ignoreOrder: true);
        report.FieldsEmptyAfterCleaning.ShouldBe(["breed"]);
        report.Removed.ShouldBe(new ScrubCounts(Email: 1, Phone: 1, Link: 1, Handle: 0));
        report.ToString().ShouldNotContain("a@b.com");
        report.ToString().ShouldNotContain("4567");
    }

    [Fact]
    [Trait("AC", "FEAT-016/BR-7")]
    public void BuildWithReport_Tombstone_ReportsNothing()
    {
        var listing = Stored();
        listing.Delete(ListingBuilder.Now);

        ListingStateDocumentBuilder.BuildWithReport(listing, ListingBuilder.Now, null).Report.ShouldBe(AuthorTextReport.None);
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
