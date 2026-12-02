using Main.Application.Abstractions;
using Main.Domain.Listings;
using Main.Infrastructure.Erasure;
using Main.Infrastructure.Persistence;
using Main.UnitTests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace Main.UnitTests.Persistence;

/// <summary>The creation ledger behind the daily create cap (FEAT-028, ADR-0039): written with the listing, deleted with the account, never joined to <c>Listings</c>.</summary>
public sealed class CreationLedgerTests : IDisposable
{
    private readonly MainDbContext _db = new DesignTimeMainDbContextFactory().CreateDbContext([]);

    public void Dispose() => _db.Dispose();

    [Fact]
    [Trait("AC", "FEAT-028/NFR-Data")]
    public void Add_TracksTheLedgerRowWithTheListing_SoOneSaveWritesBoth()
    {
        var listing = ListingBuilder.Created();

        new EfListingRepository(_db).Add(listing);

        var entry = _db.ChangeTracker.Entries<ListingCreation>().ShouldHaveSingleItem();
        entry.State.ShouldBe(EntityState.Added);
        entry.Entity.ListingId.ShouldBe(listing.Id);
        entry.Entity.AuthorId.ShouldBe(listing.AuthorId);
        entry.Entity.CreatedAt.ShouldBe(listing.CreatedAt);
        _db.ChangeTracker.Entries<Listing>().ShouldHaveSingleItem().State.ShouldBe(EntityState.Added);
    }

    [Fact]
    [Trait("AC", "FEAT-028/NFR-Data")]
    public void Erasure_LedgerQuery_SelectsTheUsersRowsByTheAuthorIndex()
    {
        var user = Guid.Parse("11111111-1111-1111-1111-111111111111");

        var sql = new EfUserErasureStore(_db, Mock.Of<ISequentialIdGenerator>()).CreationLedgerOf(user).ToQueryString();

        sql.ShouldContain("[main].[ListingCreations]");
        sql.ShouldContain("WHERE [l].[AuthorId] = @userId");
    }
}
