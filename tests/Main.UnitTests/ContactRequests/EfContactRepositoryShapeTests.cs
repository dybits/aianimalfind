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

    [Fact]
    [Trait("AC", "FEAT-011/NFR-privacy")]
    public void TheEmailContext_ReadsTheTitleAndTheExpiryOnly_NoAddressNoAuthor()
    {
        var sql = new EfEmailContextLookup(_db).Context(Guid.NewGuid()).ToQueryString();

        sql.ShouldContain("[l].[Title]");
        sql.ShouldContain("[c].[ExpiresAt]");
        sql.ShouldNotContain("[Authors]");
        sql.ShouldNotContain("Email]");
        sql.ShouldNotContain("[l].[AuthorId]");
    }
}
