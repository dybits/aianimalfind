using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Auth.Infrastructure.Persistence.Configurations;

/// <summary>
/// The external logins of an account (the Google identity). The primary key (provider, provider key) already lets one Google
/// account id belong to one account only; this index adds the other half of BR-2: one account has at most one identity per
/// provider.
/// </summary>
internal sealed class UserLoginConfiguration : IEntityTypeConfiguration<IdentityUserLogin<Guid>>
{
    /// <summary>Name of the unique index on (user, provider).</summary>
    public const string UserProviderIndexName = "UX_UserLogins_UserId_LoginProvider";

    public void Configure(EntityTypeBuilder<IdentityUserLogin<Guid>> builder)
    {
        builder.HasIndex(login => new { login.UserId, login.LoginProvider })
            .HasDatabaseName(UserProviderIndexName)
            .IsUnique();
    }
}
