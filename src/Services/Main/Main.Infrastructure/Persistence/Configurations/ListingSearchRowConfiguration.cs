using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Main.Infrastructure.Persistence.Configurations;

/// <summary>
/// Maps <see cref="ListingSearchRow"/> as a keyless type over a fixed SQL query (no table, no migration). The query names the public
/// columns only; EF Core wraps it as a sub-query that SQL Server flattens, so the filtered and spatial indexes are still usable.
/// </summary>
internal sealed class ListingSearchRowConfiguration : IEntityTypeConfiguration<ListingSearchRow>
{
    /// <summary>The fixed SQL of the view: public columns only (no exact location, chip number, contact or author).</summary>
    internal const string Sql =
        "SELECT [Id], [Type], [Species], [Status], [IsDeleted], [Title], [AreaText], [PublicLocation], [OccurredOn], " +
        "[Description], [Breed], [Colour], [SightingOnly], [CreatedAt] FROM [main].[Listings]";

    public void Configure(EntityTypeBuilder<ListingSearchRow> builder)
    {
        builder.HasNoKey();
        builder.ToSqlQuery(Sql);

        // The keyless type keeps a conventional table mapping next to the SQL query; exclude it so no migration ever creates it.
        builder.ToTable("ListingSearch", MainDbContext.Schema, table => table.ExcludeFromMigrations());

        builder.Property(row => row.Type).HasConversion<byte>();
        builder.Property(row => row.Species).HasConversion<byte>();
        builder.Property(row => row.Status).HasConversion<byte>();
        builder.Property(row => row.OccurredOn).HasColumnType("date");
        builder.Property(row => row.PublicLocation).HasColumnType("geography");
    }
}
