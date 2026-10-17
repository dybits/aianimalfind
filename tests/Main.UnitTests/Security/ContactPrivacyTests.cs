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
/// US-2: the contact values exist only in the contact response and in the author's own listing; the public JSON, the list rows and
/// the public query never carry them.
/// </summary>
public sealed class ContactPrivacyTests : IDisposable
{
    private static readonly Guid _listing = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private readonly MainDbContext _db = new DesignTimeMainDbContextFactory().CreateDbContext([]);

    public void Dispose() => _db.Dispose();

    private static AuthorOnlyRow AuthorWithPhone() =>
        RowBuilder.AuthorOnly() with { ContactPhone = "+37060000000" };

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S7")]
    public void AuthorJson_CarriesTheContactSettingsIncludingThePhone_ButNeverTheAccountEmail()
    {
        var json = JsonSerializer.Serialize(
            ListingResponseMapper.ToResponse(ListingViews.ForAuthor(RowBuilder.Public(emailShared: true, phoneShared: true), AuthorWithPhone())),
            JsonForTests.Options);

        var settings = JsonNode.Parse(json)!["contactSettings"]!.AsObject();
        settings["showEmail"]!.GetValue<bool>().ShouldBeTrue();
        settings["showPhone"]!.GetValue<bool>().ShouldBeTrue();
        settings["phone"]!.GetValue<string>().ShouldBe("+37060000000");
        json.ShouldNotContain("@");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S1")]
    public void AuthorJson_WithoutSharing_HasNoPhoneMember()
    {
        var json = JsonSerializer.Serialize(
            ListingResponseMapper.ToResponse(ListingViews.ForAuthor(RowBuilder.Public(), RowBuilder.AuthorOnly())),
            JsonForTests.Options);

        var settings = JsonNode.Parse(json)!["contactSettings"]!.AsObject();
        settings.Select(pair => pair.Key).ShouldBe(["showEmail", "showPhone"]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S7")]
    public void PublicJsonOfAListingThatSharesContact_StillHasOnlyTheFlags()
    {
        var json = JsonSerializer.Serialize(
            ListingResponseMapper.ToResponse(ListingViews.ForPublic(RowBuilder.Public(emailShared: true, phoneShared: true))),
            JsonForTests.Options);

        JsonNode.Parse(json)!.AsObject().ContainsKey("contactSettings").ShouldBeFalse();
        json.ShouldNotContain("+370");
        json.ShouldNotContain("@");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S7")]
    public void CreatedListingView_ForTheAuthor_ShowsThePhoneToTheAuthorOnly()
    {
        var listing = Listing.Create(ListingBuilder.New() with { ShowEmail = true, ContactPhone = "+37060000000" }, ListingBuilder.Now);

        var author = ListingViews.ForAuthor(listing);
        var response = ListingResponseMapper.ToResponse(author);

        response.ContactSettings.ShouldBe(new ContactSettingsResponse(true, true, "+37060000000"));
        response.ContactShared.ShouldBe(new ContactSharedResponse(true, true));
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S7")]
    public void ContactQuery_ReadsTheConsentAndTheAuthorEmailOfOneListing()
    {
        var sql = new EfListingQueries(_db).ContactRowOf(_listing).ToQueryString();

        sql.ShouldContain("WHERE [l].[Id] = @id");
        sql.ShouldContain("[l].[ShowEmail]");
        sql.ShouldContain("[l].[ContactPhone]");
        sql.ShouldContain("[main].[Authors]");
        sql.ShouldContain("[a].[Email]");
        sql.ShouldNotContain("[l].[Location]");
        sql.ShouldNotContain("[l].[ChipNumber]");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S7")]
    public void AuthorOnlyQuery_ReadsThePhoneOfTheAuthorsOwnListing()
    {
        var sql = new EfListingQueries(_db).AuthorOnlyRowOf(_listing, Guid.Parse("11111111-1111-1111-1111-111111111111")).ToQueryString();

        sql.ShouldContain("[l].[ContactPhone]");
        sql.ShouldContain("[l].[AuthorId] = @authorId");
    }

    [Fact]
    [Trait("AC", "FEAT-005/US-2/S7")]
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
