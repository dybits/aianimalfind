using Main.Domain.Listings;
using Main.Domain.Matching;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Main.Infrastructure.Persistence.Configurations;

/// <summary>The <c>main.MatchDismissals</c> table. The counterpart has no foreign key on purpose: it may be deleted while the row stays harmless.</summary>
internal sealed class MatchDismissalConfiguration : IEntityTypeConfiguration<MatchDismissal>
{
    internal const string CounterpartIndex = "IX_MatchDismissals_CounterpartListingId";

    public void Configure(EntityTypeBuilder<MatchDismissal> builder)
    {
        builder.ToTable("MatchDismissals");

        builder.HasKey(dismissal => new { dismissal.ListingId, dismissal.CounterpartListingId });
        builder.Property(dismissal => dismissal.ListingId).ValueGeneratedNever();
        builder.Property(dismissal => dismissal.CounterpartListingId).ValueGeneratedNever();
        builder.Property(dismissal => dismissal.DismissedAt);

        builder.HasOne<Listing>()
            .WithMany()
            .HasForeignKey(dismissal => dismissal.ListingId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(dismissal => dismissal.CounterpartListingId, CounterpartIndex);
    }
}
