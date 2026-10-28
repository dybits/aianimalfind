using Main.Domain.Email;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Main.Infrastructure.Persistence.Configurations;

/// <summary>
/// The <c>main.EmailOutbox</c> table (FEAT-011, ADR-0023): e-mails still to send, ids only - never an address or a text. The key is a
/// <c>bigint</c> identity (rows are short-lived and nothing refers to them). There is deliberately no foreign key to the contact
/// requests yet: that table arrives with the next migration, which adds the key and the de-duplication index.
/// </summary>
internal sealed class EmailOutboxConfiguration : IEntityTypeConfiguration<EmailOutboxItem>
{
    internal const string MessageIdIndex = "UX_EmailOutbox_MessageId";
    internal const string NextAttemptIndex = "IX_EmailOutbox_NextAttemptAt";
    internal const string RecipientIndex = "IX_EmailOutbox_RecipientUserId";
    internal const string CounterpartIndex = "IX_EmailOutbox_CounterpartUserId";

    public void Configure(EntityTypeBuilder<EmailOutboxItem> builder)
    {
        builder.ToTable("EmailOutbox");

        builder.HasKey(item => item.Id);
        builder.Property(item => item.Id).HasColumnType("bigint").ValueGeneratedOnAdd();

        builder.Property(item => item.MessageId).ValueGeneratedNever();
        builder.Property(item => item.Kind).HasConversion<byte>().HasColumnType("tinyint");
        builder.Property(item => item.RecipientUserId);
        builder.Property(item => item.CounterpartUserId);
        builder.Property(item => item.ContactRequestId);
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
    }
}
