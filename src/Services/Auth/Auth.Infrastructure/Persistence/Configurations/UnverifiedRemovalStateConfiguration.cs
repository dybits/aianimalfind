using Auth.Infrastructure.UnverifiedRemoval;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Auth.Infrastructure.Persistence.Configurations;

/// <summary>
/// <c>auth.UnverifiedRemovalState</c> (FEAT-040, ADR-0043): one row, enforced by a check constraint, inserted by the migration. It holds the time
/// of the last claimed run and the earliest time of the next. No foreign key, no user id, no index (one row, read once a day).
/// </summary>
internal sealed class UnverifiedRemovalStateConfiguration : IEntityTypeConfiguration<UnverifiedRemovalState>
{
    public const string TableName = "UnverifiedRemovalState";
    public const string SingletonCheckName = "CK_UnverifiedRemovalState_Singleton";

    public void Configure(EntityTypeBuilder<UnverifiedRemovalState> builder)
    {
        builder.ToTable(TableName, table => table.HasCheckConstraint(SingletonCheckName, "[Id] = 1"));

        builder.HasKey(state => state.Id);
        builder.Property(state => state.Id).ValueGeneratedNever();
        builder.Property(state => state.LastRunAt);
        builder.Property(state => state.NextRunAt);

        builder.HasData(new UnverifiedRemovalState { Id = UnverifiedRemovalState.SingletonId });
    }
}
