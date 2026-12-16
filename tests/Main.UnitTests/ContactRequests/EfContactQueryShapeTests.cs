using Main.Application.ContactRequests;
using Main.Domain.ContactRequests;
using Main.Infrastructure.ContactRequests;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.UnitTests.ContactRequests;

/// <summary>
/// The shape of the contact request queries, read from <c>ToQueryString</c> without a database (FEAT-011 T14): the participant filter,
/// the box identity, public card columns only, the window of the daily counter. Running them is the manual check.
/// </summary>
public sealed class EfContactQueryShapeTests : IDisposable
{
    private static readonly DateTimeOffset _now = new(2026, 10, 28, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid _user = Guid.Parse("aaaaaaaa-0000-0000-0000-0000000000aa");
    private static readonly Guid _request = Guid.Parse("cccccccc-0000-0000-0000-000000000001");

    private readonly MainDbContext _db = new DesignTimeMainDbContextFactory().CreateDbContext([]);

    public void Dispose() => _db.Dispose();

    private EfContactRequestQueries Queries() => new(_db);

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public void Detail_IsFilteredByTheCallerAsRequesterOrAuthor()
    {
        var sql = Queries().DetailRow(_request, _user).ToQueryString();

        sql.ShouldContain("[c].[Id] =");
        sql.ShouldContain("[c].[AuthorId] =");
        sql.ShouldContain("[c].[RequesterId] =");
        sql.ShouldContain(" OR ");
    }

    [Theory]
    [InlineData(ContactBox.Received, "AuthorId")]
    [InlineData(ContactBox.Sent, "RequesterId")]
    [Trait("AC", "FEAT-011/US-2")]
    public void Box_IsAlwaysTheCallersOwn_OneColumnOnly(ContactBox box, string column)
    {
        var sql = Queries().PageRows(_user, box, 1, 20, _now).ToQueryString();

        sql.ShouldContain($"WHERE [c].[{column}] =");
        sql.ShouldContain("ORDER BY CASE");
        sql.ShouldContain("[c].[CreatedAt] DESC, [c].[Id] DESC");
        sql.ShouldContain("OFFSET");
        sql.ShouldContain("FETCH NEXT");
    }

    [Theory]
    [InlineData(ContactBox.Received)]
    [InlineData(ContactBox.Sent)]
    [Trait("AC", "FEAT-037/BR-3")]
    public void Page_OrdersByOpenInEffectFirst_ThenCreatedAt_NeverByStatusClosedAtOrReason(ContactBox box)
    {
        var sql = Queries().PageRows(_user, box, 1, 20, _now).ToQueryString();
        var order = sql[sql.LastIndexOf("ORDER BY", StringComparison.Ordinal)..];
        var key = order[..order.IndexOf("[c].[CreatedAt]", StringComparison.Ordinal)];

        key.ShouldContain("[c].[Status] =");
        key.ShouldContain("[c].[ExpiresAt] >");
        order.ShouldNotContain("ClosedAt");
        order.ShouldNotContain("CancelReason");
        order.IndexOf("[c].[CreatedAt] DESC", StringComparison.Ordinal).ShouldBeLessThan(order.IndexOf("[c].[Id] DESC", StringComparison.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public void Page_SkipsByThePageNumber()
    {
        Queries().PageRows(_user, ContactBox.Sent, 3, 20, _now).ToQueryString().ShouldContain("DECLARE @p int = 40;");
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-9")]
    public void Cards_SelectPublicColumnsOnly_NoAuthorNoExactPointNoChipNoDescriptionNoEmail()
    {
        var sqls = new[]
        {
            Queries().PageRows(_user, ContactBox.Received, 1, 20, _now).ToQueryString(),
            Queries().DetailRow(_request, _user).ToQueryString(),
            Queries().AttachedCards(_request).ToQueryString(),
            Queries().OwnActiveCards(_user, 50).ToQueryString(),
        };

        foreach (var sql in sqls)
        {
            sql.ShouldContain("[l].[Title]");
            foreach (var forbidden in new[] { "[l].[Location]", "[l].[ChipNumber]", "[l].[Description]", "[l].[Breed]", "[l].[Colour]", "[Email]", "[Authors]" })
            {
                sql.ShouldNotContain(forbidden);
            }
        }
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-16")]
    public void AttachedCards_KeepTheChosenOrder_AndTheUnavailableOnesToo()
    {
        var sql = Queries().AttachedCards(_request).ToQueryString();

        sql.ShouldContain("ORDER BY [c].[Position]");
        sql.ShouldNotContain("[l].[Status] = CAST(1 AS tinyint)\nAND");
    }

    [Fact]
    [Trait("AC", "FEAT-011/BR-2")]
    public void Usage_CountsTheRequestersRowsInTheWindow_WhateverTheirStatus()
    {
        var sql = Queries().Usage(_user, _now.AddHours(-24)).ToQueryString();

        sql.ShouldContain("[c].[RequesterId] =");
        sql.ShouldContain("[c].[CreatedAt] >=");
        sql.ShouldContain("COUNT(*)");
        sql.ShouldContain("MIN([c0].[CreatedAt])");
        sql.ShouldNotContain("[Status]");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public void PairEntries_AreTheOpenAcceptedAndRecentlyEndedOnesOfOnePair()
    {
        var sql = Queries().PairEntries(_user, Guid.NewGuid(), _now.AddHours(-24)).ToQueryString();

        sql.ShouldContain("[c].[RequesterId] =");
        sql.ShouldContain("[c].[TargetListingId] =");
        sql.ShouldContain("[c].[Status] IN (CAST(1 AS tinyint), CAST(2 AS tinyint))");
        sql.ShouldContain("[c].[ClosedAt] >=");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public void ListingFacts_AskWhetherTheAuthorIsATombstone_WithoutReadingTheAddress()
    {
        var sql = Queries().ListingFacts([Guid.NewGuid()]).ToQueryString();

        sql.ShouldContain("[main].[Authors]");
        sql.ShouldContain("[a].[ErasedAt] IS NOT NULL");
        sql.ShouldNotContain("[a].[Email]");
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-1")]
    public void OwnActiveCards_AreActiveNotDeletedAndCapped()
    {
        var sql = Queries().OwnActiveCards(_user, 50).ToQueryString();

        sql.ShouldContain("[l].[AuthorId] =");
        sql.ShouldContain("[l].[Status] = CAST(1 AS tinyint)");
        sql.ShouldContain("[l].[IsDeleted] = CAST(0 AS bit)");
        sql.ShouldContain("TOP(@");
    }

    [Fact]
    public void ThePageProjection_ReadsTheAttachmentCountAsASubquery_NotTheRows()
    {
        var sql = Queries().PageRows(_user, ContactBox.Received, 1, 20, _now).ToQueryString();

        sql.ShouldContain("[main].[ContactRequestListings]");
        sql.ShouldContain("COUNT(*)");
    }

    [Fact]
    public void ContactRequestsAreReadFromTheRequestTable()
    {
        Queries().Box(_user, ContactBox.Sent).ToQueryString().ShouldContain("[main].[ContactRequests]");
        typeof(ContactRequest).ShouldNotBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-011/US-2")]
    public void DeliveryRows_AreOnlyTheCallersOwnAcceptedMails_IdsAndTheFailedFlagOnly()
    {
        var sql = Queries().DeliveryRows([_request], _user).ToQueryString();

        sql.ShouldContain("[e].[RecipientUserId] =");
        sql.ShouldContain("[e].[Kind] =");
        sql.ShouldContain("[main].[EmailOutbox]");
        sql.ShouldNotContain("CounterpartUserId");
        sql.ShouldNotContain("[main].[Authors]");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S1")]
    public void MatchFacts_MineAbout_IsTheCallersOwnRequestsToTheCounterpartsInTheCooldownWindow()
    {
        var other = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");

        var sql = Queries().MineAbout(_user, [_request, other], _now.AddHours(-24)).ToQueryString();

        sql.ShouldContain("[c].[RequesterId] =");
        sql.ShouldContain("[c].[TargetListingId] IN (");
        sql.ShouldContain("[c].[Status] IN (CAST(1 AS tinyint), CAST(2 AS tinyint))");
        sql.ShouldContain("[c].[ClosedAt] >=");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S3")]
    public void MatchFacts_ReverseAbout_IsAcceptedAnyOriginOrOpenMatchConfirmationsAttachingTheCounterpart()
    {
        var sql = Queries().ReverseAbout(_request, [_user, _request]).ToQueryString();

        sql.ShouldContain("[main].[Listings]");
        sql.ShouldContain("[main].[ContactRequests]");
        sql.ShouldContain("[l].[AuthorId] = [c].[RequesterId]");
        sql.ShouldContain("[l].[Id] IN (");
        sql.ShouldContain("[c].[TargetListingId] =");
        sql.ShouldContain("[c].[Origin] = CAST(2 AS tinyint)");
        sql.ShouldContain("EXISTS");
        sql.ShouldContain("[main].[ContactRequestListings]");
        sql.ShouldNotContain("Email");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-2/S1")]
    public void Lists_ProjectTheOriginOfEveryRequest()
    {
        Queries().PageRows(_user, ContactBox.Received, 1, 20, _now).ToQueryString().ShouldContain("[c].[Origin]");
        Queries().DetailRow(_request, _user).ToQueryString().ShouldContain("[c].[Origin]");
    }

    [Fact]
    [Trait("AC", "FEAT-029/US-1/S1")]
    public async Task MatchFacts_NoCounterparts_AnswerEmptyWithoutAQuery()
    {
        var facts = await Queries().GetMatchContactFactsAsync(_user, _request, [], _now, TimeSpan.FromHours(24), TestContext.Current.CancellationToken);

        facts.ShouldBeEmpty();
    }
}
