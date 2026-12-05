using Main.Domain.Authors;
using Main.Domain.Listings;
using Main.Domain.Moderation;
using Main.Infrastructure.Outbox;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.ValueGeneration;

namespace Main.UnitTests.Persistence;

/// <summary>Inspects the EF Core model without opening a database connection (design section 5).</summary>
public sealed class MainDbContextModelTests : IDisposable
{
    private readonly MainDbContext _context = new DesignTimeMainDbContextFactory().CreateDbContext([]);

    private IModel DesignModel => _context.GetService<IDesignTimeModel>().Model;

    public void Dispose() => _context.Dispose();

    private IEntityType Entity<T>() => DesignModel.FindEntityType(typeof(T)).ShouldNotBeNull();

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Data")]
    public void Model_Tables_AreTheSeventeenTablesInSchemaMain()
    {
        var tables = DesignModel.GetRelationalModel().Tables.Where(table => !table.IsExcludedFromMigrations).Select(table => (table.Schema, table.Name)).ToList();

        tables.ShouldAllBe(table => table.Schema == "main");
        tables.Select(table => table.Name).ShouldBe(["Authors", "ContactRequestListings", "ContactRequests", "EmailOutbox", "ListingAiSignals", "ListingCreations", "ListingPhotos", "ListingReports", "Listings", "MatchConfirmations", "MatchDismissals", "MatchNoticeCursor", "MatchNotices", "MatchSeen", "ModerationActions", "OutboxMessages", "PhotoFolderErasures"], ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Data")]
    public void Model_ListingColumns_HaveTheTypesOfTheDesign()
    {
        var listing = Entity<Listing>();
        string ColumnType(string property) => listing.FindProperty(property).ShouldNotBeNull().GetColumnType();

        ColumnType(nameof(Listing.Location)).ShouldBe("geography");
        ColumnType(nameof(Listing.PublicLocation)).ShouldBe("geography");
        ColumnType(nameof(Listing.OccurredOn)).ShouldBe("date");
        ColumnType(nameof(Listing.Version)).ShouldBe("rowversion");
        foreach (var property in new[] { nameof(Listing.Type), nameof(Listing.Species), nameof(Listing.Status), nameof(Listing.Size), nameof(Listing.Collar), nameof(Listing.CloseReason) })
        {
            ColumnType(property).ShouldBe("tinyint");
        }

        ColumnType(nameof(Listing.CreatedAt)).ShouldBe("datetimeoffset");
        listing.FindProperty(nameof(Listing.Version)).ShouldNotBeNull().IsConcurrencyToken.ShouldBeTrue();
        listing.FindProperty(nameof(Listing.Version)).ShouldNotBeNull().ValueGenerated.ShouldBe(ValueGenerated.OnAddOrUpdate);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Data")]
    public void Model_ListingColumns_HaveTheMaxLengthsOfTheDesign()
    {
        var listing = Entity<Listing>();
        int? MaxLength(string property) => listing.FindProperty(property).ShouldNotBeNull().GetMaxLength();

        MaxLength(nameof(Listing.Title)).ShouldBe(140);
        MaxLength(nameof(Listing.AreaText)).ShouldBe(100);
        MaxLength(nameof(Listing.Description)).ShouldBe(2000);
        MaxLength(nameof(Listing.Breed)).ShouldBe(60);
        MaxLength(nameof(Listing.Colour)).ShouldBe(100);
        MaxLength(nameof(Listing.ChipNumber)).ShouldBe(23);
        MaxLength(nameof(Listing.RemovalReason)).ShouldBe(500);
        Entity<Author>().FindProperty(nameof(Author.Email)).ShouldNotBeNull().GetMaxLength().ShouldBe(254);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Data")]
    public void Model_ListingRequiredColumns_AreNotNullable()
    {
        var listing = Entity<Listing>();

        foreach (var property in new[] { nameof(Listing.Location), nameof(Listing.PublicLocation), nameof(Listing.Title), nameof(Listing.AreaText), nameof(Listing.Description) })
        {
            listing.FindProperty(property).ShouldNotBeNull().IsNullable.ShouldBeFalse();
        }

        foreach (var property in new[] { nameof(Listing.Breed), nameof(Listing.Colour), nameof(Listing.ChipNumber), nameof(Listing.Size), nameof(Listing.CloseReason), nameof(Listing.DeletedAt) })
        {
            listing.FindProperty(property).ShouldNotBeNull().IsNullable.ShouldBeTrue();
        }
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Data")]
    public void Model_ListingCheckConstraints_CoverEnumsRadiusSightingAndPhone()
    {
        var checks = Entity<Listing>().GetCheckConstraints().ToDictionary(check => check.Name!, check => check.Sql);

        checks.Keys.ShouldBe(
            [
                "CK_Listings_Type", "CK_Listings_Species", "CK_Listings_Status", "CK_Listings_Size", "CK_Listings_Collar",
                "CK_Listings_CloseReason", "CK_Listings_StatusBeforeRemoval", "CK_Listings_RadiusMetres", "CK_Listings_SightingOnly",
                "CK_Listings_WhereNow", "CK_Listings_WhereNowConsistency", "CK_Listings_ChipMatchSince", "CK_Listings_RetentionNotice",
            ],
            ignoreOrder: true);
        checks["CK_Listings_RadiusMetres"].ShouldBe("[RadiusMetres] BETWEEN 50 AND 10000");
        checks["CK_Listings_SightingOnly"].ShouldBe("[SightingOnly] = 0 OR [Type] = 2");
        checks["CK_Listings_Status"].ShouldBe("[Status] IN (1, 2, 3)");
        checks["CK_Listings_StatusBeforeRemoval"].ShouldBe("[StatusBeforeRemoval] IS NULL OR [StatusBeforeRemoval] IN (1, 2)");
        Entity<ListingPhoto>().GetCheckConstraints().Select(check => check.Sql).ShouldBe(["[Position] BETWEEN 0 AND 4"]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Data")]
    public void Model_PublicCreatedAtIndex_IsFilteredDescendingAndCovering()
    {
        var index = Entity<Listing>().GetIndexes().Single(i => i.GetDatabaseName() == "IX_Listings_Public_CreatedAt");

        index.Properties.Select(p => p.Name).ShouldBe([nameof(Listing.CreatedAt), nameof(Listing.Id)]);
        index.IsDescending.ShouldBe([true, false]);
        index.GetFilter().ShouldBe("[Status] = 1 AND [IsDeleted] = 0");
        index.GetIncludeProperties().ShouldBe(
            [nameof(Listing.Type), nameof(Listing.Species), nameof(Listing.OccurredOn), nameof(Listing.AreaText), nameof(Listing.Title), nameof(Listing.SightingOnly)]);
        index.IsUnique.ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Data")]
    public void Model_PublicTypeSpeciesOccurredOnIndex_IsFiltered()
    {
        var index = Entity<Listing>().GetIndexes().Single(i => i.GetDatabaseName() == "IX_Listings_Public_Type_Species_OccurredOn");

        index.Properties.Select(p => p.Name).ShouldBe([nameof(Listing.Type), nameof(Listing.Species), nameof(Listing.OccurredOn)]);
        index.GetFilter().ShouldBe("[Status] = 1 AND [IsDeleted] = 0");
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Data")]
    public void Model_AuthorCreatedAtIndex_IncludesStatusAndIsDeletedForTheCaps()
    {
        var index = Entity<Listing>().GetIndexes().Single(i => i.GetDatabaseName() == "IX_Listings_AuthorId_CreatedAt");

        index.Properties.Select(p => p.Name).ShouldBe([nameof(Listing.AuthorId), nameof(Listing.CreatedAt)]);
        index.GetIncludeProperties().ShouldBe([nameof(Listing.Status), nameof(Listing.IsDeleted)]);
        index.GetFilter().ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Data")]
    public void Model_PhotoPositionIndex_IsUniquePerListing()
    {
        var index = Entity<ListingPhoto>().GetIndexes().Single();

        index.GetDatabaseName().ShouldBe("IX_ListingPhotos_ListingId_Position");
        index.IsUnique.ShouldBeTrue();
        index.Properties.Select(p => p.Name).ShouldBe([nameof(ListingPhoto.ListingId), nameof(ListingPhoto.Position)]);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Data")]
    [Trait("AC", "FEAT-005/BR-12")]
    public void Model_OutboxIndexes_AreUniqueMessageIdAndFilteredPending()
    {
        var indexes = Entity<OutboxMessage>().GetIndexes().ToDictionary(i => i.GetDatabaseName()!);

        indexes["UX_OutboxMessages_MessageId"].IsUnique.ShouldBeTrue();
        indexes["IX_OutboxMessages_Pending"].GetFilter().ShouldBe("[DispatchedAt] IS NULL");
        Entity<OutboxMessage>().FindProperty(nameof(OutboxMessage.Payload)).ShouldNotBeNull().GetColumnType().ShouldBe("nvarchar(max)");
        Entity<OutboxMessage>().FindProperty(nameof(OutboxMessage.Type)).ShouldNotBeNull().GetColumnType().ShouldBe("varchar(100)");
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Data")]
    public void Model_PrimaryKeys_OnlyTheOutboxKeyIsGeneratedByEf_TheOthersAreAssignedByTheApplication()
    {
        // Listing and photo ids come from the sequential id generator before the entity is tracked; a store-generated key would make
        // EF treat a new photo on a tracked listing as an existing row (MB-D1).
        foreach (var (type, generated) in new[] { (typeof(Listing), false), (typeof(ListingPhoto), false), (typeof(OutboxMessage), true) })
        {
            var entity = _context.Model.FindEntityType(type).ShouldNotBeNull();
            var key = entity.FindPrimaryKey().ShouldNotBeNull().Properties.ShouldHaveSingleItem();

            key.ClrType.ShouldBe(typeof(Guid));
            key.ValueGenerated.ShouldBe(generated ? ValueGenerated.OnAdd : ValueGenerated.Never);
            if (generated)
            {
                _context.GetService<IValueGeneratorSelector>().TrySelect(key, entity, out var generator).ShouldBeTrue();
                generator.ShouldBeOfType<SequentialGuidValueGenerator>();
                generator.GeneratesTemporaryValues.ShouldBeFalse();
            }
        }

        var author = Entity<Author>().FindPrimaryKey().ShouldNotBeNull().Properties.ShouldHaveSingleItem();
        author.ValueGenerated.ShouldBe(ValueGenerated.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Data")]
    public void Model_Relationships_AreSoftDeleteSafeAndPhotosCascadeWithTheListing()
    {
        var listing = Entity<Listing>();

        var toAuthor = listing.GetForeignKeys().Single(fk => fk.PrincipalEntityType.ClrType == typeof(Author));
        toAuthor.DeleteBehavior.ShouldBe(DeleteBehavior.NoAction);

        var photos = Entity<ListingPhoto>().GetForeignKeys().Single();
        photos.PrincipalEntityType.ClrType.ShouldBe(typeof(Listing));
        photos.DeleteBehavior.ShouldBe(DeleteBehavior.Cascade);
    }

    [Fact]
    [Trait("AC", "FEAT-005/BR-4")]
    public void Model_LocationColumns_ConvertTheDomainPointToANetTopologySuitePoint()
    {
        var listing = Entity<Listing>();

        foreach (var name in new[] { nameof(Listing.Location), nameof(Listing.PublicLocation) })
        {
            var converter = listing.FindProperty(name).ShouldNotBeNull().GetValueConverter().ShouldNotBeNull();
            converter.ProviderClrType.ShouldBe(typeof(NetTopologySuite.Geometries.Point));

            var stored = (NetTopologySuite.Geometries.Point)converter.ConvertToProvider(GeoPoint.Create(54.7234, 25.3321))!;

            stored.X.ShouldBe(25.3321);
            stored.Y.ShouldBe(54.7234);
            stored.SRID.ShouldBe(4326);
            ((GeoPoint)converter.ConvertFromProvider(stored)!).ShouldBe(GeoPoint.Create(54.7234, 25.3321));
        }
    }

    [Fact]
    public void Model_EnumColumns_StoreTheDocumentedNumbers()
    {
        var property = Entity<Listing>().FindProperty(nameof(Listing.Type)).ShouldNotBeNull();
        var converter = property.GetTypeMapping().Converter.ShouldNotBeNull();

        property.GetProviderClrType().ShouldBe(typeof(byte));
        converter.ConvertToProvider(ListingType.Lost).ShouldBe((byte)1);
        converter.ConvertToProvider(ListingType.Found).ShouldBe((byte)2);
        ((byte)ListingStatus.Active).ShouldBe((byte)1);
        ((byte)ListingStatus.Closed).ShouldBe((byte)2);
        ((byte)ListingStatus.Removed).ShouldBe((byte)3);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Data")]
    public void Model_Entities_AreTheSeventeenTablesAndTheKeylessSearchView()
    {
        DesignModel.GetEntityTypes().Select(type => type.ClrType).ShouldBe(
            [typeof(Author), typeof(Listing), typeof(ListingPhoto), typeof(OutboxMessage), typeof(ListingReport), typeof(ModerationAction), typeof(Main.Infrastructure.Erasure.PhotoFolderErasure), typeof(Main.Domain.Email.EmailOutboxItem), typeof(Main.Domain.ContactRequests.ContactRequest), typeof(Main.Domain.ContactRequests.ContactRequestListing), typeof(ListingSearchRow), typeof(Main.Domain.Matching.ListingAiSignal), typeof(Main.Domain.Matching.MatchDismissal), typeof(Main.Domain.Matching.MatchConfirmation), typeof(Main.Domain.Matching.MatchSeen), typeof(Main.Domain.MatchNotices.MatchNotice), typeof(Main.Domain.MatchNotices.MatchNoticeCursor), typeof(ListingCreation)],
            ignoreOrder: true);
    }

    [Fact]
    [Trait("AC", "FEAT-028/US-5/S1")]
    public void Model_RetentionColumnsAndIndexes_AreFilteredToTheRowsTheWorkerReads()
    {
        var retention = Entity<Listing>().GetIndexes().Single(i => i.GetDatabaseName() == "IX_Listings_RetentionDue");
        retention.Properties.Select(p => p.Name).ShouldBe([nameof(Listing.RetentionDueAt)]);
        retention.GetIncludeProperties().ShouldBe([nameof(Listing.AuthorId), nameof(Listing.RetentionNoticeAt)]);
        retention.GetFilter().ShouldBe("[Status] = 2 AND [IsDeleted] = 0 AND [RetentionDueAt] IS NOT NULL");

        var purge = Entity<Listing>().GetIndexes().Single(i => i.GetDatabaseName() == "IX_Listings_PurgeQueue");
        purge.Properties.Select(p => p.Name).ShouldBe([nameof(Listing.DeletedAt)]);
        purge.GetFilter().ShouldBe("[IsDeleted] = 1");

        Entity<Listing>().FindProperty(nameof(Listing.RetentionDueAt)).ShouldNotBeNull().IsNullable.ShouldBeTrue();
        Entity<Listing>().FindProperty(nameof(Listing.RetentionNoticeAt)).ShouldNotBeNull().IsNullable.ShouldBeTrue();
        Entity<Listing>().GetCheckConstraints().Single(c => c.Name == "CK_Listings_RetentionNotice").Sql
            .ShouldBe("[RetentionNoticeAt] IS NULL OR [RetentionDueAt] IS NOT NULL");
    }

    [Fact]
    [Trait("AC", "FEAT-028/NFR-Data")]
    public void Model_ListingCreations_HasNoForeignKey_AndAnAuthorTimeIndex()
    {
        var ledger = Entity<ListingCreation>();

        ledger.GetForeignKeys().ShouldBeEmpty("the ledger row must outlive the listing");
        ledger.FindPrimaryKey().ShouldNotBeNull().Properties.Select(p => p.Name).ShouldBe([nameof(ListingCreation.ListingId)]);
        ledger.GetIndexes().Single().Properties.Select(p => p.Name).ShouldBe([nameof(ListingCreation.AuthorId), nameof(ListingCreation.CreatedAt)]);
    }
}
