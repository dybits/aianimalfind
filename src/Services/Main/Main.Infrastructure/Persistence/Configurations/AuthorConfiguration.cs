using Main.Domain.Authors;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Main.Infrastructure.Persistence.Configurations;

/// <summary>The snapshot of an Auth account: the key is the token <c>sub</c> (never generated here), the email is the token claim.</summary>
internal sealed class AuthorConfiguration : IEntityTypeConfiguration<Author>
{
    public void Configure(EntityTypeBuilder<Author> builder)
    {
        builder.ToTable(
            "Authors",
            table => table.HasCheckConstraint(
                "CK_Authors_Erased",
                "([ErasedAt] IS NULL AND [Email] IS NOT NULL) OR ([ErasedAt] IS NOT NULL AND [Email] IS NULL)"));

        builder.HasKey(author => author.UserId);
        builder.Property(author => author.UserId).ValueGeneratedNever();

        // NULL exactly when the account was erased (CK_Authors_Erased): the row is then a tombstone with the id and times only.
        builder.Property(author => author.Email).HasMaxLength(Author.MaxEmailLength);
        builder.Property(author => author.ErasedAt);
        builder.Property(author => author.FirstSeenAt).IsRequired();
        builder.Property(author => author.UpdatedAt).IsRequired();

        // FEAT-025: the AI-match e-mail choice (on by default) and the snapshot of the verified-address claim (off until the next authenticated call).
        builder.Property(author => author.AiMatchEmails).HasDefaultValue(true).HasSentinel(true);
        builder.Property(author => author.AiMatchEmailsChangedAt);
        builder.Property(author => author.EmailVerified).HasDefaultValue(false);
    }
}
