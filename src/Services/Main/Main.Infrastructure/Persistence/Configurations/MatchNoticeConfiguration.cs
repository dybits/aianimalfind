using Main.Domain.Listings;
using Main.Domain.MatchNotices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Main.Infrastructure.Persistence.Configurations;

/// <summary>
/// The <c>main.MatchNotices</c> ledger (FEAT-025, ADR-0037): ids and small codes only. The unique index of (listing, counterpart, source) is the
/// "one mail per pair and recipient, ever" rule; the two filtered indexes serve the queue pass (oldest pending first) and the daily cap count.
/// Foreign keys to <c>Listings</c> are NO ACTION: rows are deleted explicitly before a listing is hard-deleted.
/// </summary>
internal sealed class MatchNoticeConfiguration : IEntityTypeConfiguration<MatchNotice>
{
    internal const string PairIndex = "UX_MatchNotices_Listing_Counterpart_Source";
    internal const string PendingIndex = "IX_MatchNotices_Pending";
    internal const string QueuedIndex = "IX_MatchNotices_Queued";
    internal const string CounterpartIndex = "IX_MatchNotices_CounterpartListingId";

    public void Configure(EntityTypeBuilder<MatchNotice> builder)
    {
        builder.ToTable(
            "MatchNotices",
            table =>
            {
                table.HasCheckConstraint("CK_MatchNotices_Source", "[Source] IN (1, 2)");
                table.HasCheckConstraint("CK_MatchNotices_State", "[State] IN (1, 2, 3)");
                table.HasCheckConstraint("CK_MatchNotices_SkipReason", "([State] = 3 AND [SkipReason] IS NOT NULL) OR ([State] <> 3 AND [SkipReason] IS NULL)");
                table.HasCheckConstraint("CK_MatchNotices_QueuedAt", "([State] = 2 AND [QueuedAt] IS NOT NULL) OR ([State] <> 2 AND [QueuedAt] IS NULL)");
                table.HasCheckConstraint("CK_MatchNotices_DifferentListings", "[ListingId] <> [CounterpartListingId]");
                table.HasCheckConstraint("CK_MatchNotices_ScorePercent", "[ScorePercent] IS NULL OR [ScorePercent] BETWEEN 0 AND 100");
            });

        builder.HasKey(notice => notice.Id);
        builder.Property(notice => notice.Id).ValueGeneratedNever();
        builder.Property(notice => notice.ListingId);
        builder.Property(notice => notice.CounterpartListingId);
        builder.Property(notice => notice.RecipientUserId);
        builder.Property(notice => notice.Source).HasConversion<byte>().HasColumnType("tinyint");
        builder.Property(notice => notice.State).HasConversion<byte>().HasColumnType("tinyint");
        builder.Property(notice => notice.SkipReason).HasConversion<byte?>().HasColumnType("tinyint");
        builder.Property(notice => notice.ScorePercent).HasColumnType("smallint");
        builder.Property(notice => notice.DetectedAt);
        builder.Property(notice => notice.QueuedAt);
        builder.Property(notice => notice.DecidedAt);

        builder.HasIndex(notice => new { notice.ListingId, notice.CounterpartListingId, notice.Source }, PairIndex).IsUnique();
        builder.HasIndex(notice => new { notice.RecipientUserId, notice.Source, notice.DetectedAt }, PendingIndex).HasFilter("[State] = 1");
        builder.HasIndex(notice => new { notice.RecipientUserId, notice.Source, notice.QueuedAt }, QueuedIndex).HasFilter("[State] = 2");
        builder.HasIndex(notice => notice.CounterpartListingId, CounterpartIndex);

        builder.HasOne<Listing>()
            .WithMany()
            .HasForeignKey(notice => notice.ListingId)
            .OnDelete(DeleteBehavior.NoAction);
        builder.HasOne<Listing>()
            .WithMany()
            .HasForeignKey(notice => notice.CounterpartListingId)
            .OnDelete(DeleteBehavior.NoAction);
    }
}
