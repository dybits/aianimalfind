using Main.Domain.Listings;
using Main.Infrastructure.Outbox;
using Main.Infrastructure.Persistence;
using Main.UnitTests.TestSupport;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Main.UnitTests.Persistence;

/// <summary>
/// MB-D1: a key the application assigns must not be configured as store-generated, otherwise EF treats a new child with a
/// non-default key as an existing row (Modified), sends an UPDATE that touches 0 rows and the edit answers a false 409.
/// </summary>
public sealed class ClientGeneratedKeysTests
{
    private static MainDbContext NewContext() =>
        new DesignTimeMainDbContextFactory().CreateDbContext([]);

    [Theory]
    [InlineData(typeof(Listing))]
    [InlineData(typeof(ListingPhoto))]
    public void ApplicationAssignedKeys_AreNotStoreGenerated(Type entity)
    {
        using var context = NewContext();

        context.Model.FindEntityType(entity)!.FindProperty("Id")!.ValueGenerated.ShouldBe(ValueGenerated.Never);
    }

    [Fact]
    public void OutboxMessageKey_IsGeneratedByEfWhenNotSet()
    {
        using var context = NewContext();

        context.Model.FindEntityType(typeof(OutboxMessage))!.FindProperty("Id")!.ValueGenerated.ShouldBe(ValueGenerated.OnAdd);
    }

    [Fact]
    public void NewPhotoAddedToATrackedListing_IsAddedNotModified()
    {
        using var context = NewContext();
        var listing = ManageListingFixture.StoredListing(photos: 1);
        context.Attach(listing);
        var before = context.ChangeTracker.Entries<ListingPhoto>().Single().State;

        var edit = new ListingEdit(
            new DateOnly(2026, 10, 14), "Vilnius, Zverynas", GeoPoint.Create(54.7234, 25.3321), 600, "Text", null, null, null, null,
            CollarInfo.Unknown, false, false, null, [], [new NewListingPhoto(Guid.NewGuid(), 800, 600, 100_000, 10_000)], WhereNowKind.WithFinder);
        listing.Edit(edit, ListingBuilder.Now, 5);
        context.ChangeTracker.DetectChanges();

        before.ShouldBe(EntityState.Unchanged);
        context.ChangeTracker.Entries<ListingPhoto>().Count(entry => entry.State == EntityState.Added).ShouldBe(1);
        context.ChangeTracker.Entries<ListingPhoto>().Count(entry => entry.State == EntityState.Modified).ShouldBe(0);
    }
}
