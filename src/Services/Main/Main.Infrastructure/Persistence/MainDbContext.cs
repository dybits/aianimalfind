using Main.Domain.Authors;
using Main.Domain.ContactRequests;
using Main.Domain.Email;
using Main.Domain.Listings;
using Main.Domain.Matching;
using Main.Domain.MatchNotices;
using Main.Domain.Moderation;
using Main.Infrastructure.Erasure;
using Main.Infrastructure.Outbox;
using Main.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Persistence;

/// <summary>
/// EF Core context of the Main database (schema <c>main</c>): authors, listings with their photos, reports, the moderation audit trail, the outbox, the contact requests, the e-mails still to send and the photo folders still to erase. All primary keys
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

    /// <summary>Photo folders still to delete from Blob after an account erasure (FEAT-010).</summary>
    public DbSet<PhotoFolderErasure> PhotoFolderErasures => Set<PhotoFolderErasure>();

    /// <summary>E-mails still to send: ids only, the dispatcher resolves the address at send time (FEAT-011).</summary>
    public DbSet<EmailOutboxItem> EmailOutbox => Set<EmailOutboxItem>();

    /// <summary>Requests to share e-mail addresses about a listing; each row is also the consent record (FEAT-011).</summary>
    public DbSet<ContactRequest> ContactRequests => Set<ContactRequest>();
    /// <summary>Signal versions that make Main republish a listing's state document without changing the listing (FEAT-017).</summary>
    public DbSet<ListingAiSignal> ListingAiSignals => Set<ListingAiSignal>();

    /// <summary>Counterparts an author hid from their own list.</summary>
    public DbSet<MatchDismissal> MatchDismissals => Set<MatchDismissal>();

    /// <summary>The matches an author confirmed ("this is my pet"), one row per side and pair (FEAT-029).</summary>
    public DbSet<MatchConfirmation> MatchConfirmations => Set<MatchConfirmation>();

    /// <summary>When the author last looked at the matches of a listing.</summary>
    public DbSet<MatchSeen> MatchSeen => Set<MatchSeen>();

    /// <summary>The match-mail ledger: one row per recipient listing, counterpart and source (FEAT-025, ids only).</summary>
    public DbSet<MatchNotice> MatchNotices => Set<MatchNotice>();

    /// <summary>The single cursor row of the match-mail planner (FEAT-025).</summary>
    public DbSet<MatchNoticeCursor> MatchNoticeCursors => Set<MatchNoticeCursor>();

    /// <summary>The creation ledger the daily create cap counts (FEAT-028): ids and time only, pruned after 48 hours.</summary>
    public DbSet<ListingCreation> ListingCreations => Set<ListingCreation>();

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
        modelBuilder.ApplyConfiguration(new ListingCreationConfiguration());
        modelBuilder.ApplyConfiguration(new OutboxMessageConfiguration());
        modelBuilder.ApplyConfiguration(new ListingReportConfiguration());
        modelBuilder.ApplyConfiguration(new ModerationActionConfiguration());
        modelBuilder.ApplyConfiguration(new PhotoFolderErasureConfiguration());
        modelBuilder.ApplyConfiguration(new ContactRequestConfiguration());
        modelBuilder.ApplyConfiguration(new ContactRequestListingConfiguration());
        modelBuilder.ApplyConfiguration(new EmailOutboxConfiguration());
        modelBuilder.ApplyConfiguration(new ListingAiSignalConfiguration());
        modelBuilder.ApplyConfiguration(new MatchDismissalConfiguration());
        modelBuilder.ApplyConfiguration(new MatchConfirmationConfiguration());
        modelBuilder.ApplyConfiguration(new MatchSeenConfiguration());
        modelBuilder.ApplyConfiguration(new MatchNoticeConfiguration());
        modelBuilder.ApplyConfiguration(new MatchNoticeCursorConfiguration());
        modelBuilder.ApplyConfiguration(new ListingSearchRowConfiguration());
    }
}
