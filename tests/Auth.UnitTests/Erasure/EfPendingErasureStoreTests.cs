using Auth.Infrastructure.Erasure;
using Auth.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Auth.UnitTests.Erasure;

/// <summary>The shape of the pending-row queries (translated to SQL text only, never executed). The statements themselves are manual checks.</summary>
public sealed class EfPendingErasureStoreTests : IDisposable
{
    private readonly AuthDbContext _db = new(new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer(DesignTimeAuthDbContextFactory.PlaceholderConnectionString).Options);

    public void Dispose() => _db.Dispose();

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public void Pending_FiltersOnMainErasedAtIsNull_LikeTheFilteredIndex()
    {
        var sql = new EfPendingErasureStore(_db).Pending().ToQueryString();

        sql.ShouldContain("[auth].[UserErasures]");
        sql.ShouldContain("[u].[MainErasedAt] IS NULL");
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public void DueQuery_TakesAtMostTheLimit_OldestRequestFirst_AndOnlyDueRows()
    {
        var sql = new EfPendingErasureStore(_db).DueQuery(new DateTimeOffset(2026, 10, 27, 12, 0, 0, TimeSpan.Zero), 100).ToQueryString();

        sql.ShouldContain("TOP(@");
        sql.ShouldContain("[MainErasedAt] IS NULL");
        sql.ShouldContain("[NextAttemptAt] <= @");
        sql.ShouldContain("ORDER BY [u].[RequestedAt]");
        sql.ShouldNotContain("Email", Case.Insensitive);
    }
}
