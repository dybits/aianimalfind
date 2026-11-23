using AiAnalysis.Domain;
using AiAnalysis.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;

namespace AiAnalysis.Infrastructure.Persistence;

/// <summary>
/// EF Core context of the AI database (schema <c>ai</c>): listings with photos, cached steps, merged traits, embeddings, work leases and daily
/// usage. Keys that come from Main are client-assigned; the step key is an EF Core sequential GUID (ADR-0003). The vector column is the native
/// SQL Server <c>vector(1536)</c> type.
/// </summary>
public sealed class AiDbContext(DbContextOptions<AiDbContext> options) : DbContext(options)
{
    /// <summary>The SQL schema that owns every table of the AI database.</summary>
    public const string Schema = "ai";

    public DbSet<AiListing> Listings => Set<AiListing>();

    public DbSet<AiPhoto> Photos => Set<AiPhoto>();

    public DbSet<PhotoStep> PhotoSteps => Set<PhotoStep>();

    public DbSet<ListingTraits> ListingTraits => Set<ListingTraits>();

    public DbSet<ListingTraitColour> ListingTraitColours => Set<ListingTraitColour>();

    public DbSet<ListingEmbedding> ListingEmbeddings => Set<ListingEmbedding>();

    public DbSet<ListingContext> ListingContexts => Set<ListingContext>();

    public DbSet<ListingWork> ListingWork => Set<ListingWork>();

    public DbSet<DailyUsage> DailyUsage => Set<DailyUsage>();

    public DbSet<AuthorCall> AuthorCalls => Set<AuthorCall>();

    public DbSet<MatchCandidate> MatchCandidates => Set<MatchCandidate>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        base.OnModelCreating(modelBuilder);

        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfiguration(new AiListingConfiguration());
        modelBuilder.ApplyConfiguration(new AiPhotoConfiguration());
        modelBuilder.ApplyConfiguration(new PhotoStepConfiguration());
        modelBuilder.ApplyConfiguration(new ListingTraitsConfiguration());
        modelBuilder.ApplyConfiguration(new ListingTraitColourConfiguration());
        modelBuilder.ApplyConfiguration(new ListingEmbeddingConfiguration());
        modelBuilder.ApplyConfiguration(new ListingContextConfiguration());
        modelBuilder.ApplyConfiguration(new ListingWorkConfiguration());
        modelBuilder.ApplyConfiguration(new DailyUsageConfiguration());
        modelBuilder.ApplyConfiguration(new AuthorCallConfiguration());
        modelBuilder.ApplyConfiguration(new MatchCandidateConfiguration());
    }
}
