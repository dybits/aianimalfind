using Main.Domain.ContactRequests;
using Main.Domain.Email;
using Main.Domain.MatchNotices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Main.Infrastructure.Persistence.Configurations;

/// <summary>
/// The <c>main.EmailOutbox</c> table (FEAT-011, ADR-0023): e-mails still to send, ids only - never an address or a text. The key is a
/// <c>bigint</c> identity (rows are short-lived and nothing refers to them). A row about a contact request has a foreign key to it that
/// cascades (deleting a request drops its unsent mails) and a filtered unique index that allows one mail per kind, request and recipient
/// (BR-13); a mail without a request (the neutral "not accepted") is not covered by it.
/// </summary>
internal sealed class EmailOutboxConfiguration : IEntityTypeConfiguration<EmailOutboxItem>
{
    internal const string MessageIdIndex = "UX_EmailOutbox_MessageId";
    internal const string NextAttemptIndex = "IX_EmailOutbox_NextAttemptAt";
    internal const string RecipientIndex = "IX_EmailOutbox_RecipientUserId";
    internal const string CounterpartIndex = "IX_EmailOutbox_CounterpartUserId";
    internal const string DedupIndex = "UX_EmailOutbox_Dedup";
    internal const string MatchDedupIndex = "UX_EmailOutbox_MatchDedup";
    internal const string RetentionPerRecipientIndex = "UX_EmailOutbox_RetentionPerRecipient";
    internal const string KindRefsCheck = "CK_EmailOutbox_KindRefs";

    public void Configure(EntityTypeBuilder<EmailOutboxItem> builder)
    {
        builder.ToTable(
            "EmailOutbox",
            table => table.HasCheckConstraint(
                KindRefsCheck,
                "([Kind] IN (50, 51) AND [MatchNoticeId] IS NOT NULL AND [ContactRequestId] IS NULL AND [CounterpartUserId] IS NULL) OR ([Kind] NOT IN (50, 51) AND [MatchNoticeId] IS NULL)"));

        builder.HasKey(item => item.Id);
        builder.Property(item => item.Id).HasColumnType("bigint").ValueGeneratedOnAdd();

        builder.Property(item => item.MessageId).ValueGeneratedNever();
        builder.Property(item => item.Kind).HasConversion<byte>().HasColumnType("tinyint");
        builder.Property(item => item.RecipientUserId);
        builder.Property(item => item.CounterpartUserId);
        builder.Property(item => item.ContactRequestId);
        builder.Property(item => item.MatchNoticeId);
        builder.Property(item => item.CreatedAt);
        builder.Property(item => item.Attempts);
        builder.Property(item => item.NextAttemptAt);
        builder.Property(item => item.LockedUntil);
        builder.Property(item => item.FailedAt);
        builder.Property(item => item.LastFailure).HasMaxLength(EmailOutboxItem.MaxFailureLength).IsUnicode(false);

        builder.HasIndex(item => item.MessageId, MessageIdIndex).IsUnique();

        // The dispatcher's query: rows that are still retried, soonest first. Permanently failed rows are left out.
        builder.HasIndex(item => item.NextAttemptAt, NextAttemptIndex).HasFilter("[FailedAt] IS NULL");

        // The erasure of an account removes the rows where the user is the recipient or the counterpart.
        builder.HasIndex(item => item.RecipientUserId, RecipientIndex);
        builder.HasIndex(item => item.CounterpartUserId, CounterpartIndex);

        // BR-13: at most one e-mail per event and recipient. A second insert is refused by the database; the producers never surface it.
        builder.HasIndex(item => new { item.Kind, item.ContactRequestId, item.RecipientUserId }, DedupIndex)
            .IsUnique()
            .HasFilter("[ContactRequestId] IS NOT NULL");

        // FEAT-025: one match e-mail per kind, notice and recipient.
        builder.HasIndex(item => new { item.Kind, item.MatchNoticeId, item.RecipientUserId }, MatchDedupIndex)
            .IsUnique()
            .HasFilter("[MatchNoticeId] IS NOT NULL");

        // FEAT-028: at most one pending retention warning (kind 60) per author; the dispatcher lists all of the author's listings in it.
        builder.HasIndex(item => item.RecipientUserId, RetentionPerRecipientIndex)
            .IsUnique()
            .HasFilter("[Kind] = 60 AND [FailedAt] IS NULL");

        builder.HasOne<MatchNotice>()
            .WithMany()
            .HasForeignKey(item => item.MatchNoticeId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasOne<ContactRequest>()
            .WithMany()
            .HasForeignKey(item => item.ContactRequestId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
