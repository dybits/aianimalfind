using Auth.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Auth.Infrastructure.Persistence.Configurations;

/// <summary>Customises the Identity user: data minimisation and a unique email index.</summary>
internal sealed class AppUserConfiguration : IEntityTypeConfiguration<AppUser>
{
    /// <summary>Name of the unique, filtered index on the normalised email.</summary>
    public const string EmailIndexName = "UX_Users_NormalizedEmail";

    public void Configure(EntityTypeBuilder<AppUser> builder)
    {
        // BR-9: Auth stores the email and the password hash only; phone numbers never belong in Auth.
        builder.Ignore(user => user.PhoneNumber);
        builder.Ignore(user => user.PhoneNumberConfirmed);

        builder.Property(user => user.CreatedAt).IsRequired();
        builder.Property(user => user.GoogleEmailAuthoritative).IsRequired();

        // FEAT-040: the stored moment of the automatic removal (null = never removed) and the "Main protects this account" mark.
        // Only the removal worker, registration and the guarded SQL write them: Identity's UpdateAsync must never write stale values back (SEC-F40-02).
        builder.Property(user => user.RemovalDueAt).Metadata.SetAfterSaveBehavior(Microsoft.EntityFrameworkCore.Metadata.PropertySaveBehavior.Ignore);
        builder.Property(user => user.RemovalKept).IsRequired().HasDefaultValue(false).Metadata.SetAfterSaveBehavior(Microsoft.EntityFrameworkCore.Metadata.PropertySaveBehavior.Ignore);

        // Replaces Identity's non-unique index: closes the duplicate-registration race at database level.
        builder.HasIndex(user => user.NormalizedEmail)
            .HasDatabaseName(EmailIndexName)
            .IsUnique()
            .HasFilter("[NormalizedEmail] IS NOT NULL");
    }
}
