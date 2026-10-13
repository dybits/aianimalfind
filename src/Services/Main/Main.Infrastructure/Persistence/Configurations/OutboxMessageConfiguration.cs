using Main.Infrastructure.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Main.Infrastructure.Persistence.Configurations;

/// <summary>The <c>main.OutboxMessages</c> table: events recorded in the same transaction as the change; nothing dispatches them yet.</summary>
internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    internal const string MessageIdIndex = "UX_OutboxMessages_MessageId";
    internal const string PendingIndex = "IX_OutboxMessages_Pending";

    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("OutboxMessages");

        builder.HasKey(message => message.Id);
        builder.Property(message => message.Id).ValueGeneratedOnAdd();

        builder.Property(message => message.MessageId);
        builder.Property(message => message.Type).IsRequired().HasMaxLength(100).IsUnicode(false);
        builder.Property(message => message.Payload).IsRequired();
        builder.Property(message => message.OccurredAt);
        builder.Property(message => message.DispatchedAt);
        builder.Property(message => message.Attempts);

        builder.HasIndex(message => message.MessageId, MessageIdIndex).IsUnique();

        // For the later dispatcher: the rows that still wait for delivery, oldest first.
        builder.HasIndex(message => message.OccurredAt, PendingIndex).HasFilter("[DispatchedAt] IS NULL");
    }
}
