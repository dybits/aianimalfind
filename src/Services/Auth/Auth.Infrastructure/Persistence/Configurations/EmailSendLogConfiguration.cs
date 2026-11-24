using Auth.Infrastructure.Email;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Auth.Infrastructure.Persistence.Configurations;

/// <summary><c>auth.EmailSendLog</c> (FEAT-018, SEC-013-04): the send times of the shared e-mail budget. No foreign key, no user id, no address.</summary>
internal sealed class EmailSendLogConfiguration : IEntityTypeConfiguration<EmailSendLogEntry>
{
    public const string TableName = "EmailSendLog";
    public const string SentAtIndexName = "IX_EmailSendLog_SentAt";

    public void Configure(EntityTypeBuilder<EmailSendLogEntry> builder)
    {
        builder.ToTable(TableName);

        builder.HasKey(entry => entry.Id);
        builder.Property(entry => entry.Id).ValueGeneratedOnAdd();
        builder.Property(entry => entry.SentAt).IsRequired();

        builder.HasIndex(entry => entry.SentAt).HasDatabaseName(SentAtIndexName);
    }
}
