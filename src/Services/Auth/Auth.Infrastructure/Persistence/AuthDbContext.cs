using Auth.Infrastructure.DeletionConfirmations;
using Auth.Infrastructure.Email;
using Auth.Infrastructure.EmailVerification;
using Auth.Infrastructure.Erasure;
using Auth.Infrastructure.Google;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence.Configurations;
using Auth.Infrastructure.Tokens;
using Auth.Infrastructure.UnverifiedRemoval;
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

    /// <summary>The single-use ledger of redeemed Google sign-in proofs (ADR-0009).</summary>
    public DbSet<GoogleSignInRedemption> GoogleSignInRedemptions => Set<GoogleSignInRedemption>();

    /// <summary>The durable record of each erased account (FEAT-010): pending until Main confirms. No foreign key to <c>Users</c>.</summary>
    public DbSet<UserErasure> UserErasures => Set<UserErasure>();

    /// <summary>The temporary, purpose-bound address of an erased account until its confirmation e-mail is sent (FEAT-012). Foreign key to <c>UserErasures</c>, none to <c>Users</c>.</summary>
    internal DbSet<DeletionConfirmation> DeletionConfirmations => Set<DeletionConfirmation>();

    /// <summary>Hashed, single-use e-mail verification links (FEAT-013, ADR-0025). Foreign key to <c>Users</c> with cascade.</summary>
    internal DbSet<EmailVerificationToken> EmailVerificationTokens => Set<EmailVerificationToken>();

    /// <summary>The send times of the shared e-mail budget (FEAT-018, SEC-013-04). Timestamps only, no foreign key.</summary>
    internal DbSet<EmailSendLogEntry> EmailSendLog => Set<EmailSendLogEntry>();

    /// <summary>The single row that makes "one removal run a day" true with several replicas (FEAT-040, ADR-0043).</summary>
    internal DbSet<UnverifiedRemovalState> UnverifiedRemovalState => Set<UnverifiedRemovalState>();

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
        builder.ApplyConfiguration(new UserLoginConfiguration());
        builder.ApplyConfiguration(new GoogleSignInRedemptionConfiguration());
        builder.ApplyConfiguration(new UserErasureConfiguration());
        builder.ApplyConfiguration(new DeletionConfirmationConfiguration());
        builder.ApplyConfiguration(new EmailVerificationTokenConfiguration());
        builder.ApplyConfiguration(new EmailSendLogConfiguration());
        builder.ApplyConfiguration(new UnverifiedRemovalStateConfiguration());
    }
}
