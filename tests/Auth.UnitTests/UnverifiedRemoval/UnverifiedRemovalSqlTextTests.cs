using System.Reflection;
using Auth.Infrastructure.Erasure;
using Auth.Infrastructure.UnverifiedRemoval;

namespace Auth.UnitTests.UnverifiedRemoval;

/// <summary>
/// The SQL of the removal is pinned by text (FEAT-040, ADR-0043, 02-architecture 2.2 to 2.4): what a unit test cannot run (the real lock, the blocking, the
/// rows) is at least not allowed to drift. The behaviour itself is the manual check 9.2 on LocalDB.
/// </summary>
public sealed class UnverifiedRemovalSqlTextTests
{
    private static readonly BindingFlags _constants = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

    private static Dictionary<string, string> Sql(Type type) =>
        type.GetFields(_constants).Where(field => field.IsLiteral && field.FieldType == typeof(string) && field.Name.EndsWith("Sql", StringComparison.Ordinal))
            .ToDictionary(field => field.Name, field => (string)field.GetRawConstantValue()!);

    private static Dictionary<string, string> StoreSql => Sql(typeof(EfUnverifiedRemovalStore));

    private static Dictionary<string, string> ErasureSql => Sql(typeof(EfAccountErasureStore));

    private static string Store(string name) => StoreSql[name];

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S8")]
    public void TheRunClaim_ReadsTheSingleRowWithAnUpdateLock()
    {
        Store("LockRunStateSql").ShouldContain("WITH (UPDLOCK, ROWLOCK)");
        Store("LockRunStateSql").ShouldContain("[auth].[UnverifiedRemovalState]");
        Store("LockRunStateSql").ShouldContain("WHERE [Id] = 1");
        Store("SetRunSql").ShouldContain("WHERE [Id] = 1");
        Store("SetNextRunSql").ShouldContain("WHERE [Id] = 1");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-5/S1")]
    public void NoStatementMovesAMomentEarlier()
    {
        // Every statement that sets the moment to a value (not to NULL) carries a predicate that makes the new value later than the old one, or
        // only fills an empty one.
        foreach (var (name, sql) in StoreSql.Where(pair => pair.Value.Contains("SET [RemovalDueAt] = @", StringComparison.Ordinal)))
        {
            var allowed = sql.Contains("[RemovalDueAt] IS NULL", StringComparison.Ordinal) && !sql.Contains("[RemovalDueAt] <", StringComparison.Ordinal)
                || sql.Contains("[RemovalDueAt] < @floor", StringComparison.Ordinal) && sql.Contains("SET [RemovalDueAt] = @floor", StringComparison.Ordinal);
            allowed.ShouldBeTrue($"{name} must only fill an empty moment or move an earlier one to the floor");
        }

        Store("SetMomentSql").ShouldContain("[RemovalDueAt] IS NULL");
        Store("SetMomentSql").ShouldContain("[RemovalKept] = 0");
        Store("SetMomentSql").ShouldContain("[Id] = @id");
        Store("ShiftMomentsSql").ShouldBe("UPDATE [auth].[Users] SET [RemovalDueAt] = @floor WHERE [RemovalDueAt] IS NOT NULL AND [RemovalDueAt] < @floor");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-5/S1")]
    public void TheOnlyOtherWritesToTheMoment_ClearIt()
    {
        Store("ClearStaffMomentsSql").ShouldContain("SET [u].[RemovalDueAt] = NULL");
        Store("ClearStaffMomentsSql").ShouldContain("([r].[Name] IS NULL OR [r].[Name] <> @userRole)");
        Store("MarkKeptSql").ShouldBe("UPDATE [auth].[Users] SET [RemovalKept] = 1, [RemovalDueAt] = NULL WHERE [Id] = @id");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S9")]
    public void EveryUpdateHasAWhere_AndTheStoreHasNoDelete()
    {
        foreach (var (name, sql) in StoreSql.Where(pair => pair.Value.StartsWith("UPDATE", StringComparison.Ordinal)))
        {
            sql.ShouldContain(" WHERE ", customMessage: name);
        }

        StoreSql.Values.ShouldNotContain(sql => sql.Contains("DELETE", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S9")]
    public void TheLists_AreLimitedByTop_AndOrdered()
    {
        Store("ListWithoutMomentSql").ShouldContain("TOP (@take)");
        Store("ListWithoutMomentSql").ShouldContain("ORDER BY [u].[CreatedAt]");
        Store("ListWithoutMomentSql").ShouldContain("[u].[RemovalDueAt] IS NULL");
        Store("ListDueSql").ShouldContain("TOP (@take)");
        Store("ListDueSql").ShouldContain("ORDER BY [u].[RemovalDueAt]");
        Store("ListDueSql").ShouldContain("[u].[RemovalDueAt] <= @now");
        Store("CountDueSql").ShouldContain("[u].[RemovalDueAt] <= @now");
        Store("CountDueSql").ShouldNotContain("TOP");
    }

    [Theory]
    [Trait("AC", "FEAT-040/US-1/S5")]
    [InlineData("ListWithoutMomentSql")]
    [InlineData("ListDueSql")]
    [InlineData("CountDueSql")]
    public void TheListsAndTheCount_NarrowToTheCandidateRule(string name)
    {
        var sql = Store(name);

        sql.ShouldContain("[u].[EmailConfirmed] = 0");
        sql.ShouldContain("[u].[PasswordHash] IS NOT NULL");
        sql.ShouldContain("[u].[RemovalKept] = 0");
        sql.ShouldContain("[auth].[UserLogins]");
        sql.ShouldContain("([r].[Name] IS NULL OR [r].[Name] <> @userRole)");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S3")]
    public void TheFreshLinkQuestion_IsStrictlyLater()
    {
        Store("FreshLinkSql").ShouldContain("[IssuedAt] > @since");
        Store("FreshLinkSql").ShouldContain("[UserId] = @id");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S8")]
    public void TheClock_IsTheDatabaseClockInUtc()
    {
        Store("ClockSql").ShouldContain("SYSUTCDATETIME()");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S3")]
    public void TheLockedRead_TakesAnUpdateLockOnTheUserRow_AndHoldsNoAddressNoHash()
    {
        var sql = ErasureSql["LoadForRemovalSql"];

        sql.ShouldContain("WITH (UPDLOCK, ROWLOCK)");
        sql.ShouldContain("FROM [auth].[Users]");
        sql.ShouldContain("WHERE [Id] = @id");
        sql.ShouldContain("[auth].[UserLogins]");
        sql.ShouldNotContain("[Email]");
        sql.ShouldNotContain("[NormalizedEmail]");
        sql.ShouldNotContain("[UserName]");
        sql.ShouldNotContain("SELECT *");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S3")]
    public void TheDelete_RepeatsEveryProtection_AndIsKeyedById()
    {
        var sql = ErasureSql["DeleteUnverifiedUserSql"];

        sql.ShouldStartWith("DELETE FROM [auth].[Users] WHERE [Id] = @id");
        sql.ShouldContain("[EmailConfirmed] = 0");
        sql.ShouldContain("[RemovalKept] = 0");
        sql.ShouldContain("[PasswordHash] IS NOT NULL");
        sql.ShouldContain("[RemovalDueAt] IS NOT NULL AND [RemovalDueAt] <= @now");
        sql.ShouldContain("NOT EXISTS (SELECT 1 FROM [auth].[UserLogins]");
        sql.ShouldContain("([r].[Name] IS NULL OR [r].[Name] <> @userRole)");
        sql.Split("DELETE", StringSplitOptions.None).Length.ShouldBe(2, "exactly one DELETE statement, no second one");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S9")]
    public void EveryStatement_UsesParametersOnly_NoValueIsConcatenated()
    {
        foreach (var sql in StoreSql.Values.Concat(ErasureSql.Values))
        {
            sql.ShouldNotContain("'", customMessage: "no string literal; values travel as parameters");
        }
    }
}
