using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.UnitTests.Persistence;

/// <summary>The shapes of the confirmation reads and the tracked add (FEAT-029 T6), read from <c>ToQueryString</c> without a database.</summary>
public sealed class EfMatchConfirmationsShapeTests : IDisposable
{
    private static readonly Guid _own = Guid.Parse("11111111-0000-0000-0000-000000000001");
    private static readonly Guid _other = Guid.Parse("11111111-0000-0000-0000-000000000002");
    private static readonly DateTimeOffset _now = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);

    private readonly MainDbContext _db = new DesignTimeMainDbContextFactory().CreateDbContext([]);

    public void Dispose() => _db.Dispose();

    [Fact]
    [Trait("AC", "FEAT-029/US-3/S1")]
    public void One_IsFilteredByBothKeyColumns()
    {
        var sql = new EfMatchConfirmations(_db).One(_own, _other).ToQueryString();

        sql.ShouldContain("[main].[MatchConfirmations]");
        sql.ShouldContain("[m].[ListingId] =");
        sql.ShouldContain("[m].[CounterpartListingId] =");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S1")]
    public void Many_SelectsTheCounterpartAndTheTimeOnly_ForOneListing()
    {
        var sql = new EfMatchConfirmations(_db).Many(_own, [_other, _own]).ToQueryString();

        sql.ShouldContain("[m].[ListingId] =");
        sql.ShouldContain("[m].[CounterpartListingId] IN (");
        sql.ShouldContain("[m].[ConfirmedAt]");
        sql.ShouldNotContain("[m].[MatchKind]");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-3/S1")]
    public async Task GetMany_WithNoCounterparts_AnswersEmptyWithoutAQuery()
    {
        var found = await new EfMatchConfirmations(_db).GetManyAsync(_own, [], TestContext.Current.CancellationToken);

        found.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-3/S1")]
    public void Add_OnlyTracksTheRow_NothingIsWrittenBeforeTheUnitOfWorkSaves()
    {
        new EfMatchConfirmations(_db).Add(Main.Domain.Matching.MatchConfirmation.Create(_own, _other, Main.Domain.Matching.MatchConfirmationKind.Chip, _now));

        _db.MatchConfirmations.Local.Count.ShouldBe(1);
        _db.ChangeTracker.Entries().Single().State.ShouldBe(EntityState.Added);
    }
}
