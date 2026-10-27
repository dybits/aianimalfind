using Auth.Infrastructure.Erasure;
using Auth.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace Auth.UnitTests.Erasure;

/// <summary>
/// What can be pinned about the SQL side of the erasure without a database: the user delete is one set-based statement filtered
/// by the id. The cascades and the real primary key violation are manual checks.
/// </summary>
public sealed class EfAccountErasureStoreTests : IDisposable
{
    private readonly AuthDbContext _db = new(new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer(DesignTimeAuthDbContextFactory.PlaceholderConnectionString).Options);

    public void Dispose() => _db.Dispose();

    [Fact]
    [Trait("AC", "FEAT-010/US-1/S1")]
    public void DeleteUserQuery_SelectsExactlyTheOneUserById_WithABoundParameter_AndTracksNothing()
    {
        var id = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var store = new EfAccountErasureStore(_db, Mock.Of<IUniqueConstraintDetector>());

        var sql = store.DeleteUserQuery(id).ToQueryString();

        sql.ShouldContain("[auth].[Users]");
        sql.ShouldContain("WHERE [u].[Id] = @");
        sql.ShouldContain("DECLARE @", customMessage: "the id is a declared parameter, not part of the statement text");
        sql.Split("WHERE")[1].ShouldNotContain("11111111-2222-3333-4444-555555555555");
        _db.ChangeTracker.Entries().ShouldBeEmpty();
    }
}
