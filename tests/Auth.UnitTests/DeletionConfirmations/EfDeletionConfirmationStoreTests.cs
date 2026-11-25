using Auth.Infrastructure.DeletionConfirmations;
using Auth.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Auth.UnitTests.DeletionConfirmations;

/// <summary>The shape of the confirmation queries (translated to SQL text only, never executed). The statements themselves are manual checks.</summary>
public sealed class EfDeletionConfirmationStoreTests : IDisposable
{
    private readonly AuthDbContext _db = new(new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer(DesignTimeAuthDbContextFactory.PlaceholderConnectionString).Options);

    public void Dispose() => _db.Dispose();

    private EfDeletionConfirmationStore NewStore() => new(_db, Options.Create(new DeletionConfirmationOptions()), new DeletionConfirmationBacklog());

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S3")]
    public void CompletedButNotDue_JoinsTheErasureRowThatMainConfirmed_AndReadsNoAddress()
    {
        var sql = NewStore().CompletedButNotDue().ToQueryString();

        sql.ShouldContain("[auth].[DeletionConfirmations]");
        sql.ShouldContain("[auth].[UserErasures]");
        sql.ShouldContain("JOIN");
        sql.ShouldContain("[ErasureCompletedAt] IS NULL");
        sql.ShouldContain("[MainErasedAt] IS NOT NULL");
        sql.ShouldNotContain("Email", Case.Insensitive);
        _db.ChangeTracker.Entries().ShouldBeEmpty();
    }

    private static readonly DateTimeOffset _now = new(2026, 11, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S7")]
    public void Expired_SelectsNoAddress_AndFiltersOnTheDeleteByIndex()
    {
        var sql = NewStore().Expired(_now).ToQueryString();

        sql.ShouldContain("[DeleteBy] <= @");
        sql.ShouldContain("ORDER BY [d].[DeleteBy]");
        sql.ShouldNotContain("Email", Case.Insensitive);
        sql.ShouldNotContain("MessageId");
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S6")]
    public void Due_FiltersLikeTheFilteredIndex_OldestNextAttemptFirst_AtMostTheAllowance()
    {
        var sql = NewStore().Due(_now, 2).ToQueryString();

        sql.ShouldContain("TOP(@");
        sql.ShouldContain("[d].[ErasureCompletedAt] IS NOT NULL");
        sql.ShouldContain("[d].[NextAttemptAt] <= @");
        sql.ShouldContain("[d].[DeleteBy] > @");
        sql.ShouldContain("[d].[LockedUntil] IS NULL OR [d].[LockedUntil] <= @");
        sql.ShouldContain("ORDER BY [d].[NextAttemptAt], [d].[UserId]");
        _db.ChangeTracker.Entries().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-1/S6")]
    public void Held_MatchesTheRowOnlyWhileTheLeaseIsTheCallers()
    {
        var sql = NewStore().Held(Guid.Parse("11111111-2222-3333-4444-555555555555"), _now).ToQueryString();

        sql.ShouldContain("[d].[UserId] = @");
        sql.ShouldContain("[d].[LockedUntil] = @");
        sql.Split("WHERE")[1].ShouldNotContain("11111111-2222-3333-4444-555555555555");
    }

    [Fact]
    [Trait("AC", "FEAT-012/US-2/S1")]
    public void Summary_IsOneGroupedQueryWithoutTheAddress()
    {
        var sql = NewStore().Summary().ToQueryString();

        sql.ShouldContain("COUNT(");
        sql.ShouldContain("MIN(");
        sql.ShouldContain("[ErasureCompletedAt]");
        sql.ShouldContain("[DeleteBy]");
        sql.ShouldNotContain("Email", Case.Insensitive);
    }

    [Theory]
    [Trait("AC", "FEAT-012/US-1/S11")]
    [InlineData("ServiceUnavailable", "ServiceUnavailable")]
    [InlineData("Rate.Limit-1_x", "Rate.Limit-1_x")]
    [InlineData("bad code@example.test", "bad_code_example.test")]
    [InlineData("line\r\nbreak", "line__break")]
    [InlineData("a b/c\\d", "a_b_c_d")]
    public void Capped_ReplacesEveryCharacterOutsideTheAllowedSet(string code, string expected)
    {
        EfDeletionConfirmationStore.Capped(code).ShouldBe(expected);
    }

    [Theory]
    [InlineData(10, 10)]
    [InlineData(64, 64)]
    [InlineData(100, 64)]
    public void Capped_KeepsAtMostTheColumnLength(int length, int expected)
    {
        EfDeletionConfirmationStore.Capped(new string('x', length)).Length.ShouldBe(expected);
    }
}
