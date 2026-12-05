using System.Reflection;
using Main.Domain.Authors;
using Main.Infrastructure.Erasure;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.UnitTests.Erasure;

/// <summary>
/// The shape of the erasure queries, read from <c>ToQueryString</c> without a database: what the outbox match looks for, that it is
/// parameter-free of user input, that the report delete follows the listing owner, and the due query of the retrier. Running the
/// statements (<c>ExecuteDelete</c>/<c>ExecuteUpdate</c>) is the manual check against the dev database.
/// </summary>
public sealed class EfErasureQueryShapeTests : IDisposable
{
    private static readonly Guid _user = Guid.Parse("aaaaaaaa-0000-0000-0000-0000000000aa");
    private static readonly Guid _l1 = Guid.Parse("11111111-2222-3333-4444-555555555551");
    private static readonly Guid _l2 = Guid.Parse("11111111-2222-3333-4444-555555555552");

    private readonly MainDbContext _db = new DesignTimeMainDbContextFactory().CreateDbContext([]);

    public void Dispose() => _db.Dispose();

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S7")]
    public void ListingStateMessages_MatchTheTypeAndEachListingIdInThePayload()
    {
        var sql = new EfUserErasureStore(_db, Moq.Mock.Of<Main.Application.Abstractions.ISequentialIdGenerator>()).ListingStateMessages([_l1, _l2]).ToQueryString();

        sql.ShouldContain("[Type] = 'ListingStateChangedV1'");
        sql.ShouldContain("11111111-2222-3333-4444-555555555551");
        sql.ShouldContain("11111111-2222-3333-4444-555555555552");
        sql.ShouldContain("listingId");
        sql.ShouldContain("OR");
        sql.ShouldContain("DECLARE @", Case.Sensitive, "the needles are bound as parameters, so the plan is reused whatever the ids are");
        sql[sql.IndexOf("WHERE", StringComparison.Ordinal)..].ShouldNotContain("DispatchedAt", Case.Sensitive, "dispatched rows hold the exact point as well");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-4/S1")]
    public void MatchConfirmations_AreDeletedInBothDirections_ByKeyColumnsOnly()
    {
        var sql = ErasureQueries.ConfirmationsOf(_db, [_l1, _l2]).ToQueryString();

        sql.ShouldContain("[main].[MatchConfirmations]");
        sql.ShouldContain("[m].[ListingId] IN (");
        sql.ShouldContain("[m].[CounterpartListingId] IN (");
        sql.ShouldContain(" OR ");
        sql.ShouldContain("11111111-2222-3333-4444-555555555551");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-4/S1")]
    public async Task DeleteMatchData_WithNoListings_DeletesNothingAndNeverTouchesTheDatabase()
    {
        var deleted = await ErasureQueries.DeleteMatchDataAsync(_db, [], TestContext.Current.CancellationToken);

        deleted.ShouldBe(0);
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-4/S1")]
    public void BothErasureAndPurge_ReachTheConfirmationDeleteThroughTheOneSharedStatement()
    {
        var source = File.ReadAllText(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Services", "Main", "Main.Infrastructure", "Erasure", "ErasureQueries.cs")));

        source.ShouldContain("ConfirmationsOf(db, batch).ExecuteDeleteAsync");
        File.ReadAllText(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Services", "Main", "Main.Infrastructure", "Erasure", "EfUserErasureStore.cs"))).ShouldContain("ErasureQueries.DeleteMatchDataAsync");
        File.ReadAllText(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Services", "Main", "Main.Infrastructure", "Erasure", "EfListingPurgeStore.cs"))).ShouldContain("ErasureQueries.DeleteMatchDataAsync");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S7")]
    public void ListingStateMessages_OneListing_HasNoOr()
    {
        var sql = new EfUserErasureStore(_db, Moq.Mock.Of<Main.Application.Abstractions.ISequentialIdGenerator>()).ListingStateMessages([_l1]).ToQueryString();

        sql.ShouldContain("11111111-2222-3333-4444-555555555551");
        sql.ShouldNotContain(" OR ");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S7")]
    public void ListingStateMessages_NoIds_MatchesNothing()
    {
        var sql = new EfUserErasureStore(_db, Moq.Mock.Of<Main.Application.Abstractions.ISequentialIdGenerator>()).ListingStateMessages([]).ToQueryString();

        sql.ShouldContain("WHERE 0 = 1");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S7")]
    public void ListingStateMessages_NeedleIsTheLowercaseDashedGuid_AsTheOutboxWriterSerialisesIt()
    {
        var upper = Guid.Parse("ABCDEF01-2345-6789-ABCD-EF0123456789");

        var sql = new EfUserErasureStore(_db, Moq.Mock.Of<Main.Application.Abstractions.ISequentialIdGenerator>()).ListingStateMessages([upper]).ToQueryString();

        sql.ShouldContain("abcdef01-2345-6789-abcd-ef0123456789");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S7")]
    public void TheMatchNeedle_IsExactlyWhatTheOutboxWriterWrites()
    {
        var writer = new Main.Infrastructure.Outbox.OutboxWriter(_db);
        var listing = Main.Domain.Listings.Listing.Create(TestSupport.ListingBuilder.New(photos: 1), TestSupport.ListingBuilder.Now);
        writer.AddListingStateChanged(listing.Id, TestSupport.ListingBuilder.Now);

        var payload = _db.OutboxMessages.Local.Single().Payload;

        payload.ShouldContain($"\"listingId\":\"{listing.Id:D}\"");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S1")]
    public void ReportsAboutListingsOf_FollowTheListingOwner()
    {
        var sql = new EfUserErasureStore(_db, Moq.Mock.Of<Main.Application.Abstractions.ISequentialIdGenerator>()).ReportsAboutListingsOf(_user).ToQueryString();

        sql.ShouldContain("[main].[Listings]");
        sql.ShouldContain("[AuthorId]");
    }

    [Fact]
    [Trait("AC", "FEAT-010/US-2/S1")]
    public void ListingIds_AreTheOwnersListingsOfAnyStatus_SoSoftDeletedOnesAreIncluded()
    {
        var sql = new EfUserErasureStore(_db, Moq.Mock.Of<Main.Application.Abstractions.ISequentialIdGenerator>()).ListingIds(_user).ToQueryString();

        sql.ShouldContain("[AuthorId] = @");
        sql.ShouldNotContain("IsDeleted");
        sql.ShouldNotContain("Status");
    }

    [Fact]
    [Trait("AC", "FEAT-010/NFR-Retry")]
    public void Due_TakesTheOldestRequestsFirstAndOnlyThoseDue()
    {
        var sql = new EfPhotoFolderErasureStore(_db).Due(TestSupport.ListingBuilder.Now, 100).ToQueryString();

        sql.ShouldContain("[NextAttemptAt] <= @");
        sql.ShouldContain("ORDER BY [p].[RequestedAt], [p].[ListingId]");
        sql.ShouldContain("TOP(@");
    }

    [Fact]
    public async Task AddFolderErasures_NoIds_TouchesNothing()
    {
        await new EfUserErasureStore(_db, Moq.Mock.Of<Main.Application.Abstractions.ISequentialIdGenerator>()).AddFolderErasuresAsync([], TestSupport.ListingBuilder.Now, TestContext.Current.CancellationToken);

        _db.PhotoFolderErasures.Local.ShouldBeEmpty();
    }

    [Fact]
    public void TheStoresAreInternal_SoOnlyTheApplicationPortsAreTheSurface()
    {
        typeof(EfUserErasureStore).IsPublic.ShouldBeFalse();
        typeof(EfPhotoFolderErasureStore).IsPublic.ShouldBeFalse();
        typeof(EfUserErasureStore).GetCustomAttribute<System.Runtime.CompilerServices.CompilerGeneratedAttribute>().ShouldBeNull();
        typeof(Author).Assembly.GetName().Name.ShouldBe("Main.Domain");
    }
}
