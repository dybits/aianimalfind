using Main.Infrastructure.Erasure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Main.Infrastructure.Persistence.Configurations;

/// <summary>
/// The <c>main.PhotoFolderErasures</c> table (FEAT-010): photo folders still to delete after an account erasure. The key is the former
/// listing id and there is deliberately no foreign key - the listing row is already gone.
/// </summary>
internal sealed class PhotoFolderErasureConfiguration : IEntityTypeConfiguration<PhotoFolderErasure>
{
    internal const string NextAttemptIndex = "IX_PhotoFolderErasures_NextAttemptAt";

    public void Configure(EntityTypeBuilder<PhotoFolderErasure> builder)
    {
        builder.ToTable("PhotoFolderErasures");

        builder.HasKey(erasure => erasure.ListingId);
        builder.Property(erasure => erasure.ListingId).ValueGeneratedNever();

        builder.Property(erasure => erasure.RequestedAt);
        builder.Property(erasure => erasure.Attempts);
        builder.Property(erasure => erasure.NextAttemptAt);

        builder.HasIndex(erasure => erasure.NextAttemptAt, NextAttemptIndex);
    }
}
