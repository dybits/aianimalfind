using Main.Domain.Authors;
using Main.Domain.Listings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Main.Infrastructure.Persistence.Configurations;

/// <summary>
/// The <c>main.Listings</c> table with every column of the data model (design section 5), including the ones whose behaviour lands in
/// later PRs (contact, close, removal), so no table rebuild is needed later. Enums are <c>tinyint</c> with check constraints.
/// </summary>
internal sealed class ListingConfiguration : IEntityTypeConfiguration<Listing>
{
    /// <summary>The filter of the indexes that serve public queries: only Active, not deleted listings are ever searched.</summary>
    internal const string PublicFilter = "[Status] = 1 AND [IsDeleted] = 0";

    internal const string PublicCreatedAtIndex = "IX_Listings_Public_CreatedAt";
    internal const string PublicTypeSpeciesOccurredOnIndex = "IX_Listings_Public_Type_Species_OccurredOn";
    internal const string AuthorCreatedAtIndex = "IX_Listings_AuthorId_CreatedAt";

    /// <summary>The chip lookup (FEAT-017): equality on the normalised chip and the type; only rows that have a chip.</summary>
    internal const string ChipMatchIndex = "IX_Listings_ChipMatch";
    internal const string ChipMatchFilter = "[ChipNumber] IS NOT NULL";

    /// <summary>The retention job's lookup (FEAT-028): Closed, not deleted listings that have a deletion date.</summary>
    internal const string RetentionDueIndex = "IX_Listings_RetentionDue";
    internal const string RetentionDueFilter = "[Status] = 2 AND [IsDeleted] = 0 AND [RetentionDueAt] IS NOT NULL";

    /// <summary>The purge queue (FEAT-028): the soft-deleted rows waiting to be deleted for good, oldest first.</summary>
    internal const string PurgeQueueIndex = "IX_Listings_PurgeQueue";
    internal const string PurgeQueueFilter = "[IsDeleted] = 1";

    /// <summary>The spatial index on the public point; created by raw SQL in the migration because EF Core cannot create spatial indexes.</summary>
    internal const string PublicLocationSpatialIndex = "SIX_Listings_PublicLocation";

    /// <summary>
    /// Where-now only on a Found listing that is not a sighting; a name only with Shelter or VetClinic (2 to 100 characters), never with
    /// WithFinder; Lost listings and sightings carry neither (US-4, ADR design section 5).
    /// </summary>
    internal const string WhereNowConsistency =
        "([WhereNow] IS NULL AND [WhereNowName] IS NULL AND ([Type] = 1 OR [SightingOnly] = 1)) OR " +
        "([Type] = 2 AND [SightingOnly] = 0 AND (([WhereNow] = 1 AND [WhereNowName] IS NULL) OR " +
        "([WhereNow] IN (2, 3) AND [WhereNowName] IS NOT NULL AND LEN([WhereNowName]) BETWEEN 2 AND 100)))";

