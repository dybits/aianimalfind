using Main.Domain.Authors;
using Main.Domain.Listings;
using Main.Domain.Matching;
using Main.Domain.Moderation;
using Main.Infrastructure.Outbox;
using Main.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Persistence;

/// <summary>
/// EF Core context of the Main database (schema <c>main</c>): authors, listings with their photos, reports, the moderation audit trail and the outbox. All primary keys
/// are EF Core sequential GUIDs; the <c>geography</c> columns are NetTopologySuite points mapped from the domain's plain coordinates.
/// </summary>
public sealed class MainDbContext(DbContextOptions<MainDbContext> options) : DbContext(options)
{
    /// <summary>The SQL schema that owns every Main table.</summary>
    public const string Schema = "main";

    /// <summary>The Auth accounts Main has seen (user id and email snapshot).</summary>
    public DbSet<Author> Authors => Set<Author>();

    public DbSet<Listing> Listings => Set<Listing>();

    public DbSet<ListingPhoto> ListingPhotos => Set<ListingPhoto>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    /// <summary>Reports of listings by signed-in users (US-6).</summary>
    public DbSet<ListingReport> ListingReports => Set<ListingReport>();

    /// <summary>The append-only audit trail of moderator actions (US-7).</summary>
    public DbSet<ModerationAction> ModerationActions => Set<ModerationAction>();

    /// <summary>Signal versions that make Main republish a listing's state document without changing the listing (FEAT-017).</summary>
    public DbSet<ListingAiSignal> ListingAiSignals => Set<ListingAiSignal>();

    /// <summary>Counterparts an author hid from their own list.</summary>
    public DbSet<MatchDismissal> MatchDismissals => Set<MatchDismissal>();

    /// <summary>When the author last looked at the matches of a listing.</summary>
    public DbSet<MatchSeen> MatchSeen => Set<MatchSeen>();

    /// <summary>The keyless, read-only public view of listings for the search (a SQL query, not a table).</summary>
    internal DbSet<ListingSearchRow> ListingSearch => Set<ListingSearchRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        base.OnModelCreating(modelBuilder);

        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfiguration(new AuthorConfiguration());
        modelBuilder.ApplyConfiguration(new ListingConfiguration());
        modelBuilder.ApplyConfiguration(new ListingPhotoConfiguration());
        modelBuilder.ApplyConfiguration(new OutboxMessageConfiguration());
        modelBuilder.ApplyConfiguration(new ListingReportConfiguration());
        modelBuilder.ApplyConfiguration(new ModerationActionConfiguration());
        modelBuilder.ApplyConfiguration(new ListingAiSignalConfiguration());
        modelBuilder.ApplyConfiguration(new MatchDismissalConfiguration());
        modelBuilder.ApplyConfiguration(new MatchSeenConfiguration());
        modelBuilder.ApplyConfiguration(new ListingSearchRowConfiguration());
    }
}
