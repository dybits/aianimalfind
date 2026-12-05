using Main.Domain.Listings;
using Main.Domain.Matching;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Main.Infrastructure.Persistence.Configurations;

/// <summary>The <c>main.MatchConfirmations</c> table (FEAT-029). The counterpart has no foreign key on purpose, like <c>MatchDismissals</c>: it may be deleted while the row stays harmless.</summary>
internal sealed class MatchConfirmationConfiguration : IEntityTypeConfiguration<MatchConfirmation>
{
    internal const string CounterpartIndex = "IX_MatchConfirmations_CounterpartListingId";
    internal const string KindCheck = "CK_MatchConfirmations_Kind";
    internal const string PairCheck = "CK_MatchConfirmations_Pair";

    public void Configure(EntityTypeBuilder<MatchConfirmation> builder)
    {
        builder.ToTable(
            "MatchConfirmations",
            table =>
            {
                table.HasCheckConstraint(KindCheck, "[MatchKind] IN (1, 2)");
                table.HasCheckConstraint(PairCheck, "[ListingId] <> [CounterpartListingId]");
            });

        builder.HasKey(confirmation => new { confirmation.ListingId, confirmation.CounterpartListingId });
        builder.Property(confirmation => confirmation.ListingId).ValueGeneratedNever();
        builder.Property(confirmation => confirmation.CounterpartListingId).ValueGeneratedNever();
        builder.Property(confirmation => confirmation.ConfirmedAt);
        builder.Property(confirmation => confirmation.Kind).HasColumnName("MatchKind");

        builder.HasOne<Listing>()
            .WithMany()
            .HasForeignKey(confirmation => confirmation.ListingId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(confirmation => confirmation.CounterpartListingId, CounterpartIndex);
    }
}
