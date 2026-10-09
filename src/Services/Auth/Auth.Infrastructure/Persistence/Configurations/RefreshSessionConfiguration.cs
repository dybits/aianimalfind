using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Tokens;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Auth.Infrastructure.Persistence.Configurations;

/// <summary>Session-level facts of a login chain: owner, absolute expiry and revocation.</summary>
internal sealed class RefreshSessionConfiguration : IEntityTypeConfiguration<RefreshSession>
{
    public void Configure(EntityTypeBuilder<RefreshSession> builder)
    {
        builder.ToTable("RefreshSessions");

        builder.HasKey(session => session.Id);
        builder.Property(session => session.Id).ValueGeneratedOnAdd();

        builder.Property(session => session.CreatedAt).IsRequired();
        builder.Property(session => session.ExpiresAt).IsRequired();
        builder.Property(session => session.RevocationReason).HasConversion<byte>();

        // SHA-256 of the security stamp the session was created under (ADR-0010). No default value in the model: the
        // migration fills existing rows with 32 zero bytes, which never match a real stamp.
        builder.Property(session => session.StampHash)
            .IsRequired()
            .HasColumnType("binary(32)");

        // Deleting a user removes the sessions (and through them the tokens): GDPR readiness.
        builder.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(session => session.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        // Serves the session cap and the opportunistic cleanup at login.
        builder.HasIndex(session => new { session.UserId, session.ExpiresAt });
    }
}
