using Main.Domain.Authors;
using Main.Domain.Listings;
using Main.Domain.Moderation;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Main.Infrastructure.Persistence.Configurations;

/// <summary>
/// The <c>main.ListingReports</c> table (US-6): one report per listing and reporter, open until a moderator resolves it. Reports are
/// never deleted (soft-deleted listings keep theirs), so the foreign keys do not cascade.
/// </summary>
internal sealed class ListingReportConfiguration : IEntityTypeConfiguration<ListingReport>
{
    internal const string ListingReporterIndex = "UX_ListingReports_ListingId_ReporterId";
    internal const string OpenIndex = "IX_ListingReports_Open";
    internal const string ReporterCreatedAtIndex = "IX_ListingReports_ReporterId_CreatedAt";

    /// <summary>The filter of the index that serves the queue: only unresolved reports.</summary>
    internal const string OpenFilter = "[ResolvedAt] IS NULL";

    public void Configure(EntityTypeBuilder<ListingReport> builder)
    {
        builder.ToTable(
            "ListingReports",
            table =>
            {
                table.HasCheckConstraint("CK_ListingReports_Reason", "[Reason] IN (1, 2, 3, 4)");
                table.HasCheckConstraint("CK_ListingReports_Resolution", "[Resolution] IS NULL OR [Resolution] IN (1, 2, 3)");
                table.HasCheckConstraint(
                    "CK_ListingReports_Resolved",
                    "([ResolvedAt] IS NULL AND [Resolution] IS NULL) OR ([ResolvedAt] IS NOT NULL AND [Resolution] IS NOT NULL)");
            });

        // The application assigns the key (an EF sequential GUID taken before the save): it must not be store-generated (lesson MB-D1).
        builder.HasKey(report => report.Id);
        builder.Property(report => report.Id).ValueGeneratedNever();

        builder.Property(report => report.Reason).HasConversion<byte>().HasColumnType("tinyint");
        builder.Property(report => report.Comment).HasMaxLength(ListingReport.MaxCommentLength);
        builder.Property(report => report.CreatedAt);
        builder.Property(report => report.ResolvedAt);
        builder.Property(report => report.Resolution).HasConversion<byte?>().HasColumnType("tinyint");

        builder.HasOne<Listing>()
            .WithMany()
            .HasForeignKey(report => report.ListingId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasOne<Author>()
            .WithMany()
            .HasForeignKey(report => report.ReporterId)
            .OnDelete(DeleteBehavior.NoAction);

        // A user reports a listing once; a second report violates this index (2601/2627) and is answered 409.
        builder.HasIndex(report => new { report.ListingId, report.ReporterId }, ListingReporterIndex).IsUnique();

        // The queue and the actions only read the unresolved reports of a listing.
        builder.HasIndex(report => report.ListingId, OpenIndex).HasFilter(OpenFilter);

        // The reports-per-hour limit counts the recent reports of a reporter.
        builder.HasIndex(report => new { report.ReporterId, report.CreatedAt }, ReporterCreatedAtIndex);
    }
}
