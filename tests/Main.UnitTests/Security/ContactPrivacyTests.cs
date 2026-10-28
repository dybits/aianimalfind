using System.Text.Json;
using System.Text.Json.Nodes;
using Main.Api.Features.Listings;
using Main.Api.Features.MyListings;
using Main.Application.Abstractions;
using Main.Application.Listings.Details;
using Main.Application.Listings.Mine;
using Main.Domain.Listings;
using Main.Infrastructure.Persistence;
using Main.UnitTests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace Main.UnitTests.Security;

/// <summary>
/// US-5 (private contacts): no response shape and no query carries a phone number or a show-email flag; the account email appears only
/// as the staff <c>authorEmail</c>.
/// </summary>
public sealed class ContactPrivacyTests : IDisposable
{
    private static readonly Guid _listing = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private readonly MainDbContext _db = new DesignTimeMainDbContextFactory().CreateDbContext([]);

    public void Dispose() => _db.Dispose();

    /// <summary>FEAT-011 adds one public flag, <c>contactable</c> (can the author be asked for contact at all); it is a yes/no, not a contact detail.</summary>
    private static string WithoutTheContactableFlag(string json) => json.Replace("\"contactable\":true", string.Empty, StringComparison.Ordinal).Replace("\"contactable\":false", string.Empty, StringComparison.Ordinal);

    private static void ShouldCarryNoContact(string rawJson)
    {
        var json = WithoutTheContactableFlag(rawJson);
        json.ShouldNotContain("contact", Case.Insensitive);
        json.ShouldNotContain("phone", Case.Insensitive);
        json.ShouldNotContain("showEmail", Case.Insensitive);
        json.ShouldNotContain("+370");
        json.ShouldNotContain("@");
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S1")]
    public void AuthorJson_HasNoContactMember()
    {
        ShouldCarryNoContact(JsonSerializer.Serialize(
            ListingResponseMapper.ToResponse(ListingViews.ForAuthor(RowBuilder.Public(), RowBuilder.AuthorOnly())),
            JsonForTests.Options));
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S1")]
    public void PublicJson_HasNoContactMember()
    {
        ShouldCarryNoContact(JsonSerializer.Serialize(
            ListingResponseMapper.ToResponse(ListingViews.ForPublic(RowBuilder.Public())),
            JsonForTests.Options));
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S1")]
    public void CreatedListingView_ForTheAuthor_HasNoContactMember()
    {
        var listing = Listing.Create(ListingBuilder.New(), ListingBuilder.Now);

        ShouldCarryNoContact(JsonSerializer.Serialize(ListingResponseMapper.ToResponse(ListingViews.ForAuthor(listing)), JsonForTests.Options));
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S5")]
    public void StaffJson_KeepsOnlyTheAccountEmail_AsAuthorEmail()
    {
        var view = ListingViews.ForStaff(RowBuilder.Public(), RowBuilder.AuthorOnly(), "author@example.com");

        var json = JsonSerializer.Serialize(ListingResponseMapper.ToResponse(view), JsonForTests.Options);

        JsonNode.Parse(json)!["authorEmail"]!.GetValue<string>().ShouldBe("author@example.com");
        WithoutTheContactableFlag(json).ShouldNotContain("contact", Case.Insensitive);
        json.ShouldNotContain("phone", Case.Insensitive);
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S1")]
    public void Queries_NeverSelectTheDroppedColumns()
    {
        var queries = new EfListingQueries(_db);
        var author = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var statements = new[]
        {
            queries.PublicRow(_listing).ToQueryString(),
            queries.AuthorOnlyRowOf(_listing, author).ToQueryString(),
            queries.MyListingsRows(author, 1, 20).ToQueryString(),
        };

        foreach (var sql in statements)
        {
            sql.ShouldNotContain("ContactPhone");
            sql.ShouldNotContain("ShowEmail");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-008/US-5/S1")]
    public void ListRows_NeverSelectEmailOrPhone()
    {
        var sql = new EfListingQueries(_db).MyListingsRows(Guid.Parse("11111111-1111-1111-1111-111111111111"), 1, 20).ToQueryString();

        sql.ShouldNotContain("ContactPhone");
        sql.ShouldNotContain("ShowEmail");
        sql.ShouldNotContain("[Email]");
        sql.ShouldContain("[l].[RemovalReason]");
        sql.ShouldContain("[l].[CloseReason]");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-3/S2")]
    public void MyListing_ShowsAClosedListingWithItsReasonAndARemovedOneWithTheModeratorReason()
    {
        var view = new MyListingsView(
            [
                new MyListingSummary(Guid.NewGuid(), "Lost dog - X", ListingType.Lost, Species.Dog, ListingStatus.Closed, "X", new DateOnly(2026, 10, 1), CloseReason.Reunited, null, ListingBuilder.Now),
                new MyListingSummary(Guid.NewGuid(), "Lost dog - Y", ListingType.Lost, Species.Dog, ListingStatus.Removed, "Y", new DateOnly(2026, 10, 1), null, null, ListingBuilder.Now, "Spam"),
            ],
            1,
            20,
            2);

        var json = JsonSerializer.Serialize(MyListingsPageResponse.From(view), JsonForTests.Options);
        var items = JsonNode.Parse(json)!["items"]!.AsArray();

        items[0]!["status"]!.GetValue<string>().ShouldBe("Closed");
        items[0]!["closeReason"]!.GetValue<string>().ShouldBe("Reunited");
        items[0]!.AsObject().ContainsKey("removalReason").ShouldBeFalse();
        items[1]!["removalReason"]!.GetValue<string>().ShouldBe("Spam");
    }
}
