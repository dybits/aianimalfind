using AiAnalysis.Domain;
using Microsoft.Data.SqlTypes;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using NetTopologySuite.Geometries;

namespace AiAnalysis.Infrastructure.Persistence.Configurations;

/// <summary>The spatial reference system of every <c>geography</c> column.</summary>
internal static class SpatialReference
{
    /// <summary>WGS 84 (GPS coordinates).</summary>
    public const int Wgs84 = 4326;
}

/// <summary>Maps the domain's plain <see cref="GeoPoint"/> to a NetTopologySuite point of a <c>geography</c> column: X = longitude, Y = latitude, SRID 4326.</summary>
internal sealed class GeoPointConverter() : ValueConverter<GeoPoint, Point>(
    point => new Point(point.Longitude, point.Latitude) { SRID = SpatialReference.Wgs84 },
    stored => new GeoPoint(stored.Y, stored.X))
{
}

/// <summary>Maps the embedding (a plain <c>float[]</c> in the domain) to the SQL Server <c>vector</c> type.</summary>
internal sealed class EmbeddingConverter() : ValueConverter<float[], SqlVector<float>>(
    vector => new SqlVector<float>(vector),
    stored => stored.Memory.ToArray())
{
}

/// <summary>
/// <c>ai.Listings</c>. Enums are stored as <c>tinyint</c> with check constraints. The spatial index on the point is created by raw SQL in the
/// migration (EF Core cannot create spatial indexes).
/// </summary>
internal sealed class AiListingConfiguration : IEntityTypeConfiguration<AiListing>
{
    internal const string SpatialIndex = "SIX_Listings_Location";

