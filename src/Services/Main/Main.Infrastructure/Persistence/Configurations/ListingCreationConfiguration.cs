using Main.Domain.Listings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Main.Infrastructure.Persistence.Configurations;

/// <summary>
/// The <c>main.ListingCreations</c> table (FEAT-028, ADR-0039): the creation ledger the daily create cap counts. The key is the listing id and there is
/// deliberately no foreign key - the row must outlive a listing that was deleted for good. Rows older than 48 hours are pruned by the retention worker.
/// </summary>
internal sealed class ListingCreationConfiguration : IEntityTypeConfiguration<ListingCreation>
{
    internal const string AuthorCreatedAtIndex = "IX_ListingCreations_Author_CreatedAt";

    public void Configure(EntityTypeBuilder<ListingCreation> builder)
    {
        builder.ToTable("ListingCreations");

        builder.HasKey(creation => creation.ListingId);
        builder.Property(creation => creation.ListingId).ValueGeneratedNever();

        builder.Property(creation => creation.AuthorId);
        builder.Property(creation => creation.CreatedAt);

        // The daily cap counts one author's rows of the last 24 hours; the prune deletes by time.
        builder.HasIndex(creation => new { creation.AuthorId, creation.CreatedAt }, AuthorCreatedAtIndex);
    }
}
