using Main.Infrastructure.ContactRequests;
using Main.Infrastructure.Email;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.UnitTests.ContactRequests;

/// <summary>The shape of the write-side queries and the e-mail context read, without a database (FEAT-011 T18). Running them is a manual check.</summary>
public sealed class EfContactRepositoryShapeTests : IDisposable
{
    private static readonly Guid _user = Guid.Parse("aaaaaaaa-0000-0000-0000-0000000000aa");
    private static readonly Guid _listing = Guid.Parse("11111111-0000-0000-0000-000000000001");
    private static readonly DateTimeOffset _now = new(2026, 10, 28, 10, 0, 0, TimeSpan.Zero);

    private readonly MainDbContext _db = new DesignTimeMainDbContextFactory().CreateDbContext([]);

    public void Dispose() => _db.Dispose();

    [Fact]
    [Trait("AC", "FEAT-011/ADR-0022")]
    public void OpenForTarget_IsStoredOpenRequestsAboutTheListing()
    {
        var sql = new EfContactRequestRepository(_db).OpenForTarget(_listing).ToQueryString();

        sql.ShouldContain("[c].[TargetListingId] =");
        sql.ShouldContain("[c].[Status] = CAST(1 AS tinyint)");
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-16")]
    public void OpenWithAttachment_ExcludesTheRequestsAboutTheListing_AndLoadsAllAttachments()
    {
        var sql = new EfContactRequestRepository(_db).OpenWithAttachment(_listing).ToQueryString();

        sql.ShouldContain("[c].[TargetListingId] <>");
        sql.ShouldContain("[main].[ContactRequestListings]");
        sql.ShouldContain("[c].[Status] = CAST(1 AS tinyint)");
        sql.ShouldContain("LEFT JOIN");
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-8")]
    public void AcceptedForTarget_IsOnlyAcceptedRequestsOfThatListing()
    {
        var sql = new EfContactRequestRepository(_db).AcceptedForTarget(_listing).ToQueryString();

        sql.ShouldContain("[c].[TargetListingId] =");
        sql.ShouldContain("[c].[Status] = CAST(2 AS tinyint)");
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-3")]
    public void PairRequests_AreTheRequestersOwnAboutOneListing()
    {
        var sql = new EfContactRequestRepository(_db).PairRequests(_user, _listing, _now.AddHours(-24)).ToQueryString();

        sql.ShouldContain("[c].[RequesterId] =");
        sql.ShouldContain("[c].[TargetListingId] =");
        sql.ShouldContain("[c].[ClosedAt] >=");
    }

    private EfEmailContextLookup Lookup() => new(_db, TimeProvider.System);

    [Fact]
    [Trait("AC", "FEAT-011/NFR-privacy")]
    public void TheEmailContext_ReadsTheTitleAndTheExpiryOnly_NoAddressNoAuthor()
    {
        var sql = Lookup().Context(Guid.NewGuid(), Main.Domain.Email.EmailKind.ContactNotAccepted, _now).ToQueryString();

        sql.ShouldContain("[l].[Title]");
        sql.ShouldContain("[c].[ExpiresAt]");
        sql.ShouldNotContain("[Authors]");
        sql.ShouldNotContain("Email]");
        sql.ShouldNotContain("[l].[AuthorId]");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-2/S2")]
    public void TheEmailContext_AlsoReadsTheOriginAndTheTargetType_SameFilters()
    {
        var sql = Lookup().Context(Guid.NewGuid(), Main.Domain.Email.EmailKind.ContactRequested, _now).ToQueryString();

        sql.ShouldContain("[c].[Origin]");
        sql.ShouldContain("[l].[Type]");
        sql.ShouldContain("[c].[Status] = CAST(1 AS tinyint)");
        sql.ShouldContain("[l].[Status] = CAST(1 AS tinyint)");
        sql.ShouldNotContain("[Authors]");
        sql.ShouldNotContain("[l].[AuthorId]");
        sql.ShouldNotContain("[l].[ChipNumber]");
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-privacy")]
    public void TheRequestedMail_NeedsAnOpenUnexpiredRequestAndAnActiveUndeletedTarget()
    {
        var sql = Lookup().Context(Guid.NewGuid(), Main.Domain.Email.EmailKind.ContactRequested, _now).ToQueryString();

        sql.ShouldContain("[c].[Status] = CAST(1 AS tinyint)");
        sql.ShouldContain("[c].[ExpiresAt] >");
        sql.ShouldContain("[l].[Status] = CAST(1 AS tinyint)");
        sql.ShouldContain("[l].[IsDeleted] = CAST(0 AS bit)");
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-privacy")]
    public void TheAcceptedMail_NeedsAnAcceptedRequest()
    {
        var sql = Lookup().Context(Guid.NewGuid(), Main.Domain.Email.EmailKind.ContactAccepted, _now).ToQueryString();

        sql.ShouldContain("[c].[Status] = CAST(2 AS tinyint)");
        sql.ShouldNotContain("[l].[Status]");
    }

    [Fact]
    [Trait("AC", "FEAT-011/NFR-privacy")]
    public void TheNotAcceptedMail_NeedsOnlyTheRequestAndItsListing()
    {
        var sql = Lookup().Context(Guid.NewGuid(), Main.Domain.Email.EmailKind.ContactNotAccepted, _now).ToQueryString();

        sql.ShouldNotContain("[c].[Status]");
        sql.ShouldNotContain("[l].[Status]");
        sql.ShouldContain("[main].[Listings]");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public void AcceptableOpen_ChecksOpenNotOverdueTargetActiveAndAnActiveAttachment_InOneStatement()
    {
        var sql = new EfContactRequestRepository(_db).AcceptableOpen(Guid.NewGuid(), _now).ToQueryString();

        sql.ShouldContain("[c].[Status] = CAST(1 AS tinyint)");
        sql.ShouldContain("[c].[ExpiresAt] >");
        sql.ShouldContain("[main].[Listings]");
        sql.ShouldContain("[main].[ContactRequestListings]");
        sql.Split("EXISTS").Length.ShouldBeGreaterThanOrEqualTo(3);
        sql.ShouldContain("[l].[IsDeleted] = CAST(0 AS bit)");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public void DeclineAndCancel_NeedOpenAndNotOverdue()
    {
        var sql = new EfContactRequestRepository(_db).StillOpen(Guid.NewGuid(), _now).ToQueryString();

        sql.ShouldContain("[c].[Id] =");
        sql.ShouldContain("[c].[Status] = CAST(1 AS tinyint)");
        sql.ShouldContain("[c].[ExpiresAt] >");
        sql.ShouldNotContain("[main].[Listings]");
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-5")]
    public void Expire_NeedsStoredOpenAndTheExpiryTimeReached()
    {
        var sql = new EfContactRequestRepository(_db).OverdueOpen(Guid.NewGuid(), _now).ToQueryString();

        sql.ShouldContain("[c].[Status] = CAST(1 AS tinyint)");
        sql.ShouldContain("[c].[ExpiresAt] <=");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public void Header_ReadsOnlyTheColumnsAnAnswerNeeds_NoAddress()
    {
        var sql = new EfContactRequestRepository(_db).Header(Guid.NewGuid()).ToQueryString();

        sql.ShouldContain("[c].[AuthorId]");
        sql.ShouldContain("[c].[RequesterId]");
        sql.ShouldNotContain("Email");
        sql.ShouldNotContain("[main].[Authors]");
    }

    // ---- expiry store (T26) ----

    [Fact]
    [Trait("AC", "FEAT-011/BR-5")]
    public void Due_AreStoredOpenRequestsWhoseTimeHasCome_OldestFirst_AtMostTheBatch()
    {
        var sql = new EfContactRequestExpiryStore(_db).Due(_now, 100).ToQueryString();

        sql.ShouldContain("[c].[Status] = CAST(1 AS tinyint)");
        sql.ShouldContain("[c].[ExpiresAt] <=");
        sql.ShouldContain("ORDER BY [c].[ExpiresAt]");
        sql.ShouldContain("TOP(");
        sql.ShouldNotContain("Email");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public void Purge_TouchesDeclinedExpiredAndCancelledRequestsOnly_NeverAccepted_NeverOpen()
    {
        var sql = new EfContactRequestExpiryStore(_db).FinishedNotAccepted(_now.AddDays(-30)).ToQueryString();

        sql.ShouldContain("CAST(3 AS tinyint)");
        sql.ShouldContain("CAST(4 AS tinyint)");
        sql.ShouldContain("CAST(5 AS tinyint)");
        sql.ShouldNotContain("CAST(2 AS tinyint)");
        sql.ShouldNotContain("CAST(1 AS tinyint)");
        sql.ShouldContain("[c].[ClosedAt] <");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public void OldestPurgeable_ReadsTheClosingTimesOfNotAcceptedRequests_AndFailedNonAcceptedMails()
    {
        var store = new EfContactRequestExpiryStore(_db);
        var closed = store.OldestClosed().ToQueryString();
        var failed = store.OldestFailed().ToQueryString();

        closed.ShouldContain("CAST(3 AS tinyint)");
        closed.ShouldNotContain("CAST(2 AS tinyint)");
        closed.ShouldNotContain("CAST(1 AS tinyint)");
        failed.ShouldContain("[e].[FailedAt] IS NOT NULL");
        failed.ShouldContain("[e].[Kind] <> ");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-4")]
    public void PurgeOfFailedMails_IsByTheFailureTime_OfRowsThatFailedForGood()
    {
        var sql = new EfContactRequestExpiryStore(_db).FailedMails(_now.AddDays(-30)).ToQueryString();

        sql.ShouldContain("[e].[FailedAt] IS NOT NULL");
        sql.ShouldContain("[e].[FailedAt] <");
        sql.ShouldContain("[e].[Kind] <> ");
        sql.ShouldContain("[main].[EmailOutbox]");
    }
}
