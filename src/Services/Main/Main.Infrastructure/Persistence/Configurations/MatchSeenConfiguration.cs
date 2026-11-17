using Main.Domain.Listings;
using Main.Domain.Matching;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Main.Infrastructure.Persistence.Configurations;

/// <summary>The <c>main.MatchSeen</c> table: when the author last looked at the matches of a listing (the badge).</summary>
internal sealed class MatchSeenConfiguration : IEntityTypeConfiguration<MatchSeen>
{
    public void Configure(EntityTypeBuilder<MatchSeen> builder)
    {
        builder.ToTable("MatchSeen");

        builder.HasKey(seen => seen.ListingId);
        builder.Property(seen => seen.ListingId).ValueGeneratedNever();
        builder.Property(seen => seen.SeenAt);

        builder.HasOne<Listing>()
            .WithMany()
            .HasForeignKey(seen => seen.ListingId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
