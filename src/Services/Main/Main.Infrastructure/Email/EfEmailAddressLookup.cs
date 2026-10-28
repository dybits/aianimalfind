using Main.Application.Email;
using Main.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Main.Infrastructure.Email;

/// <summary>
/// Reads the current address of a user from <c>main.Authors</c> at send time (FEAT-011, ADR-0023). An erased account is a tombstone
/// without an address, so it yields <see langword="null"/> and is never mailed. The address is never logged.
/// </summary>
internal sealed class EfEmailAddressLookup(MainDbContext db) : IEmailAddressLookup
{
    public Task<string?> FindAddressAsync(Guid userId, CancellationToken cancellationToken) =>
        Address(userId).FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> AreAllLiveAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(userIds);

        var ids = userIds.Distinct().ToArray();
        return ids.Length > 0 && await LiveCount(ids).CountAsync(cancellationToken) == ids.Length;
    }

    /// <summary>The live accounts (with an address) among the given users.</summary>
    internal IQueryable<Guid> LiveCount(Guid[] userIds) =>
        db.Authors
            .AsNoTracking()
            .Where(author => userIds.Contains(author.UserId) && author.ErasedAt == null && author.Email != null)
            .Select(author => author.UserId);

    /// <summary>The address of a live author; no row for an unknown or erased one.</summary>
    internal IQueryable<string?> Address(Guid userId) =>
        db.Authors
            .AsNoTracking()
            .Where(author => author.UserId == userId && author.ErasedAt == null && author.Email != null)
            .Select(author => author.Email);
}
