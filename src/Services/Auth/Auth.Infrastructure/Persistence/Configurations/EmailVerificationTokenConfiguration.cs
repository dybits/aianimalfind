using Auth.Infrastructure.EmailVerification;
using Auth.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Auth.Infrastructure.Persistence.Configurations;

/// <summary>
/// <c>auth.EmailVerificationTokens</c> (FEAT-013, ADR-0025): hashed single-use verification links. Deleted with the account by the foreign key cascade.
/// </summary>
internal sealed class EmailVerificationTokenConfiguration : IEntityTypeConfiguration<EmailVerificationToken>
{
    public const string TokenHashIndexName = "IX_EmailVerificationTokens_TokenHash";
    public const string UserIssuedIndexName = "IX_EmailVerificationTokens_UserId_IssuedAt";
    public const string ExpiryCheckName = "CK_EmailVerificationTokens_Expiry";
    public const string StateCheckName = "CK_EmailVerificationTokens_State";

    public void Configure(EntityTypeBuilder<EmailVerificationToken> builder)
    {
        builder.ToTable("EmailVerificationTokens", table =>
        {
            table.HasCheckConstraint(ExpiryCheckName, "[ExpiresAt] > [IssuedAt]");
            table.HasCheckConstraint(StateCheckName, "NOT ([ConsumedAt] IS NOT NULL AND [SupersededAt] IS NOT NULL)");
        });

        builder.HasKey(token => token.Id);
        builder.Property(token => token.Id).ValueGeneratedOnAdd();

        builder.Property(token => token.TokenHash).IsRequired().HasColumnType("binary(32)");
        builder.Property(token => token.IssuedAt).IsRequired();
        builder.Property(token => token.ExpiresAt).IsRequired();

        builder.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(token => token.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(token => token.TokenHash).IsUnique().HasDatabaseName(TokenHashIndexName);
        builder.HasIndex(token => new { token.UserId, token.IssuedAt }).HasDatabaseName(UserIssuedIndexName);
    }
}
