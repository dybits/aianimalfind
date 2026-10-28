using Main.Infrastructure.Email;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.UnitTests.Email;

/// <summary>
/// The shape of the outbox and address queries, read from <c>ToQueryString</c> without a database (FEAT-011 T9): which rows may be taken,
/// the order, the lease conditions, and that an erased account yields no address. Running the statements (the conditional lease
/// update, the filtered index) is the manual check in <c>manual-checks.md</c>.
/// </summary>
public sealed class EfEmailQueryShapeTests : IDisposable
{
    private static readonly DateTimeOffset _now = new(2026, 10, 28, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid _user = Guid.Parse("aaaaaaaa-0000-0000-0000-0000000000aa");

    private readonly MainDbContext _db = new DesignTimeMainDbContextFactory().CreateDbContext([]);

    public void Dispose() => _db.Dispose();

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Reliability")]
    public void Due_TakesOnlyRowsThatAreRetried_DueAndNotLeased()
    {
        var sql = new EfEmailOutboxStore(_db).Due(_now, 5).ToQueryString();

        sql.ShouldContain("[FailedAt] IS NULL");
        sql.ShouldContain("[NextAttemptAt] <=");
        sql.ShouldContain("[LockedUntil] IS NULL OR");
        sql.ShouldContain("[LockedUntil] <=");
        sql.ShouldContain("[main].[EmailOutbox]");
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Reliability")]
    public void Due_OrdersContactAcceptedFirst_ThenOldestFirst_ThenByKey()
    {
        var sql = new EfEmailOutboxStore(_db).Due(_now, 5).ToQueryString();

        var order = sql[sql.IndexOf("ORDER BY", StringComparison.Ordinal)..];
        order.ShouldContain("[Kind] = CAST(2 AS tinyint) THEN 0");
        order.IndexOf("[CreatedAt]", StringComparison.Ordinal).ShouldBeGreaterThan(order.IndexOf("THEN 0", StringComparison.Ordinal));
        order.IndexOf("[Id]", StringComparison.Ordinal).ShouldBeGreaterThan(order.IndexOf("[CreatedAt]", StringComparison.Ordinal));
        sql.ShouldContain("TOP(@");
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Reliability")]
    public void Due_SelectsIdsAndTimesOnly_NoAddressColumnExists()
    {
        var sql = new EfEmailOutboxStore(_db).Due(_now, 5).ToQueryString();

        foreach (var column in new[] { "Id", "MessageId", "Kind", "RecipientUserId", "CounterpartUserId", "ContactRequestId", "Attempts", "CreatedAt" })
        {
            sql.ShouldContain($"[{column}]");
        }

        sql.ShouldNotContain("Email]");
        sql.ShouldNotContain("[Authors]");
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-Reliability")]
    public void Held_MatchesOnlyWhileThisDispatchersLeaseIsStillOnTheRow()
    {
        var sql = new EfEmailOutboxStore(_db).Held(7, _now).ToQueryString();

        sql.ShouldContain("[Id] =");
        sql.ShouldContain("[FailedAt] IS NULL");
        sql.ShouldContain("[LockedUntil] =");
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-NoIdleDb")]
    public void Summary_CountsOnlyRowsThatAreStillRetried_AndWakesAtTheLaterOfNextAttemptAndLease()
    {
        var sql = new EfEmailOutboxStore(_db).Summary().ToQueryString();

        sql.ShouldContain("[FailedAt] IS NULL");
        sql.ShouldContain("COUNT(*)");
        sql.ShouldContain("MIN([e0].[CreatedAt])");
        sql.ShouldContain("[LockedUntil]");
        sql.ShouldContain("[NextAttemptAt]");
        sql.ShouldContain("CASE");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public void Address_IsOnlyTakenFromALiveAuthor_SoAnErasedAccountYieldsNone()
    {
        var sql = new EfEmailAddressLookup(_db).Address(_user).ToQueryString();

        sql.ShouldContain("[main].[Authors]");
        sql.ShouldContain("[ErasedAt] IS NULL");
        sql.ShouldContain("[Email] IS NOT NULL");
        sql.ShouldContain("[UserId] =");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public void LiveAccounts_AreCountedFromAuthorsWithoutErasureAndWithAnAddress_ForTheRecheckBeforeSending()
    {
        var sql = new EfEmailAddressLookup(_db).LiveCount([_user, Guid.NewGuid()]).ToQueryString();

        sql.ShouldContain("[main].[Authors]");
        sql.ShouldContain("[ErasedAt] IS NULL");
        sql.ShouldContain("[Email] IS NOT NULL");
        sql.ShouldContain("IN (");
    }
}
