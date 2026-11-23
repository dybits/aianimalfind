using AiAnalysis.Domain;
using AiAnalysis.Infrastructure.Persistence;
using AiAnalysis.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace AiAnalysis.UnitTests.Infrastructure;

/// <summary>The operations of the <c>AddMatchCandidates</c> migration (one table, two indexes, two NoAction foreign keys, one check; no data) and the delete order.</summary>
public sealed class AddMatchCandidatesMigrationTests
{
    private readonly AddMatchCandidates _migration = new();

    [Fact]
    [Trait("AC", "FEAT-017/NFR-Migrations")]
    public void Migration_Id_EndsWithTheAgreedName()
    {
        var attribute = (MigrationAttribute)Attribute.GetCustomAttribute(typeof(AddMatchCandidates), typeof(MigrationAttribute))!;

        attribute.Id.ShouldEndWith("_AddMatchCandidates");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S1")]
    public void Up_CreatesOneTableTwoIndexesTwoForeignKeysAndOneCheck_NoData()
    {
        var up = _migration.UpOperations;

        var table = up.OfType<CreateTableOperation>().ShouldHaveSingleItem();
        table.Name.ShouldBe("MatchCandidates");
        table.Schema.ShouldBe("ai");
        table.ForeignKeys.Count.ShouldBe(2);
        table.ForeignKeys.ShouldAllBe(fk => fk.OnDelete == ReferentialAction.NoAction);
        table.CheckConstraints.ShouldHaveSingleItem().Sql.ShouldBe("[Score] BETWEEN 0 AND 1");
        up.OfType<CreateIndexOperation>().Select(i => i.Name).ShouldBe(["IX_MatchCandidates_FoundListingId", "IX_MatchCandidates_Lost_Score"]);
        up.OfType<SqlOperation>().ShouldBeEmpty();
        up.OfType<DropTableOperation>().ShouldBeEmpty();
        up.OfType<AlterColumnOperation>().ShouldBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-017/NFR-Migrations")]
    public void Down_DropsOnlyTheTable()
    {
        _migration.DownOperations.OfType<DropTableOperation>().ShouldHaveSingleItem().Name.ShouldBe("MatchCandidates");
        _migration.DownOperations.Count.ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-11/S1")]
    public void DeleteListingAsync_RemovesPairsBeforeTheListing()
    {
        // The foreign keys are NoAction, so the order matters. The SQL itself is a manual check (M-17.6); here the order of the two statements is pinned in the source.
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "AIAnimalFind.slnx")))
        {
            dir = dir.Parent;
        }

        dir.ShouldNotBeNull();
        var source = File.ReadAllText(Path.Combine(dir.FullName, "src", "Services", "AiAnalysis", "AiAnalysis.Infrastructure", "Persistence", "EfAiRepository.cs"));
        var method = source[source.IndexOf("public async Task DeleteListingAsync", StringComparison.Ordinal)..];
        var pairs = method.IndexOf("PairsOf(listingId).ExecuteDeleteAsync", StringComparison.Ordinal);
        var listing = method.IndexOf("db.Listings.Where(listing => listing.ListingId == listingId).ExecuteDeleteAsync", StringComparison.Ordinal);

        pairs.ShouldBeGreaterThan(-1);
        listing.ShouldBeGreaterThan(pairs);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-11/S1")]
    public void PairsOf_SelectsBothSidesOfTheListing()
    {
        using var db = new DesignTimeAiDbContextFactory().CreateDbContext([]);
        var time = TimeProvider.System;

        var sql = new EfAiRepository(db, time).PairsOf(Guid.NewGuid()).ToQueryString();

        sql.ShouldContain("[ai].[MatchCandidates]");
        sql.ShouldContain("[m].[LostListingId] = @listingId OR [m].[FoundListingId] = @listingId");
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S4")]
    public void MatchCandidate_SameResult_AndUpdate()
    {
        var a = new MatchCandidate(Guid.NewGuid(), Guid.NewGuid(), 0.8m, 0.9m, 1_000, 2, 3, "m1", DateTimeOffset.UnixEpoch);
        var b = new MatchCandidate(a.LostListingId, a.FoundListingId, 0.7m, 0.9m, 1_000, 2, 3, "m1", DateTimeOffset.UnixEpoch.AddDays(1));

        a.SameResult(b).ShouldBeFalse();
        a.Update(b);
        a.SameResult(b).ShouldBeTrue();
        a.CounterpartOf(a.LostListingId).ShouldBe(a.FoundListingId);
        a.CounterpartOf(a.FoundListingId).ShouldBe(a.LostListingId);
    }
}
