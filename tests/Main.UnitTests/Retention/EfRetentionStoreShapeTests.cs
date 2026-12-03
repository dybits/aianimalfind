using Main.Infrastructure.Persistence;
using Main.Infrastructure.Retention;
using Microsoft.EntityFrameworkCore;

namespace Main.UnitTests.Retention;

/// <summary>
/// The shape of the retention queries, read from <c>ToQueryString</c> without a database (ADR-0006): they use the predicates of the filtered index <c>IX_Listings_RetentionDue</c>, are capped
/// and read the author's verified snapshot. Running them is the manual check M-28.2.
/// </summary>
public sealed class EfRetentionStoreShapeTests : IDisposable
{
    private static readonly DateTimeOffset _now = new(2027, 6, 2, 9, 30, 0, TimeSpan.Zero);

    private readonly MainDbContext _db = new DesignTimeMainDbContextFactory().CreateDbContext([]);

    public void Dispose() => _db.Dispose();

    [Fact]
    [Trait("AC", "FEAT-028/US-5/S2")]
    public void ClosedWithoutDate_ReadsOnlyClosedNotDeletedRowsWithoutADate_OldestCloseFirst_Capped()
    {
        var sql = new EfRetentionStore(_db).ClosedWithoutDate(200).ToQueryString();

        sql.ShouldContain("[l].[Status] = CAST(2 AS tinyint)");
        sql.ShouldContain("[l].[IsDeleted] = CAST(0 AS bit)");
        sql.ShouldContain("[l].[RetentionDueAt] IS NULL");
        sql.ShouldContain("ORDER BY [l].[ClosedAt]");
        sql.ShouldContain("TOP(@p)");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S1")]
    public void WarningWindow_UsesTheFilteredIndexPredicate_AndOnlyMailableAuthorsWithoutAPendingWarning()
    {
        var sql = new EfRetentionStore(_db).InWarningWindow(_now.AddDays(7)).ToQueryString();

        sql.ShouldContain("[l].[Status] = CAST(2 AS tinyint)");
        sql.ShouldContain("[l].[IsDeleted] = CAST(0 AS bit)");
        sql.ShouldContain("[l].[RetentionDueAt] IS NOT NULL");
        sql.ShouldContain("[l].[RetentionDueAt] <= @horizon");
        sql.ShouldContain("[l].[RetentionNoticeAt] IS NULL");
        sql.ShouldContain("[a].[EmailVerified] = CAST(1 AS bit)");
        sql.ShouldContain("[a].[ErasedAt] IS NULL");
        sql.ShouldContain("NOT EXISTS");
        sql.ShouldContain("[e].[Kind] = CAST(60 AS tinyint)");
        sql.ShouldContain("[e].[FailedAt] IS NULL");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S1")]
    public void Due_NeedsTheDateReached_AndEitherTheNoticeOrAnAuthorWhoCannotBeMailed_OldestDateFirst_Capped()
    {
        var sql = new EfRetentionStore(_db).Due(_now, 200).ToQueryString();

        sql.ShouldContain("[l].[RetentionDueAt] <= @now");
        sql.ShouldContain("[l].[RetentionNoticeAt] IS NOT NULL OR NOT EXISTS");
        sql.ShouldContain("[a].[EmailVerified] = CAST(1 AS bit)");
        sql.ShouldContain("ORDER BY [l].[RetentionDueAt]");
        sql.ShouldContain("TOP(@p)");
        sql.ShouldContain("[l].[Status] = CAST(2 AS tinyint)", Case.Sensitive, "Removed and Active are never offered: the clock is suspended by the status");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S3")]
    public void Mailable_IsTheVerifiedSnapshotOfALiveAuthor()
    {
        var sql = new EfRetentionStore(_db).Mailable().ToQueryString();

        sql.ShouldContain("[a].[EmailVerified] = CAST(1 AS bit)");
        sql.ShouldContain("[a].[ErasedAt] IS NULL");
    }

    [Fact]
    [Trait("AC", "FEAT-028/NFR-Observability")]
    public void Backlog_CountsOverdueClosedListingsAndTakesTheOldestDate()
    {
        var sql = new EfRetentionStore(_db).Backlog(_now).ToQueryString();

        sql.ShouldContain("COUNT(*)");
        sql.ShouldContain("MIN([l0].[RetentionDueAt])");
        sql.ShouldContain("[l].[RetentionDueAt] <= @now");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S1")]
    public void WarningAuthors_GroupByAuthor_OrderByTheKey_ThenCap_ThenProject_AndTranslateToSqlServer()
    {
        // Regression of D-4: ordering by a member of the projected constructor could not be translated and the pass never warned anyone.
        var sql = new EfRetentionStore(_db).WarningAuthors(_now.AddDays(7), 200).ToQueryString();

        sql.ShouldContain("GROUP BY [l].[AuthorId]");
        sql.ShouldContain("COUNT(*)");
        sql.ShouldContain("ORDER BY [l].[AuthorId]");
        sql.ShouldContain("TOP(@p)");
        sql.ShouldContain("[l].[RetentionNoticeAt] IS NULL");
        sql.ShouldContain("NOT EXISTS");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-3/S3")]
    public void MailableAuthor_IsOneKeyLookup_OfTheVerifiedSnapshot()
    {
        var sql = new EfRetentionStore(_db).MailableAuthor(Guid.Parse("11111111-2222-3333-4444-555555555555")).ToQueryString();

        sql.ShouldContain("[a].[UserId] = @authorId");
        sql.ShouldContain("[a].[EmailVerified] = CAST(1 AS bit)");
        sql.ShouldContain("[a].[ErasedAt] IS NULL");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-2/S7")]
    public void NoEndpointRunsTheRetention_NoRouteMapsToIt()
    {
        var api = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Services", "Main", "Main.Api"));

        Directory.EnumerateFiles(api, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(File.ReadAllText)
            .ShouldNotContain(text => text.Contains("IListingRetentionPass", StringComparison.Ordinal) || text.Contains("RetentionPass", StringComparison.Ordinal) || text.Contains("IListingRetentionSignal", StringComparison.Ordinal));
    }
}
