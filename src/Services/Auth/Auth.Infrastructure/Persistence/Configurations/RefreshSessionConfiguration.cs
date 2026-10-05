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

        // Deleting a user removes the sessions (and through them the tokens): GDPR readiness.
        builder.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(session => session.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        // Serves the session cap and the opportunistic cleanup at login.
        builder.HasIndex(session => new { session.UserId, session.ExpiresAt });
    }
}
