using Main.Infrastructure.Outbox;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.UnitTests.Outbox;

/// <summary>The pending query of the dispatcher, read from <c>ToQueryString</c> without a database (FEAT-026). Running it is the manual check.</summary>
public sealed class EfListingStateOutboxStoreQueryTests : IDisposable
{
    private readonly MainDbContext _db = new DesignTimeMainDbContextFactory().CreateDbContext([]);

    public void Dispose() => _db.Dispose();

    [Fact]
    [Trait("AC", "FEAT-026/US-1/S1")]
    public void PendingQuery_SelectsAllThreeTypesUndispatchedOldestFirstOnePage()
    {
        var sql = new EfListingStateOutboxStore(_db).PendingQuery().ToQueryString();

        sql.ShouldContain("ListingStateChangedV1");
        sql.ShouldContain("ListingErasedV1");
        sql.ShouldContain("ListingPurgedV1");
        sql.ShouldContain("[DispatchedAt] IS NULL");
        sql.ShouldContain("ORDER BY");
        sql.ShouldContain("TOP(");
        sql.ShouldContain(IListingStateOutboxStore.PageSize.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}
