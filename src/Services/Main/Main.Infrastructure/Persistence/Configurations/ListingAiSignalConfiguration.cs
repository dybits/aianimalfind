using Main.Domain.Listings;
using Main.Domain.Matching;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Main.Infrastructure.Persistence.Configurations;

/// <summary>The <c>main.ListingAiSignals</c> table: one row per listing whose state document must be republished although the listing did not change (FEAT-017).</summary>
internal sealed class ListingAiSignalConfiguration : IEntityTypeConfiguration<ListingAiSignal>
{
    public void Configure(EntityTypeBuilder<ListingAiSignal> builder)
    {
        builder.ToTable("ListingAiSignals");

        builder.HasKey(signal => signal.ListingId);
        builder.Property(signal => signal.ListingId).ValueGeneratedNever();
        builder.Property(signal => signal.Version).IsRowVersion();
        builder.Property(signal => signal.SignalledAt);

        builder.HasOne<Listing>()
            .WithMany()
            .HasForeignKey(signal => signal.ListingId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
