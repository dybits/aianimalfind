using Main.Application.Abstractions;
using Main.Infrastructure.Erasure;
using Main.Infrastructure.Outbox;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace Main.UnitTests.Retention;

/// <summary>
/// The shape of the purge statements, read from <c>ToQueryString</c> without a database (ADR-0006): indexed key predicates, the row lock, the anti-join of the orphan backstop. Running
/// them (<c>ExecuteDelete</c>/<c>ExecuteUpdate</c>, the trigger, the filtered indexes) is the manual check M-28.1 against the dev database.
/// </summary>
public sealed class EfListingPurgeStoreShapeTests : IDisposable
{
    private static readonly Guid _listing = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private readonly MainDbContext _db = new DesignTimeMainDbContextFactory().CreateDbContext([]);

    public void Dispose() => _db.Dispose();

    private EfListingPurgeStore Store() =>
        new(_db, Mock.Of<IUnitOfWork>(), Mock.Of<ISequentialIdGenerator>(), new OutboxWriter(_db));

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S1")]
    public void Queue_ReadsOnlySoftDeletedRows_OldestFirst_WithACap()
    {
        var sql = Store().Queue(200).ToQueryString();

        sql.ShouldContain("WHERE [l].[IsDeleted] = CAST(1 AS bit)");
        sql.ShouldContain("ORDER BY [l].[DeletedAt]");
        sql.ShouldContain("TOP(@p)");
        sql.ShouldNotContain("[Description]");
        sql.ShouldNotContain("[ChipNumber]");
        sql.ShouldNotContain("[Location]");
    }

    [Fact]
    [Trait("AC", "FEAT-028/NFR-Observability")]
    public void Backlog_CountsSoftDeletedRows_AndTakesTheOldestDeletion()
    {
        var sql = Store().Backlog().ToQueryString();

        sql.ShouldContain("COUNT(*)");
        sql.ShouldContain("MIN([l0].[DeletedAt])");
        sql.ShouldContain("[IsDeleted] = CAST(1 AS bit)");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S5")]
    public void LockRow_TakesAnUpdateLockOnOneRowByKey_WithTheIdAsAParameter()
    {
        var sql = Store().LockRow(_listing).ToQueryString();

        sql.ShouldContain("WITH (UPDLOCK, ROWLOCK)");
        sql.ShouldContain("WHERE [Id] = @p0");
        sql.ShouldContain("'11111111-2222-3333-4444-555555555555'");
        sql.ShouldContain("[IsDeleted] AS [Value]");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S2")]
    public void RequestsAbout_SelectsByTheTargetListing()
    {
        var sql = Store().RequestsAbout(_listing).ToQueryString();

        sql.ShouldContain("[main].[ContactRequests]");
        sql.ShouldContain("WHERE [c].[TargetListingId] = @listingId");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S2")]
    public void RequestersWithUnsentNotAccepted_LooksForAPendingNotAcceptedMailOfThatRequestAndRequester()
    {
        var sql = Store().RequestersWithUnsentNotAccepted(_listing).ToQueryString();

        sql.ShouldContain("[main].[EmailOutbox]");
        sql.ShouldContain("[e].[ContactRequestId] = [c].[Id]");
        sql.ShouldContain("[e].[RecipientUserId] = [c].[RequesterId]");
        sql.ShouldContain("[e].[FailedAt] IS NULL");
        sql.ShouldContain("DISTINCT");
        sql.ShouldContain("[c].[TargetListingId] = @listingId");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S3")]
    public void OrphanReports_AreFoundByAnAntiJoinOnTheListingKey()
    {
        var sql = Store().OrphanReports().ToQueryString();

        sql.ShouldContain("NOT EXISTS");
        sql.ShouldContain("[main].[Listings]");
        sql.ShouldContain("= [l].[ListingId]");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S1")]
    public void OutboxMessagesNaming_ForThePurge_MatchesTheStateChangeTypeAndTheListingId()
    {
        var sql = ErasureQueries.OutboxMessagesNaming(_db, OutboxWriter.ListingStateChangedType, [_listing]).ToQueryString();

        sql.ShouldContain("[Type] = 'ListingStateChangedV1'");
        sql.ShouldContain("11111111-2222-3333-4444-555555555555");
        sql[sql.IndexOf("WHERE", StringComparison.Ordinal)..].ShouldNotContain("DispatchedAt");
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S6")]
    public void ErasureAndPurge_ShareOneImplementationOfTheMatchDataAndOutboxStatements()
    {
        var erasure = new EfUserErasureStore(_db, Mock.Of<ISequentialIdGenerator>()).ListingStateMessages([_listing]).ToQueryString();
        var shared = ErasureQueries.OutboxMessagesNaming(_db, OutboxWriter.ListingStateChangedType, [_listing]).ToQueryString();

        erasure.ShouldBe(shared);
        EfUserErasureStore.OutboxBatchSize.ShouldBe(ErasureQueries.OutboxBatchSize);
    }

    [Fact]
    [Trait("AC", "FEAT-028/NFR-Data")]
    public void TheStore_NeverTouchesTheModerationAuditRows()
    {
        var source = File.ReadAllText(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Services", "Main", "Main.Infrastructure", "Erasure", "EfListingPurgeStore.cs")));

        source.ShouldNotContain("ModerationActions", Case.Sensitive);
        source.ShouldContain("never touched", Case.Insensitive);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-1/S1")]
    public void TheInlinePurgeQueries_TranslateToSqlServer_WithKeyPredicates()
    {
        var store = Store();

        var ledger = store.ExpiredCreations(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero)).ToQueryString();
        ledger.ShouldContain("[main].[ListingCreations]");
        ledger.ShouldContain("[l].[CreatedAt] < @olderThan");

        store.AttachmentsNaming(_listing).ToQueryString().ShouldContain("[c].[ListingId] = @listingId");
        store.CommentedReportsOf(_listing).ToQueryString().ShouldContain("[l].[Comment] IS NOT NULL");
        store.OpenReportsOf(_listing).ToQueryString().ShouldContain("[l].[ResolvedAt] IS NULL");

        var deleted = store.DeletedListing(_listing).ToQueryString();
        deleted.ShouldContain("[l].[Id] = @listingId");
        deleted.ShouldContain("[l].[IsDeleted] = CAST(1 AS bit)");
    }
}
