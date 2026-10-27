using Main.Domain.Moderation;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Main.Infrastructure.Persistence.Configurations;

/// <summary>
/// The <c>main.ModerationActions</c> table: the audit trail of moderator actions (US-7). Append-only by code - nothing in the
/// application updates or deletes a row. The actor is the Auth account id plus an email snapshot, so there is no foreign key to the
/// author table (a moderator need not have written a listing). The actor email is nulled when the moderator deletes the account.
/// </summary>
internal sealed class ModerationActionConfiguration : IEntityTypeConfiguration<ModerationAction>
{
    internal const string ListingOccurredAtIndex = "IX_ModerationActions_ListingId_OccurredAt";

    public void Configure(EntityTypeBuilder<ModerationAction> builder)
    {
        builder.ToTable(
            "ModerationActions",
            table =>
            {
                table.HasCheckConstraint("CK_ModerationActions_Action", "[Action] IN (1, 2, 3)");
                table.HasCheckConstraint("CK_ModerationActions_ResultingStatus", "[ResultingStatus] IS NULL OR [ResultingStatus] IN (1, 2, 3)");
            });

        builder.HasKey(action => action.Id);
        builder.Property(action => action.Id).ValueGeneratedNever();

        builder.Property(action => action.ActorUserId);
        builder.Property(action => action.ActorEmail).HasMaxLength(254);
        builder.Property(action => action.Action).HasConversion<byte>().HasColumnType("tinyint");
        builder.Property(action => action.Reason).IsRequired().HasMaxLength(ModerationReason.MaxLength);
        builder.Property(action => action.OccurredAt);
        builder.Property(action => action.ResultingStatus).HasConversion<byte?>().HasColumnType("tinyint");
        builder.Property(action => action.ActiveLimitApplied).HasDefaultValue(false);

        // No foreign key to Listings (FEAT-010): the audit trail outlives a listing that was hard-deleted by an account erasure.
        // ListingId stays a plain, pseudonymous id; the index below is kept for the staff view.
        builder.HasIndex(action => new { action.ListingId, action.OccurredAt }, ListingOccurredAtIndex);
    }
}
