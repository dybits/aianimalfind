using Main.Application.Abstractions;
using Main.Domain.Email;
using Main.Infrastructure.Erasure;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Moq;

namespace Main.UnitTests.Erasure;

/// <summary>
/// The contact steps of the account erasure (FEAT-011 T17) that can be checked without a database: the shape of the delete statements
/// and the rows queued for the counterparts. That the real foreign keys let the deletes through in this order is a manual check.
/// </summary>
public sealed class EfErasureContactShapeTests : IDisposable
{
    private static readonly Guid _user = Guid.Parse("aaaaaaaa-0000-0000-0000-0000000000aa");
    private static readonly Guid _requesterA = Guid.Parse("aaaaaaaa-0000-0000-0000-0000000000b1");
    private static readonly DateTimeOffset _now = new(2026, 10, 28, 10, 0, 0, TimeSpan.Zero);

    private readonly MainDbContext _db = new DesignTimeMainDbContextFactory().CreateDbContext([]);
    private readonly Mock<ISequentialIdGenerator> _ids = new();

    public void Dispose() => _db.Dispose();

    private EfUserErasureStore Store() => new(_db, _ids.Object);

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public void ContactRequests_AreThoseWhereTheUserIsRequesterOrAuthorOrOwnsTheTarget()
    {
        var sql = Store().ContactRequestsOf(_user).ToQueryString();

        sql.ShouldContain("[main].[ContactRequests]");
        sql.ShouldContain("[c].[RequesterId] =");
        sql.ShouldContain("[c].[AuthorId] =");
        sql.ShouldContain("[main].[Listings]");
        sql.ShouldContain("[l].[AuthorId] =");
        sql.ShouldContain("[l].[Id] = [c].[TargetListingId]");
        sql.Split(" OR ").Length.ShouldBeGreaterThanOrEqualTo(3);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public void PendingMails_AreThoseWithTheUserAsRecipientOrCounterpart_PermanentlyFailedOnesIncluded()
    {
        var sql = Store().EmailRowsOf(_user).ToQueryString();

        sql.ShouldContain("[main].[EmailOutbox]");
        sql.ShouldContain("[e].[RecipientUserId] =");
        sql.ShouldContain("[e].[CounterpartUserId] =");
        var where = sql[sql.IndexOf("WHERE", StringComparison.Ordinal)..];
        where.ShouldNotContain("FailedAt");
        where.ShouldNotContain("LockedUntil");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public void TheCounterparts_AreTheDistinctRequestersOfOpenRequestsAskingTheUser_NeverTheUser()
    {
        var sql = Store().OpenRequestersAsking(_user).ToQueryString();

        sql.ShouldContain("DISTINCT");
        sql.ShouldContain("[c].[AuthorId] =");
        sql.ShouldContain("[c].[Status] = CAST(1 AS tinyint)");
        sql.ShouldContain("[c].[RequesterId] <>");
        sql.ShouldContain("SELECT DISTINCT [c].[RequesterId]");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public async Task TheNeutralMails_NameNoRequestAndNoCounterpart_OneRowPerRequester()
    {
        _ids.SetupSequence(i => i.NewId()).Returns(Guid.NewGuid()).Returns(Guid.NewGuid());

        var queued = await Store().QueueNeutralNotAcceptedAsync([_requesterA, _requesterA, Guid.Parse("aaaaaaaa-0000-0000-0000-0000000000b2")], _now, TestContext.Current.CancellationToken);

        queued.ShouldBe(2);
        var rows = _db.EmailOutbox.Local.ToList();
        rows.Count.ShouldBe(2);
        rows.ShouldAllBe(row => row.Kind == EmailKind.ContactNotAcceptedNeutral && row.ContactRequestId == null && row.CounterpartUserId == null && row.CreatedAt == _now);
        rows.Select(row => row.RecipientUserId).Distinct().Count().ShouldBe(2);
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public async Task TheNeutralMails_ForNobodyQueueNothing()
    {
        (await Store().QueueNeutralNotAcceptedAsync([], _now, TestContext.Current.CancellationToken)).ShouldBe(0);

        _db.EmailOutbox.Local.ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public void TheCounterparts_AlsoIncludeRequestersWhoseNotAcceptedMailIsStillUnsent_ButNotThoseAlreadyTold()
    {
        var sql = Store().OpenRequestersAsking(_user).ToQueryString();

        sql.ShouldContain("[main].[EmailOutbox]");
        sql.ShouldContain("[e].[ContactRequestId] = [c].[Id]");
        sql.ShouldContain("[e].[Kind] = CAST(3 AS tinyint)");
        sql.ShouldContain("[e].[RecipientUserId] = [c].[RequesterId]");
        sql.ShouldContain("[e].[FailedAt] IS NULL");
        sql.ShouldContain("SELECT DISTINCT [c].[RequesterId]");
    }
}
