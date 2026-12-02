using System.Text.Json;
using System.Text.Json.Nodes;
using Main.Api.Features.Listings;
using Main.Api.Features.MyListings;
using Main.Application.Abstractions;
using Main.Application.Listings.Details;
using Main.Application.Listings.Mine;
using Main.Domain.Listings;
using Main.UnitTests.TestSupport;
using Moq;

namespace Main.UnitTests.Features;

/// <summary>The author-only <c>retention</c> block of the listing details, the close answer and My listings (FEAT-028, US-2 UI notes, US-3, authorization).</summary>
public sealed class RetentionBlockTests
{
    private static readonly DateTimeOffset _closedAt = new(2027, 1, 10, 9, 30, 0, TimeSpan.Zero);

    private static Listing Closed()
    {
        var listing = ListingBuilder.Created();
        listing.Close(CloseReason.Reunited, _closedAt);
        return listing;
    }

    private static JsonNode Json(ListingDetailsView view) => JsonNode.Parse(JsonSerializer.Serialize(ListingResponseMapper.ToResponse(view), JsonForTests.Options))!;

    private static AuthorOnlyRow AuthorRow(DateTimeOffset? due, DateTimeOffset? notice) =>
        new(54.7, 25.3, null, CloseReason.Reunited, _closedAt, null, null, [1], 500, due, notice);

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S1")]
    public void Author_OfAClosedListing_SeesTheDeletionDay_AndNoNoticeYet()
    {
        var json = Json(ListingViews.ForAuthor(Closed()));

        json["retention"]!["deleteOn"]!.GetValue<string>().ShouldBe("2027-07-10");
        json["retention"]!["noticeSent"]!.GetValue<bool>().ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S1")]
    public void AfterTheWarning_TheFlagIsSet_AndTheDayHasMovedToAtLeastSevenDaysAfterTheMail()
    {
        var listing = Closed();
        listing.MarkRetentionNotice(listing.RetentionDueAt!.Value.AddDays(-2));

        var json = Json(ListingViews.ForAuthor(listing));

        json["retention"]!["noticeSent"]!.GetValue<bool>().ShouldBeTrue();
        json["retention"]!["deleteOn"]!.GetValue<string>().ShouldBe("2027-07-15");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S4")]
    public void NoBlock_ForActive_Removed_OrAClosedListingWithoutADate()
    {
        Json(ListingViews.ForAuthor(ListingBuilder.Created()))["retention"].ShouldBeNull();

        var removed = Closed();
        removed.Remove("Spam", _closedAt.AddDays(1));
        Json(ListingViews.ForAuthor(removed))["retention"].ShouldBeNull();

        var legacy = Closed();
        typeof(Listing).GetProperty(nameof(Listing.RetentionDueAt))!.SetValue(legacy, null);
        Json(ListingViews.ForAuthor(legacy))["retention"].ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S7")]
    public void EveryoneElse_GetsNoBlock_PublicViewerStaffAndAnonymous()
    {
        var closedRow = RowBuilder.Public(ListingStatus.Closed);

        Json(ListingViews.ForPublic(closedRow))["retention"].ShouldBeNull();
        Json(ListingViews.ForStaff(closedRow, AuthorRow(_closedAt.AddMonths(6), null), "staff-view@example.test"))["retention"].ShouldBeNull();
        JsonSerializer.Serialize(ListingResponseMapper.ToResponse(ListingViews.ForPublic(closedRow)), JsonForTests.Options).ShouldNotContain("retention");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S1")]
    public void AuthorRowFromTheDatabase_ProducesTheBlockOnlyWhileClosed()
    {
        var due = _closedAt.AddMonths(6);

        Json(ListingViews.ForAuthor(RowBuilder.Public(ListingStatus.Closed), AuthorRow(due, null)))["retention"]!["deleteOn"]!.GetValue<string>().ShouldBe("2027-07-10");
        Json(ListingViews.ForAuthor(RowBuilder.Public(ListingStatus.Active), AuthorRow(due, null)))["retention"].ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S1")]
    public void TheDay_IsTheUtcDate_NotTheLocalOne()
    {
        var late = new DateTimeOffset(2027, 7, 10, 23, 30, 0, TimeSpan.FromHours(-5));

        RetentionResponse.Of(ListingStatus.Closed, late, null)!.DeleteOn.ShouldBe(new DateOnly(2027, 7, 11));
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S1")]
    public void MyListings_CarryTheBlockForClosedListingsOnly()
    {
        var due = _closedAt.AddMonths(6);
        MyListingSummary Item(ListingStatus status, DateTimeOffset? date, DateTimeOffset? notice = null) =>
            new(Guid.NewGuid(), "Lost dog - Zirmunai", ListingType.Lost, Species.Dog, status, "Vilnius", new DateOnly(2027, 1, 1), null, null, _closedAt, null, false, null, 0, date, notice);
        var view = new MyListingsView([Item(ListingStatus.Closed, due), Item(ListingStatus.Closed, due, due.AddDays(-8)), Item(ListingStatus.Active, null), Item(ListingStatus.Removed, due)], 1, 20, 4);

        var page = JsonNode.Parse(JsonSerializer.Serialize(MyListingsPageResponse.From(view), JsonForTests.Options))!["items"]!.AsArray();

        page[0]!["retention"]!["deleteOn"]!.GetValue<string>().ShouldBe("2027-07-10");
        page[0]!["retention"]!["noticeSent"]!.GetValue<bool>().ShouldBeFalse();
        page[1]!["retention"]!["noticeSent"]!.GetValue<bool>().ShouldBeTrue();
        page[2]!["retention"].ShouldBeNull();
        page[3]!["retention"].ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S1")]
    public async Task TheHandlerPassesTheDatesOfTheRowOn()
    {
        var due = _closedAt.AddMonths(6);
        var row = new MyListingRow(Guid.NewGuid(), "t", ListingType.Lost, Species.Dog, ListingStatus.Closed, "a", new DateOnly(2027, 1, 1), null, null, _closedAt, null, false, null, 0, due, due.AddDays(-8));
        var queries = new Moq.Mock<IListingQueries>();
        queries.Setup(q => q.GetMyListingsAsync(ListingBuilder.AuthorId, 1, 20, It.IsAny<CancellationToken>())).ReturnsAsync(new MyListingsPage([row], 1));

        var result = await new GetMyListingsHandler(new GetMyListingsValidator(), queries.Object).HandleAsync(new GetMyListingsQuery(ListingBuilder.AuthorId, 1, 20), TestContext.Current.CancellationToken);

        var summary = result.Value.Items.ShouldHaveSingleItem();
        summary.RetentionDueAt.ShouldBe(due);
        summary.RetentionNoticeAt.ShouldBe(due.AddDays(-8));
    }
}