    public void Configure(EntityTypeBuilder<Listing> builder)
    {
        builder.ToTable(
            "Listings",
            table =>
            {
                table.HasCheckConstraint("CK_Listings_Type", "[Type] IN (1, 2)");
                table.HasCheckConstraint("CK_Listings_Species", "[Species] IN (1, 2, 3, 4)");
                table.HasCheckConstraint("CK_Listings_Status", "[Status] IN (1, 2, 3)");
                table.HasCheckConstraint("CK_Listings_Size", "[Size] IS NULL OR [Size] IN (1, 2, 3)");
                table.HasCheckConstraint("CK_Listings_Collar", "[Collar] IN (1, 2, 3)");
                table.HasCheckConstraint("CK_Listings_CloseReason", "[CloseReason] IS NULL OR [CloseReason] IN (1, 2, 3, 4)");
                table.HasCheckConstraint("CK_Listings_StatusBeforeRemoval", "[StatusBeforeRemoval] IS NULL OR [StatusBeforeRemoval] IN (1, 2)");
                table.HasCheckConstraint("CK_Listings_RadiusMetres", "[RadiusMetres] BETWEEN 50 AND 10000");
                table.HasCheckConstraint("CK_Listings_SightingOnly", "[SightingOnly] = 0 OR [Type] = 2");
                table.HasCheckConstraint("CK_Listings_WhereNow", "[WhereNow] IS NULL OR [WhereNow] IN (1, 2, 3)");
                table.HasCheckConstraint("CK_Listings_WhereNowConsistency", WhereNowConsistency);
                table.HasCheckConstraint("CK_Listings_ChipMatchSince", "[ChipMatchSince] IS NULL OR [ChipNumber] IS NOT NULL");
                table.HasCheckConstraint("CK_Listings_RetentionNotice", "[RetentionNoticeAt] IS NULL OR [RetentionDueAt] IS NOT NULL");
            });

        builder.HasKey(listing => listing.Id);
        builder.Property(listing => listing.Id).ValueGeneratedNever();

        builder.Property(listing => listing.Type).HasConversion<byte>().HasColumnType("tinyint");
        builder.Property(listing => listing.Species).HasConversion<byte>().HasColumnType("tinyint");
        builder.Property(listing => listing.Status).HasConversion<byte>().HasColumnType("tinyint");
        builder.Property(listing => listing.IsDeleted);
        builder.Property(listing => listing.DeletedAt);

        builder.Property(listing => listing.Title).IsRequired().HasMaxLength(ListingTitle.MaxLength);
        builder.Property(listing => listing.AreaText).IsRequired().HasMaxLength(AreaText.MaxLength);

        // The domain keeps plain coordinates; the columns are geography (SRID 4326, X = longitude, Y = latitude).
        builder.Property(listing => listing.Location).HasConversion<GeoPointConverter>().HasColumnType("geography").IsRequired();
        builder.Property(listing => listing.PublicLocation).HasConversion<GeoPointConverter>().HasColumnType("geography").IsRequired();

        builder.Property(listing => listing.RadiusMetres);
        builder.Property(listing => listing.OccurredOn).HasColumnType("date");
        builder.Property(listing => listing.Description).IsRequired().HasMaxLength(Listing.MaxDescriptionLength);
        builder.Property(listing => listing.Breed).HasMaxLength(Listing.MaxBreedLength);
        builder.Property(listing => listing.Colour).HasMaxLength(Listing.MaxColourLength);
        builder.Property(listing => listing.Size).HasConversion<byte?>().HasColumnType("tinyint");
        builder.Property(listing => listing.Collar).HasConversion<byte>().HasColumnType("tinyint");
        builder.Property(listing => listing.ChipNumber).HasMaxLength(ChipNumber.MaxLength);
        builder.Property(listing => listing.ChipMatchSince);
        builder.Property(listing => listing.SightingOnly);
        builder.Property(listing => listing.WhereNow).HasConversion<byte?>().HasColumnType("tinyint");
        builder.Property(listing => listing.WhereNowName).HasMaxLength(WhereNow.MaxNameLength);

        builder.Property(listing => listing.CloseReason).HasConversion<byte?>().HasColumnType("tinyint");
        builder.Property(listing => listing.ClosedAt);
        builder.Property(listing => listing.RetentionDueAt);
        builder.Property(listing => listing.RetentionNoticeAt);
        builder.Property(listing => listing.StatusBeforeRemoval).HasConversion<byte?>().HasColumnType("tinyint");
        builder.Property(listing => listing.RemovalReason).HasMaxLength(500);
        builder.Property(listing => listing.RemovedAt);

        builder.Property(listing => listing.CreatedAt);
        builder.Property(listing => listing.UpdatedAt);
        builder.Property(listing => listing.Version).IsRowVersion();

        // A listing is soft-deleted first and deleted for good by the purge worker (FEAT-028); its photo rows go with it. The author link never cascades.
        builder.HasOne<Author>()
            .WithMany()
            .HasForeignKey(listing => listing.AuthorId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasMany(listing => listing.Photos)
            .WithOne()
            .HasForeignKey(photo => photo.ListingId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(listing => listing.Photos).UsePropertyAccessMode(PropertyAccessMode.Field);

        // Newest-first browse and filtered scans of the public listings.
        builder.HasIndex(listing => new { listing.CreatedAt, listing.Id }, PublicCreatedAtIndex)
            .IsDescending(true, false)
            .IncludeProperties(listing => new { listing.Type, listing.Species, listing.OccurredOn, listing.AreaText, listing.Title, listing.SightingOnly })
            .HasFilter(PublicFilter);

        builder.HasIndex(listing => new { listing.Type, listing.Species, listing.OccurredOn }, PublicTypeSpeciesOccurredOnIndex)
            .HasFilter(PublicFilter);

        // My listings, and the daily and active caps.
        builder.HasIndex(listing => new { listing.AuthorId, listing.CreatedAt }, AuthorCreatedAtIndex)
            .IncludeProperties(listing => new { listing.Status, listing.IsDeleted });

        // FEAT-028: the retention job reads only Closed listings with a date; the purge worker reads only the soft-deleted rows.
        builder.HasIndex(listing => listing.RetentionDueAt, RetentionDueIndex)
            .IncludeProperties(listing => new { listing.AuthorId, listing.RetentionNoticeAt })
            .HasFilter(RetentionDueFilter);

        builder.HasIndex(listing => listing.DeletedAt, PurgeQueueIndex)
            .HasFilter(PurgeQueueFilter);

        // The chip lookup, the hold check, the fan-out and the badge: one seek on (chip, type), everything else covered.
        builder.HasIndex(listing => new { listing.ChipNumber, listing.Type }, ChipMatchIndex)
            .IncludeProperties(listing => new { listing.Status, listing.IsDeleted, listing.AuthorId, listing.ChipMatchSince, listing.CreatedAt })
            .HasFilter(ChipMatchFilter);
    }
}
