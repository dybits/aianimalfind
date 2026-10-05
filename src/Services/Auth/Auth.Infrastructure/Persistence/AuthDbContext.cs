using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence.Configurations;
using Auth.Infrastructure.Tokens;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Auth.Infrastructure.Persistence;

/// <summary>
/// EF Core context of the Auth database (schema <c>auth</c>): the Identity tables plus the refresh sessions.
/// All primary keys are EF Core sequential GUIDs.
/// </summary>
public sealed class AuthDbContext(DbContextOptions<AuthDbContext> options)
    : IdentityDbContext<AppUser, AppRole, Guid>(options)
{
    /// <summary>The SQL schema that owns every Auth table.</summary>
    public const string Schema = "auth";

    /// <summary>Refresh sessions: one per login.</summary>
    public DbSet<RefreshSession> RefreshSessions => Set<RefreshSession>();

    /// <summary>Refresh tokens (hashes only) of the sessions.</summary>
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        base.OnModelCreating(builder);

        builder.HasDefaultSchema(Schema);
        builder.ApplyIdentityTableNames();
        builder.ApplyConfiguration(new AppUserConfiguration());
        builder.ApplyConfiguration(new AppRoleConfiguration());
        builder.ApplyConfiguration(new RefreshSessionConfiguration());
        builder.ApplyConfiguration(new RefreshTokenConfiguration());
    }
}
