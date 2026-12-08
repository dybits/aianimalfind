using Main.Application.Moderation.MatchFeedback;
using Main.Infrastructure;
using Main.Infrastructure.Persistence;
using Main.UnitTests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Main.UnitTests.Persistence;

/// <summary>The shapes of the two weekly match feedback reads (FEAT-034), read from <c>ToQueryString</c> without a database.</summary>
public sealed class EfMatchFeedbackQueriesTests : IDisposable
{
    private static readonly DateTimeOffset _from = new(2026, 9, 21, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset _to = new(2026, 12, 14, 0, 0, 0, TimeSpan.Zero);

    private readonly MainDbContext _db = new DesignTimeMainDbContextFactory().CreateDbContext([]);

    public void Dispose() => _db.Dispose();

    [Fact]
    [Trait("AC", "FEAT-034/BR-2")]
    public void ConfirmationsQuery_HasAHalfOpenRange_AndProjectsOnlyTheTimestamp()
    {
        var sql = new EfMatchFeedbackQueries(_db).ConfirmationsQuery(_from, _to).ToQueryString();

        sql.ShouldContain("[main].[MatchConfirmations]");
        sql.ShouldContain("[m].[ConfirmedAt] >=");
        sql.ShouldContain("[m].[ConfirmedAt] <");
        sql.ShouldContain("SELECT [m].[ConfirmedAt]");
        sql.ShouldNotContain("MatchKind");
        sql.ShouldNotContain("ORDER BY");
        sql.ShouldNotContain("TOP(");
    }

    [Fact]
    [Trait("AC", "FEAT-034/BR-2")]
    public void DismissalsQuery_HasAHalfOpenRange_AndProjectsOnlyTheTimestamp()
    {
        var sql = new EfMatchFeedbackQueries(_db).DismissalsQuery(_from, _to).ToQueryString();

        sql.ShouldContain("[main].[MatchDismissals]");
        sql.ShouldContain("[m].[DismissedAt] >=");
        sql.ShouldContain("[m].[DismissedAt] <");
        sql.ShouldContain("SELECT [m].[DismissedAt]");
        sql.ShouldNotContain("ORDER BY");
        sql.ShouldNotContain("TOP(");
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S7")]
    public void ConfirmationsQuery_LeavesOutRowsOfADeletedOwnOrCounterpartListing()
    {
        var sql = new EfMatchFeedbackQueries(_db).ConfirmationsQuery(_from, _to).ToQueryString();

        sql.ShouldContain("NOT EXISTS");
        sql.ShouldContain("[l].[IsDeleted] = CAST(1 AS bit)");
        sql.ShouldContain("[l].[Id] = [m].[ListingId]");
        sql.ShouldContain("[l].[Id] = [m].[CounterpartListingId]");
    }

    [Fact]
    [Trait("AC", "FEAT-034/US-1/S7")]
    public void DismissalsQuery_LeavesOutRowsOfADeletedOwnOrCounterpartListing()
    {
        var sql = new EfMatchFeedbackQueries(_db).DismissalsQuery(_from, _to).ToQueryString();

        sql.ShouldContain("NOT EXISTS");
        sql.ShouldContain("[l].[IsDeleted] = CAST(1 AS bit)");
        sql.ShouldContain("[l].[Id] = [m].[ListingId]");
        sql.ShouldContain("[l].[Id] = [m].[CounterpartListingId]");
    }

    [Fact]
    [Trait("AC", "FEAT-034/NFR-Wiring")]
    public void Port_IsRegisteredInTheContainer()
    {
        using var provider = new ServiceCollection().AddLogging().AddMainInfrastructure(TestConfiguration.Build(), TestHostEnvironment.Development()).BuildServiceProvider();
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<IMatchFeedbackQueries>().ShouldBeOfType<EfMatchFeedbackQueries>();
    }
}