    public void Configure(EntityTypeBuilder<AiListing> builder)
    {
        builder.ToTable(
            "Listings",
            table =>
            {
                table.HasCheckConstraint("CK_Listings_Status", "[Status] IN (1, 2, 3)");
                table.HasCheckConstraint("CK_Listings_ListingType", "[ListingType] IN (1, 2)");
                table.HasCheckConstraint("CK_Listings_Species", "[Species] IN (1, 2, 3, 4)");
                table.HasCheckConstraint("CK_Listings_AnalysisState", "[AnalysisState] BETWEEN 0 AND 6");
                table.HasCheckConstraint("CK_Listings_Notice", "[Notice] IN (0, 1)");
                table.HasCheckConstraint("CK_Listings_AuthorSize", "[AuthorSize] IS NULL OR [AuthorSize] IN (1, 2, 3)");
                table.HasCheckConstraint("CK_Listings_AuthorCollar", "[AuthorCollar] IS NULL OR [AuthorCollar] IN (1, 2)");
            });

        builder.Ignore(listing => listing.OrderedPhotos);
        builder.Ignore(listing => listing.AuthorText);

        builder.HasKey(listing => listing.ListingId);
        builder.Property(listing => listing.ListingId).ValueGeneratedNever();
        builder.Property(listing => listing.SourceVersion);
        builder.Property(listing => listing.Status).HasConversion<byte>();
        builder.Property(listing => listing.ListingType).HasConversion<byte>();
        builder.Property(listing => listing.Species).HasConversion<byte>();
        builder.Property(listing => listing.OccurredOn).HasColumnType("date");
        builder.Property(listing => listing.Location).HasConversion<GeoPointConverter>().HasColumnType("geography").IsRequired();
        builder.Property(listing => listing.AuthorRef).HasColumnType("binary(32)").IsRequired();
        builder.Property(listing => listing.StatusSince);
        builder.Property(listing => listing.PurgeAfter);
        builder.Property(listing => listing.AnalysisState).HasConversion<byte>();
        builder.Property(listing => listing.Notice).HasConversion<byte>();
        builder.Property(listing => listing.AnalysisHeld).HasDefaultValue(false);

        // The cleaned author text (ADR-0026): five plain nullable columns, all null when there is none or the listing is not Active.
        builder.Property(listing => listing.AuthorDescription).HasMaxLength(2000);
        builder.Property(listing => listing.AuthorBreed).HasMaxLength(60);
        builder.Property(listing => listing.AuthorColour).HasMaxLength(100);
        builder.Property(listing => listing.AuthorSize).HasConversion<byte?>();
        builder.Property(listing => listing.AuthorCollar).HasConversion<byte?>();
        builder.Property(listing => listing.ContextDueAt);
        builder.Property(listing => listing.ContextInvalidKey).HasColumnType("binary(32)");

        // The candidate search of the matching feature: opposite type, same species, date window, Active only; the point is carried in the index.
        builder.HasIndex(listing => new { listing.Species, listing.ListingType, listing.OccurredOn }, "IX_Listings_Match")
            .IncludeProperties(listing => listing.Location)
            .HasFilter("[Status] = 1");
        builder.HasIndex(listing => listing.PurgeAfter, "IX_Listings_PurgeAfter").HasFilter("[PurgeAfter] IS NOT NULL");
        builder.HasIndex(listing => listing.AuthorRef, "IX_Listings_AuthorRef");
        builder.HasIndex(listing => listing.ContextDueAt, "IX_Listings_ContextDueAt").HasFilter("[ContextDueAt] IS NOT NULL");

        builder.HasMany(listing => listing.Photos).WithOne().HasForeignKey(photo => photo.ListingId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(listing => listing.Photos).UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.HasOne(listing => listing.Traits).WithOne().HasForeignKey<ListingTraits>(traits => traits.ListingId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(listing => listing.Embedding).WithOne().HasForeignKey<ListingEmbedding>(embedding => embedding.ListingId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(listing => listing.Context).WithOne().HasForeignKey<ListingContext>(context => context.ListingId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(listing => listing.Work).WithOne().HasForeignKey<ListingWork>(work => work.ListingId).OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary><c>ai.Photos</c>.</summary>
internal sealed class AiPhotoConfiguration : IEntityTypeConfiguration<AiPhoto>
{
    public void Configure(EntityTypeBuilder<AiPhoto> builder)
    {
        builder.ToTable(
            "Photos",
            table =>
            {
                table.HasCheckConstraint("CK_Photos_State", "[State] BETWEEN 0 AND 4");
                table.HasCheckConstraint("CK_Photos_Position", "[Position] BETWEEN 0 AND 4");
            });

        builder.HasKey(photo => photo.PhotoId);
        builder.Property(photo => photo.PhotoId).ValueGeneratedNever();
        builder.Property(photo => photo.ListingId);
        builder.Property(photo => photo.Position).HasConversion<byte>();
        builder.Property(photo => photo.State).HasConversion<byte>();
        builder.Property(photo => photo.DeferredUntil);
        builder.Property(photo => photo.FailCount).HasConversion<byte>();
        builder.Property(photo => photo.LastAttemptAt);

        // Not unique: the positions of the kept photos close the gaps, and EF Core does not order the updates.
        builder.HasIndex(photo => new { photo.ListingId, photo.Position }, "IX_Photos_ListingId_Position");
        builder.HasIndex(photo => photo.DeferredUntil, "IX_Photos_Deferred").HasFilter("[State] IN (2, 3)");
    }
}

/// <summary><c>ai.PhotoSteps</c>: the cached result of one model call. The JSON column is an opaque, immutable cache value, never queried by field.</summary>
internal sealed class PhotoStepConfiguration : IEntityTypeConfiguration<PhotoStep>
{
    public void Configure(EntityTypeBuilder<PhotoStep> builder)
    {
        builder.ToTable(
            "PhotoSteps",
            table =>
            {
                table.HasCheckConstraint("CK_PhotoSteps_Mode", "[Mode] IN (1, 2)");
                table.HasCheckConstraint("CK_PhotoSteps_Outcome", "[Outcome] BETWEEN 1 AND 4");
                table.HasCheckConstraint("CK_PhotoSteps_SameAnimal", "[SameAnimal] BETWEEN 0 AND 4");
            });

        builder.HasKey(step => step.Id);
        builder.Property(step => step.Id).ValueGeneratedOnAdd();
        builder.Property(step => step.PhotoId);
        builder.Property(step => step.ChainKey).HasColumnType("binary(32)").IsRequired();
        builder.Property(step => step.PromptVersion).HasMaxLength(32).IsUnicode(false).IsRequired();
        builder.Property(step => step.ModelId).HasMaxLength(64).IsUnicode(false).IsRequired();
        builder.Property(step => step.Mode).HasConversion<byte>();
        builder.Property(step => step.Outcome).HasConversion<byte>();
        builder.Property(step => step.SameAnimal).HasConversion<byte>();
        builder.Property(step => step.SameAnimalConfidence);
        builder.Property(step => step.ResultJson).HasMaxLength(4000).IsRequired();
        builder.Property(step => step.InputTokens);
        builder.Property(step => step.OutputTokens);
        builder.Property(step => step.CacheReadTokens);
        builder.Property(step => step.CacheWriteTokens);
        builder.Property(step => step.CostMicroUsd);
        builder.Property(step => step.CreatedAt);

        builder.HasOne<AiPhoto>().WithMany().HasForeignKey(step => step.PhotoId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(step => new { step.PhotoId, step.ChainKey, step.PromptVersion, step.ModelId }, "UX_PhotoSteps_PhotoId_ChainKey_PromptVersion_ModelId").IsUnique();
    }
}

/// <summary><c>ai.ListingTraits</c>: the merged traits of a listing as columns.</summary>
internal sealed class ListingTraitsConfiguration : IEntityTypeConfiguration<ListingTraits>
{
    public void Configure(EntityTypeBuilder<ListingTraits> builder)
    {
        builder.ToTable(
            "ListingTraits",
            table =>
            {
                table.HasCheckConstraint("CK_ListingTraits_DetectedSpecies", "[DetectedSpecies] IS NULL OR [DetectedSpecies] IN (1, 2, 3, 4)");
                table.HasCheckConstraint("CK_ListingTraits_Size", "[Size] IS NULL OR [Size] IN (1, 2, 3)");
                table.HasCheckConstraint("CK_ListingTraits_Collar", "[Collar] IS NULL OR [Collar] IN (1, 2)");
            });

        builder.HasKey(traits => traits.ListingId);
        builder.Property(traits => traits.ListingId).ValueGeneratedNever();
        builder.Property(traits => traits.DetectedSpecies).HasConversion<byte?>();
        builder.Property(traits => traits.SpeciesConfidence);
        builder.Property(traits => traits.BreedGuess).HasMaxLength(TraitLimits.MaxBreedLength);
        builder.Property(traits => traits.BreedConfidence);
        builder.Property(traits => traits.Size).HasConversion<byte?>();
        builder.Property(traits => traits.SizeConfidence);
        builder.Property(traits => traits.Collar).HasConversion<byte?>();
        builder.Property(traits => traits.CollarDescription).HasMaxLength(TraitLimits.MaxCollarDescriptionLength);
        builder.Property(traits => traits.CollarConfidence);
        builder.Property(traits => traits.Markings).HasMaxLength(TraitLimits.MaxMarkingsLength);
        builder.Property(traits => traits.MarkingsConfidence);
        builder.Property(traits => traits.Description).HasMaxLength(TraitLimits.MaxDescriptionLength).IsRequired();
        builder.Property(traits => traits.TraitsHash).HasColumnType("binary(32)").IsRequired();
        builder.Property(traits => traits.UpdatedAt);

        builder.HasMany(traits => traits.Colours).WithOne().HasForeignKey(colour => colour.ListingId).OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(traits => traits.Colours).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

/// <summary><c>ai.ListingTraitColours</c>.</summary>
internal sealed class ListingTraitColourConfiguration : IEntityTypeConfiguration<ListingTraitColour>
{
    public void Configure(EntityTypeBuilder<ListingTraitColour> builder)
    {
        builder.ToTable("ListingTraitColours");

        builder.HasKey(colour => new { colour.ListingId, colour.Ordinal });
        builder.Property(colour => colour.ListingId).ValueGeneratedNever();
        builder.Property(colour => colour.Ordinal).ValueGeneratedNever();
        builder.Property(colour => colour.Colour).HasMaxLength(TraitLimits.MaxColourLength).IsRequired();
        builder.Property(colour => colour.Confidence);
        builder.Property(colour => colour.IsAlternative);
    }
}

/// <summary><c>ai.ListingEmbeddings</c>: one native <c>vector(1536)</c> per listing. No vector index: the exact search after the pre-filters is fast enough (ADR-0003).</summary>
internal sealed class ListingEmbeddingConfiguration : IEntityTypeConfiguration<ListingEmbedding>
{
    public void Configure(EntityTypeBuilder<ListingEmbedding> builder)
    {
        builder.ToTable("ListingEmbeddings");

        builder.HasKey(embedding => embedding.ListingId);
        builder.Property(embedding => embedding.ListingId).ValueGeneratedNever();
        builder.Property(embedding => embedding.ModelId).HasMaxLength(64).IsUnicode(false).IsRequired();
        builder.Property(embedding => embedding.Vector).HasConversion<EmbeddingConverter>().HasColumnType("vector(1536)").IsRequired();
        builder.Property(embedding => embedding.TraitsHash).HasColumnType("binary(32)").IsRequired();
        builder.Property(embedding => embedding.CreatedAt);
    }
}

/// <summary><c>ai.ListingContexts</c>: the latest context-step result of a listing (ADR-0026). The facts exist only for the Facts outcome.</summary>
internal sealed class ListingContextConfiguration : IEntityTypeConfiguration<ListingContext>
{
    public void Configure(EntityTypeBuilder<ListingContext> builder)
    {
        builder.ToTable(
            "ListingContexts",
            table =>
            {
                table.HasCheckConstraint("CK_ListingContexts_Outcome", "[Outcome] IN (1, 2, 3, 4)");
                table.HasCheckConstraint("CK_ListingContexts_Facts", "([Outcome] = 1 AND [AuthorFacts] IS NOT NULL) OR ([Outcome] <> 1 AND [AuthorFacts] IS NULL)");
            });

        builder.Ignore(context => context.UsableFacts);

        builder.HasKey(context => context.ListingId);
        builder.Property(context => context.ListingId).ValueGeneratedNever();
        builder.Property(context => context.ContextKey).HasColumnType("binary(32)").IsRequired();
        builder.Property(context => context.PromptVersion).HasMaxLength(32).IsUnicode(false).IsRequired();
        builder.Property(context => context.ModelId).HasMaxLength(64).IsUnicode(false).IsRequired();
        builder.Property(context => context.Outcome).HasConversion<byte>();
        builder.Property(context => context.AuthorFacts).HasMaxLength(TraitLimits.MaxAuthorFactsLength);
        builder.Property(context => context.InputTokens);
        builder.Property(context => context.OutputTokens);
        builder.Property(context => context.CacheReadTokens);
        builder.Property(context => context.CacheWriteTokens);
        builder.Property(context => context.CostMicroUsd);
        builder.Property(context => context.CreatedAt);
    }
}

/// <summary><c>ai.ListingWork</c>: requested and processed version, the lease and the cycle counter.</summary>
internal sealed class ListingWorkConfiguration : IEntityTypeConfiguration<ListingWork>
{
    public void Configure(EntityTypeBuilder<ListingWork> builder)
    {
        builder.ToTable("ListingWork");

        builder.HasKey(work => work.ListingId);
        builder.Property(work => work.ListingId).ValueGeneratedNever();
        builder.Property(work => work.RequestedVersion);
        builder.Property(work => work.ProcessedVersion);
        builder.Property(work => work.LeaseOwner);
        builder.Property(work => work.LeaseUntil);
        builder.Property(work => work.CyclesDay).HasColumnType("date");
        builder.Property(work => work.CyclesToday);
    }
}

/// <summary><c>ai.DailyUsage</c>: the counters are changed by atomic SQL only.</summary>
internal sealed class DailyUsageConfiguration : IEntityTypeConfiguration<DailyUsage>
{
    public void Configure(EntityTypeBuilder<DailyUsage> builder)
    {
        builder.ToTable("DailyUsage");

        builder.HasKey(usage => usage.Day);
        builder.Property(usage => usage.Day).HasColumnType("date").ValueGeneratedNever();
        builder.Property(usage => usage.ClaudeCalls);
        builder.Property(usage => usage.EmbeddingCalls);
        builder.Property(usage => usage.InputTokens);
        builder.Property(usage => usage.OutputTokens);
        builder.Property(usage => usage.CacheReadTokens);
        builder.Property(usage => usage.CostMicroUsd);
    }
}

/// <summary><c>ai.AuthorCalls</c>: one row per model call of an author, for the 24-hour cap. No foreign key: the rows outlive the listing. Written by atomic SQL only.</summary>
internal sealed class AuthorCallConfiguration : IEntityTypeConfiguration<AuthorCall>
{
    public void Configure(EntityTypeBuilder<AuthorCall> builder)
    {
        builder.ToTable("AuthorCalls");

        builder.HasKey(call => call.Id);
        builder.Property(call => call.Id).ValueGeneratedOnAdd();
        builder.Property(call => call.AuthorRef).HasColumnType("binary(32)").IsRequired();
        builder.Property(call => call.CreatedAt);

        builder.HasIndex(call => new { call.AuthorRef, call.CreatedAt }, "IX_AuthorCalls_AuthorRef_CreatedAt");
    }
}

/// <summary>
/// <c>ai.MatchCandidates</c> (FEAT-017): the key is the pair, both foreign keys are NoAction (two cascade paths from one table are not allowed),
/// so <c>DeleteListingAsync</c> deletes the pairs of both sides first.
/// </summary>
internal sealed class MatchCandidateConfiguration : IEntityTypeConfiguration<MatchCandidate>
{
    internal const string FoundIndex = "IX_MatchCandidates_FoundListingId";
    internal const string LostScoreIndex = "IX_MatchCandidates_Lost_Score";

    public void Configure(EntityTypeBuilder<MatchCandidate> builder)
    {
        builder.ToTable(
            "MatchCandidates",
            table =>
            {
                table.HasCheckConstraint("CK_MatchCandidates_Score", "[Score] BETWEEN 0 AND 1");
            });

        builder.HasKey(pair => new { pair.LostListingId, pair.FoundListingId });
        builder.Property(pair => pair.LostListingId).ValueGeneratedNever();
        builder.Property(pair => pair.FoundListingId).ValueGeneratedNever();
        builder.Property(pair => pair.Score).HasColumnType("decimal(4,3)");
        builder.Property(pair => pair.Similarity).HasColumnType("decimal(4,3)");
        builder.Property(pair => pair.DistanceMetres);
        builder.Property(pair => pair.DaysApart);
        builder.Property(pair => pair.ReasonMask);
        builder.Property(pair => pair.ModelId).IsRequired().HasMaxLength(64).IsUnicode(false);
        builder.Property(pair => pair.ComputedAt);

        builder.HasOne<AiListing>().WithMany().HasForeignKey(pair => pair.LostListingId).OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<AiListing>().WithMany().HasForeignKey(pair => pair.FoundListingId).OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(pair => pair.FoundListingId, FoundIndex).IncludeProperties(pair => pair.Score);
        builder.HasIndex(pair => new { pair.LostListingId, pair.Score }, LostScoreIndex).IsDescending(false, true);
    }
}
