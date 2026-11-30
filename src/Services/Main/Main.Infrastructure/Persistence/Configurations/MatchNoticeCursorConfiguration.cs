using Main.Domain.MatchNotices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Main.Infrastructure.Persistence.Configurations;

/// <summary>The single-row <c>main.MatchNoticeCursor</c> table (FEAT-025): the results watermark and the baseline time. No seed row: the planner inserts it.</summary>
internal sealed class MatchNoticeCursorConfiguration : IEntityTypeConfiguration<MatchNoticeCursor>
{
    public void Configure(EntityTypeBuilder<MatchNoticeCursor> builder)
    {
        builder.ToTable("MatchNoticeCursor", table => table.HasCheckConstraint("CK_MatchNoticeCursor_Single", "[Id] = 1"));

        builder.HasKey(cursor => cursor.Id);
        builder.Property(cursor => cursor.Id).HasColumnType("tinyint").ValueGeneratedNever();
        builder.Property(cursor => cursor.ResultsWatermark);
        builder.Property(cursor => cursor.BaselineAt);
    }
}
