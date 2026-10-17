using Main.Domain.Authors;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Main.Infrastructure.Persistence.Configurations;

/// <summary>The snapshot of an Auth account: the key is the token <c>sub</c> (never generated here), the email is the token claim.</summary>
internal sealed class AuthorConfiguration : IEntityTypeConfiguration<Author>
{
    public void Configure(EntityTypeBuilder<Author> builder)
    {
        builder.ToTable("Authors");

        builder.HasKey(author => author.UserId);
        builder.Property(author => author.UserId).ValueGeneratedNever();

        builder.Property(author => author.Email).IsRequired().HasMaxLength(Author.MaxEmailLength);
        builder.Property(author => author.FirstSeenAt).IsRequired();
        builder.Property(author => author.UpdatedAt).IsRequired();
    }
}
