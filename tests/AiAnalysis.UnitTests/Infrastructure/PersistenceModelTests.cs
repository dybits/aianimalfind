using AiAnalysis.Domain;
using AiAnalysis.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace AiAnalysis.UnitTests.Infrastructure;

/// <summary>
/// The EF model is checked offline (no connection): keys, column types, constraints, cascades and the design-time factory. The SQL itself - vector
/// column, spatial index, leases, counters - is a manual check of the live session.
/// </summary>
public sealed class PersistenceModelTests : IDisposable
{
    private static readonly string[] _expectedTables = ["AuthorCalls", "DailyUsage", "ListingContexts", "ListingEmbeddings", "ListingTraitColours", "ListingTraits", "ListingWork", "Listings", "MatchCandidates", "PhotoSteps", "Photos"];

    private readonly AiDbContext _db = new DesignTimeAiDbContextFactory().CreateDbContext([]);

    public void Dispose() => _db.Dispose();

    private IEntityType Entity<T>() => _db.Model.FindEntityType(typeof(T)).ShouldNotBeNull();

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void Model_EveryTableLivesInTheAiSchema()
    {
        _db.Model.GetEntityTypes().ShouldAllBe(entity => entity.GetSchema() == "ai");
        _db.Model.GetEntityTypes().Select(entity => entity.GetTableName()!).OrderBy(name => name, StringComparer.Ordinal).ShouldBe(
            _expectedTables.OrderBy(name => name, StringComparer.Ordinal));
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void Model_KeysThatComeFromMainAreClientAssigned_TheStepKeyIsGenerated()
    {
        foreach (var type in new[] { typeof(AiListing), typeof(AiPhoto), typeof(ListingTraits), typeof(ListingEmbedding), typeof(ListingWork) })
        {
            var key = _db.Model.FindEntityType(type)!.FindPrimaryKey().ShouldNotBeNull();
            key.Properties.ShouldAllBe(property => property.ValueGenerated == ValueGenerated.Never, type.Name);
        }

        Entity<PhotoStep>().FindPrimaryKey()!.Properties.Single().ValueGenerated.ShouldBe(ValueGenerated.OnAdd);
        Entity<DailyUsage>().FindPrimaryKey()!.Properties.Single().ValueGenerated.ShouldBe(ValueGenerated.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void Model_TheEmbeddingIsANativeVector1536_TheLocationAGeography()
    {
        Entity<ListingEmbedding>().FindProperty(nameof(ListingEmbedding.Vector))!.GetColumnType().ShouldBe("vector(1536)");
        Entity<AiListing>().FindProperty(nameof(AiListing.Location))!.GetColumnType().ShouldBe("geography");
        Entity<AiListing>().FindProperty(nameof(AiListing.AuthorRef))!.GetColumnType().ShouldBe("binary(32)");
        Entity<PhotoStep>().FindProperty(nameof(PhotoStep.ChainKey))!.GetColumnType().ShouldBe("binary(32)");
        Entity<ListingTraits>().FindProperty(nameof(ListingTraits.TraitsHash))!.GetColumnType().ShouldBe("binary(32)");
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S4")]
    public void Model_TheAuthorCallsOutliveTheListing_NoForeignKey()
    {
        Entity<AuthorCall>().GetForeignKeys().ShouldBeEmpty();
        Entity<AuthorCall>().FindProperty(nameof(AuthorCall.AuthorRef))!.GetColumnType().ShouldBe("binary(32)");
        Entity<AuthorCall>().FindPrimaryKey()!.Properties.Single().ValueGenerated.ShouldBe(ValueGenerated.OnAdd);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void Model_EnumsAreTinyintWithCheckConstraints()
    {
        Entity<AiListing>().FindProperty(nameof(AiListing.Status))!.GetProviderClrType().ShouldBe(typeof(byte));
        Entity<AiPhoto>().FindProperty(nameof(AiPhoto.State))!.GetProviderClrType().ShouldBe(typeof(byte));
        Entity<PhotoStep>().FindProperty(nameof(PhotoStep.Outcome))!.GetProviderClrType().ShouldBe(typeof(byte));
        var design = _db.GetService<IDesignTimeModel>().Model;
        design.FindEntityType(typeof(AiListing))!.GetCheckConstraints().Select(constraint => constraint.Name).ShouldBe(
            ["CK_Listings_AnalysisState", "CK_Listings_AuthorCollar", "CK_Listings_AuthorSize", "CK_Listings_ListingType", "CK_Listings_Notice", "CK_Listings_Species", "CK_Listings_Status"], ignoreOrder: true);
        design.FindEntityType(typeof(AiPhoto))!.GetCheckConstraints().ShouldNotBeEmpty();
        design.FindEntityType(typeof(PhotoStep))!.GetCheckConstraints().ShouldNotBeEmpty();
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-1/S1")]
    public void Model_AuthorTextColumns_AreNullableTypedAndTheCombinedValueIsNotMapped()
    {
        var listing = Entity<AiListing>();
        listing.FindProperty(nameof(AiListing.AuthorText)).ShouldBeNull();
        listing.FindNavigation(nameof(AiListing.AuthorText)).ShouldBeNull();
        listing.FindProperty(nameof(AiListing.AuthorDescription))!.GetMaxLength().ShouldBe(2000);
        listing.FindProperty(nameof(AiListing.AuthorBreed))!.GetMaxLength().ShouldBe(60);
        listing.FindProperty(nameof(AiListing.AuthorColour))!.GetMaxLength().ShouldBe(100);
        foreach (var name in new[] { nameof(AiListing.AuthorDescription), nameof(AiListing.AuthorBreed), nameof(AiListing.AuthorColour), nameof(AiListing.AuthorSize), nameof(AiListing.AuthorCollar), nameof(AiListing.ContextDueAt) })
        {
            listing.FindProperty(name)!.IsNullable.ShouldBeTrue(name);
        }

        listing.FindProperty(nameof(AiListing.AuthorSize))!.GetProviderClrType().ShouldBe(typeof(byte?));
        listing.FindProperty(nameof(AiListing.AuthorCollar))!.GetProviderClrType().ShouldBe(typeof(byte?));
        listing.GetIndexes().Single(index => index.GetDatabaseName() == "IX_Listings_ContextDueAt").GetFilter().ShouldBe("[ContextDueAt] IS NOT NULL");
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-4/S1")]
    public void Model_ListingContexts_HasTheDesignedColumnsAndChecks()
    {
        var context = Entity<ListingContext>();
        context.FindProperty(nameof(ListingContext.ContextKey))!.GetColumnType().ShouldBe("binary(32)");
        context.FindProperty(nameof(ListingContext.PromptVersion))!.GetMaxLength().ShouldBe(32);
        context.FindProperty(nameof(ListingContext.PromptVersion))!.IsUnicode().ShouldBe(false);
        context.FindProperty(nameof(ListingContext.ModelId))!.GetMaxLength().ShouldBe(64);
        context.FindProperty(nameof(ListingContext.AuthorFacts))!.GetMaxLength().ShouldBe(400);
        context.FindProperty(nameof(ListingContext.AuthorFacts))!.IsNullable.ShouldBeTrue();
        context.FindProperty(nameof(ListingContext.UsableFacts)).ShouldBeNull();
        context.GetTableName().ShouldBe("ListingContexts");
        context.GetSchema().ShouldBe(AiDbContext.Schema);
        _db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(ListingContext))!.GetCheckConstraints().Select(constraint => constraint.Name)
            .ShouldBe(["CK_ListingContexts_Facts", "CK_ListingContexts_Outcome"], ignoreOrder: true);
        context.FindPrimaryKey()!.Properties.Single().Name.ShouldBe(nameof(ListingContext.ListingId));
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void Model_TheStepCacheKeyIsUnique_AndTheIndexesOfTheDesignExist()
    {
        Entity<PhotoStep>().GetIndexes().ShouldContain(index => index.GetDatabaseName() == "UX_PhotoSteps_PhotoId_ChainKey_PromptVersion_ModelId" && index.IsUnique);
        Entity<AuthorCall>().GetIndexes().ShouldContain(index => index.GetDatabaseName() == "IX_AuthorCalls_AuthorRef_CreatedAt");
        Entity<AiListing>().GetIndexes().Single(index => index.GetDatabaseName() == "IX_Listings_Match").GetFilter().ShouldBe("[Status] = 1");
        Entity<AiListing>().GetIndexes().Single(index => index.GetDatabaseName() == "IX_Listings_PurgeAfter").GetFilter().ShouldBe("[PurgeAfter] IS NOT NULL");
        Entity<AiPhoto>().GetIndexes().Single(index => index.GetDatabaseName() == "IX_Photos_Deferred").GetFilter().ShouldBe("[State] IN (2, 3)");
        Entity<AiPhoto>().GetIndexes().ShouldContain(index => index.GetDatabaseName() == "IX_Photos_ListingId_Position");
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-5/S2")]
    public void Model_DeletingAListingCascadesToEverythingInsideAi()
    {
        foreach (var type in new[] { typeof(AiPhoto), typeof(ListingTraits), typeof(ListingEmbedding), typeof(ListingWork), typeof(PhotoStep), typeof(ListingTraitColour), typeof(ListingContext) })
        {
            Entity<AiListing>().ShouldNotBeNull();
            _db.Model.FindEntityType(type)!.GetForeignKeys().ShouldAllBe(key => key.DeleteBehavior == DeleteBehavior.Cascade, type.Name);
        }
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void Model_HasNoShadowForeignKeys_AndThePhotosHaveOneRelationship()
    {
        _db.Model.GetEntityTypes().SelectMany(entity => entity.GetProperties()).ShouldNotContain(property => property.IsShadowProperty());
        Entity<AiPhoto>().GetForeignKeys().Count(key => key.PrincipalEntityType.ClrType == typeof(AiListing)).ShouldBe(1);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void Model_TheHistoryTableIsInTheAiSchema()
    {
        var sql = _db.GetService<Microsoft.EntityFrameworkCore.Migrations.IHistoryRepository>().GetCreateScript();

        sql.ShouldContain("[ai].[__EFMigrationsHistory]");
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-7/S8")]
    public void DesignTimeFactory_NeedsNoConfigurationNoKeyVaultAndNoNetwork()
    {
        _db.Database.GetConnectionString().ShouldNotBeNull().ShouldContain("(design-time)");
        DesignTimeAiDbContextFactory.PlaceholderConnectionString.ShouldNotContain("Password", Case.Insensitive);
        DesignTimeAiDbContextFactory.PlaceholderConnectionString.ShouldNotContain("User", Case.Insensitive);
    }

    [Fact]
    [Trait("AC", "FEAT-007/US-1/S1")]
    public void Migrations_AreInOrderAndReversible()
    {
        var migrations = _db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrationsAssembly>().Migrations;

        migrations.Count.ShouldBe(5);
        migrations.Keys.First().ShouldEndWith("_InitialAiSchema");
        migrations.Keys.ElementAt(1).ShouldEndWith("_AddAuthorCalls");
        migrations.Keys.ElementAt(2).ShouldEndWith("_AddAuthorContext");
        migrations.Keys.ElementAt(3).ShouldEndWith("_AddAnalysisHold");
        migrations.Keys.Last().ShouldEndWith("_AddMatchCandidates");
        foreach (var type in migrations.Values)
        {
            type.GetMethod("Down", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).ShouldNotBeNull();
        }
    }

    [Fact]
    [Trait("AC", "FEAT-016/US-4/S5")]
    public void Migration_AddAuthorContext_MatchesTheModel()
    {
        // The offline equivalent of "dotnet ef migrations has-pending-model-changes": the snapshot and the current model have no differences.
        var migrations = _db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrationsAssembly>();
        var snapshotModel = migrations.ModelSnapshot.ShouldNotBeNull().Model;
        var designModel = _db.GetService<IDesignTimeModel>().Model;
        var differ = _db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrationsModelDiffer>();
        var snapshot = _db.GetService<Microsoft.EntityFrameworkCore.Infrastructure.IModelRuntimeInitializer>().Initialize(snapshotModel);

        differ.HasDifferences(snapshot.GetRelationalModel(), designModel.GetRelationalModel()).ShouldBeFalse();
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S1")]
    public void Model_AnalysisHeld_IsBitNotNullDefaultFalse()
    {
        var property = Entity<AiListing>().FindProperty(nameof(AiListing.AnalysisHeld)).ShouldNotBeNull();

        property.GetColumnType().ShouldBe("bit");
        property.IsNullable.ShouldBeFalse();
        property.GetDefaultValue().ShouldBe(false);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-6/S1")]
    public void Model_AnalysisStateCheck_AllowsHeld()
    {
        var design = _db.GetService<IDesignTimeModel>().Model;

        design.FindEntityType(typeof(AiListing))!.GetCheckConstraints().Single(c => c.Name == "CK_Listings_AnalysisState").Sql.ShouldBe("[AnalysisState] BETWEEN 0 AND 6");
        ((byte)AnalysisState.Held).ShouldBe((byte)6);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S1")]
    public void Model_MatchCandidates_KeyIndexesAndNoActionForeignKeys()
    {
        var pair = _db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(MatchCandidate))!;

        pair.FindPrimaryKey()!.Properties.Select(p => p.Name).ShouldBe(["LostListingId", "FoundListingId"]);
        pair.GetIndexes().Select(i => i.GetDatabaseName()).ShouldBe(["IX_MatchCandidates_FoundListingId", "IX_MatchCandidates_Lost_Score"], ignoreOrder: true);
        pair.GetIndexes().Single(i => i.GetDatabaseName() == "IX_MatchCandidates_FoundListingId").GetIncludeProperties().ShouldBe(["Score"]);
        pair.GetIndexes().Single(i => i.GetDatabaseName() == "IX_MatchCandidates_Lost_Score").IsDescending.ShouldBe([false, true]);
        pair.GetForeignKeys().Count().ShouldBe(2);
        pair.GetForeignKeys().ShouldAllBe(fk => fk.DeleteBehavior == DeleteBehavior.NoAction);
    }

    [Fact]
    [Trait("AC", "FEAT-017/US-8/S1")]
    public void Model_MatchCandidates_ScoreIsDecimal43AndChecked()
    {
        var design = _db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(MatchCandidate))!;

        design.FindProperty(nameof(MatchCandidate.Score))!.GetColumnType().ShouldBe("decimal(4,3)");
        design.FindProperty(nameof(MatchCandidate.Similarity))!.GetColumnType().ShouldBe("decimal(4,3)");
        design.GetCheckConstraints().Single().Sql.ShouldBe("[Score] BETWEEN 0 AND 1");
        design.FindProperty(nameof(MatchCandidate.ModelId))!.GetColumnType().ShouldBe("varchar(64)");
    }

    [Fact]
    public void GeoPointConverter_RoundTripsLongitudeAsXAndLatitudeAsY()
    {
        var converter = new AiAnalysis.Infrastructure.Persistence.Configurations.GeoPointConverter();

        var point = (NetTopologySuite.Geometries.Point)converter.ConvertToProvider(new GeoPoint(54.7, 25.3))!;

        point.X.ShouldBe(25.3);
        point.Y.ShouldBe(54.7);
        point.SRID.ShouldBe(4326);
        ((GeoPoint)converter.ConvertFromProvider(point)!).ShouldBe(new GeoPoint(54.7, 25.3));
    }

    [Fact]
    public void EmbeddingConverter_RoundTripsTheVector()
    {
        var converter = new AiAnalysis.Infrastructure.Persistence.Configurations.EmbeddingConverter();
        var vector = Enumerable.Range(0, 1536).Select(i => (float)i / 1536).ToArray();

        var stored = converter.ConvertToProvider(vector).ShouldBeOfType<Microsoft.Data.SqlTypes.SqlVector<float>>();

        stored.Length.ShouldBe(1536);
        ((float[])converter.ConvertFromProvider(stored)!).ShouldBe(vector);
    }
}
