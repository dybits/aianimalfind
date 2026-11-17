using Main.Domain.Listings;
using Main.Domain.Matching;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Main.UnitTests.Persistence;

/// <summary>The FEAT-017 additions to the Main model, read without a database.</summary>
public sealed class ChipMatchingModelTests : IDisposable
{
    private readonly MainDbContext _context = new DesignTimeMainDbContextFactory().CreateDbContext([]);

    private IModel DesignModel => _context.GetService<IDesignTimeModel>().Model;

    public void Dispose() => _context.Dispose();

    private IEntityType Entity<T>() => DesignModel.FindEntityType(typeof(T)).ShouldNotBeNull();

    [Fact]
    [Trait("AC", "FEAT-017/US-4/S2")]
    public void Model_HasTheThreeMatchTables_InTheMainSchema()
    {
        foreach (var (type, name) in new[] { (typeof(ListingAiSignal), "ListingAiSignals"), (typeof(MatchDismissal), "MatchDismissals"), (typeof(MatchSeen), "MatchSeen") })
        {
            var entity = DesignModel.FindEntityType(type).ShouldNotBeNull();
            entity.GetTableName().ShouldBe(name);
            entity.GetSchema().ShouldBe("main");
        }
    }

    [Fact]
    [Trait("AC", "FEAT-017/NFR-Performance")]
    public void Model_ChipMatchIndex_IsFilteredAndCoversTheLookupColumns()
    {
        var index = Entity<Listing>().GetIndexes().Single(i => i.GetDatabaseName() == "IX_Listings_ChipMatch");

        index.Properties.Select(p => p.Name).ShouldBe([nameof(Listing.ChipNumber), nameof(Listing.Type)]);
        index.GetFilter().ShouldBe("[ChipNumber] IS NOT NULL");
        index.GetIncludeProperties().ShouldBe(
            [nameof(Listing.Status), nameof(Listing.IsDeleted), nameof(Listing.AuthorId), nameof(Listing.ChipMatchSince), nameof(Listing.CreatedAt)]);
        index.IsUnique.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-1/S6")]
    public void Model_ChipMatchSinceCheck_Exists()
    {
        var checks = Entity<Listing>().GetCheckConstraints().ToDictionary(c => c.Name!, c => c.Sql);

        checks["CK_Listings_ChipMatchSince"].ShouldBe("[ChipMatchSince] IS NULL OR [ChipNumber] IS NOT NULL");
        Entity<Listing>().FindProperty(nameof(Listing.ChipMatchSince)).ShouldNotBeNull().IsNullable.ShouldBeTrue();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S2")]
    public void Model_ListingAiSignal_VersionIsRowVersion()
    {
        var version = Entity<ListingAiSignal>().FindProperty(nameof(ListingAiSignal.Version)).ShouldNotBeNull();

        version.GetColumnType().ShouldBe("rowversion");
        version.IsConcurrencyToken.ShouldBeTrue();
        Entity<ListingAiSignal>().FindPrimaryKey().ShouldNotBeNull().Properties.Select(p => p.Name).ShouldBe([nameof(ListingAiSignal.ListingId)]);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-9/S2")]
    public void Model_MatchDismissal_HasCompositeKeyAndNoCounterpartForeignKey()
    {
        var entity = Entity<MatchDismissal>();

        entity.FindPrimaryKey().ShouldNotBeNull().Properties.Select(p => p.Name).ShouldBe([nameof(MatchDismissal.ListingId), nameof(MatchDismissal.CounterpartListingId)]);
        entity.GetForeignKeys().Single().Properties.Select(p => p.Name).ShouldBe([nameof(MatchDismissal.ListingId)]);
        entity.GetIndexes().Select(i => i.GetDatabaseName()).ShouldContain("IX_MatchDismissals_CounterpartListingId");
    }

    [Fact]
    [Trait("AC", "FEAT-017/NFR-Data")]
    public void Model_NewForeignKeys_AreNoAction()
    {
        foreach (var type in new[] { typeof(ListingAiSignal), typeof(MatchDismissal), typeof(MatchSeen) })
        {
            var fk = Entity<Listing>().GetReferencingForeignKeys().Single(f => f.DeclaringEntityType.ClrType == type);

            fk.DeleteBehavior.ShouldBe(DeleteBehavior.NoAction);
        }
    }
}
