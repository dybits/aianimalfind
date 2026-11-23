using System.Text.Json;
using Main.Api.Features.MyListings;
using Main.Application.Abstractions;
using Main.Application.Listings.ChipMatching;
using Main.Application.Listings.Mine;
using Main.Domain.Listings;
using Main.Infrastructure.Persistence;
using Main.UnitTests.TestSupport;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Moq;

namespace Main.UnitTests.Application;

/// <summary>FEAT-017 T13: the "new match" badge of My listings (chip matches only, Gate 2 question 4).</summary>
public sealed class NewMatchCountTests : IDisposable
{
    private readonly Mock<IListingQueries> _queries = new(MockBehavior.Strict);
    private readonly MainDbContext _db = new DesignTimeMainDbContextFactory().CreateDbContext([]);

    public void Dispose() => _db.Dispose();

    private static MyListingRow Row(int newMatches, ListingStatus status = ListingStatus.Active) =>
        new(Guid.NewGuid(), "Lost dog - Kaunas", ListingType.Lost, Species.Dog, status, "Kaunas", new DateOnly(2026, 10, 1), null, null, ListingBuilder.Now, NewMatchCount: newMatches);

    [Fact]
    [Trait("AC", "FEAT-017/US-4/S2")]
    public async Task NewMatchCount_IsPassedThrough()
    {
        _queries.Setup(q => q.GetMyListingsAsync(ListingBuilder.AuthorId, 1, 20, It.IsAny<CancellationToken>())).ReturnsAsync(new MyListingsPage([Row(2), Row(0)], 2));

        var view = (await new GetMyListingsHandler(new GetMyListingsValidator(), _queries.Object)
            .HandleAsync(new GetMyListingsQuery(ListingBuilder.AuthorId, 1, 20), TestContext.Current.CancellationToken)).Value;

        view.Items.Select(item => item.NewMatchCount).ShouldBe([2, 0]);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-4/S2")]
    public async Task Response_HasNewMatchCount()
    {
        _queries.Setup(q => q.GetMyListingsAsync(ListingBuilder.AuthorId, 1, 20, It.IsAny<CancellationToken>())).ReturnsAsync(new MyListingsPage([Row(3)], 1));

        var result = await MyListingsEndpoints.HandleAsync(
            MultipartRequest.Principal(), new GetMyListingsHandler(new GetMyListingsValidator(), _queries.Object), TestContext.Current.CancellationToken);

        var item = result.ShouldBeOfType<Ok<MyListingsPageResponse>>().Value!.Items.Single();
        item.NewMatchCount.ShouldBe(3);
        JsonSerializer.Serialize(item, JsonForTests.Options).ShouldContain("\"newMatchCount\":3");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-4/S2")]
    public void NewMatchCount_CountsChipMatchesOnly()
    {
        // The count comes from the chip query (Gate 2 question 4): no vector, no AI document, no score in it.
        var sql = new EfListingQueries(_db).NewMatchCounts([Guid.NewGuid()]).ToQueryString();

        sql.ShouldNotContain("Vector", Case.Insensitive);
        sql.ShouldNotContain("Score", Case.Insensitive);
        sql.ShouldContain("[main].[Listings]");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-4/S2")]
    public void NewMatchCountQuery_SelectsNoChipColumn_ExcludesDismissed_ComparesSeen()
    {
        var sql = new EfListingQueries(_db, Options.Create(new ChipMatchingOptions())).NewMatchCounts([Guid.NewGuid()]).ToQueryString();

        var select = sql[..sql.IndexOf("FROM", StringComparison.Ordinal)];
        select.ShouldNotContain("ChipNumber");
        sql.ShouldContain("[main].[MatchDismissals]");
        sql.ShouldContain("NOT EXISTS");
        sql.ShouldContain("[main].[MatchSeen]");
        sql.ShouldContain("GROUP BY");
        sql.ShouldContain("LEN(");
        sql.ShouldContain("[l0].[Type] <> [l].[Type]");
        sql.ShouldContain("[l0].[ChipNumber] IS NOT NULL");
    }
}
