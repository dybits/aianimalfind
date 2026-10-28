using System.Text.Json;
using Main.Api.Features.Listings;
using Main.Application.Listings.Details;
using Main.Infrastructure.Persistence;
using Main.UnitTests.TestSupport;
using Microsoft.EntityFrameworkCore;

namespace Main.UnitTests.ContactRequests;

/// <summary>The public listing detail says whether the author can be asked for contact at all (§3.1 item 8 of the FEAT-011 architecture).</summary>
public sealed class ListingContactableTests : IDisposable
{
    private readonly MainDbContext _db = new DesignTimeMainDbContextFactory().CreateDbContext([]);

    public void Dispose() => _db.Dispose();

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public void ThePublicRow_DefaultsToContactable()
    {
        ListingViews.ForPublic(RowBuilder.Public()).Contactable.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public void ARowWhoseAuthorIsErased_IsNotContactable_AndTheJsonSaysSo()
    {
        var view = ListingViews.ForPublic(RowBuilder.Public() with { AuthorContactable = false });

        var json = JsonSerializer.Serialize(ListingResponseMapper.ToResponse(view), JsonForTests.Options);

        view.Contactable.ShouldBeFalse();
        json.ShouldContain("\"contactable\":false");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public void AContactableListing_SaysTrue()
    {
        var json = JsonSerializer.Serialize(ListingResponseMapper.ToResponse(ListingViews.ForPublic(RowBuilder.Public())), JsonForTests.Options);

        json.ShouldContain("\"contactable\":true");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public void ThePublicQuery_ReadsOnlyWhetherTheAuthorIsATombstone_NeverTheAddress()
    {
        var sql = new Main.Infrastructure.Persistence.EfListingQueries(_db).PublicRow(Guid.NewGuid()).ToQueryString();

        sql.ShouldContain("[a].[ErasedAt] IS NULL");
        sql.ShouldContain("[main].[Authors]");
        sql.ShouldNotContain("[a].[Email]");
    }
}
