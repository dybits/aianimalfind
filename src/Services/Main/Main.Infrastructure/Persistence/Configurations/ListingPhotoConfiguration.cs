using Main.Domain.Listings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Main.Infrastructure.Persistence.Configurations;

/// <summary>The <c>main.ListingPhotos</c> table: metadata only. The bytes live in the private blob container.</summary>
internal sealed class ListingPhotoConfiguration : IEntityTypeConfiguration<ListingPhoto>
{
    internal const string ListingPositionIndex = "IX_ListingPhotos_ListingId_Position";

    public void Configure(EntityTypeBuilder<ListingPhoto> builder)
    {
        builder.ToTable(
            "ListingPhotos",
            table => table.HasCheckConstraint("CK_ListingPhotos_Position", "[Position] BETWEEN 0 AND 4"));

        builder.HasKey(photo => photo.Id);
        builder.Property(photo => photo.Id).ValueGeneratedNever();

        builder.Property(photo => photo.Position).HasConversion<byte>().HasColumnType("tinyint");
        builder.Property(photo => photo.Width);
        builder.Property(photo => photo.Height);
        builder.Property(photo => photo.FullBytes);
        builder.Property(photo => photo.ThumbBytes);
        builder.Property(photo => photo.CreatedAt);

        builder.HasIndex(photo => new { photo.ListingId, photo.Position }, ListingPositionIndex).IsUnique();
    }
}
