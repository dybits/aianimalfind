using System.Security.Cryptography;
using Auth.Infrastructure.EmailVerification;

namespace Auth.UnitTests.TestSupport;

/// <summary>The verification token table over the in-memory user store (no locks: tests are single threaded where it matters).</summary>
internal sealed class InMemoryEmailVerificationStore(InMemoryUserStore users) : IEmailVerificationStore
{
    private readonly List<Row> _rows = [];

    public IReadOnlyList<(Guid Id, Guid UserId, DateTimeOffset IssuedAt, DateTimeOffset ExpiresAt, DateTimeOffset? ConsumedAt, DateTimeOffset? SupersededAt)> Rows =>
        [.. _rows.Select(row => (row.Id, row.UserId, row.IssuedAt, row.ExpiresAt, row.ConsumedAt, row.SupersededAt))];

    public Task<VerificationAccount?> LockAccountAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = users.Users.FirstOrDefault(candidate => candidate.Id == userId);
        return Task.FromResult(user is null ? null : new VerificationAccount(user.Email, user.EmailConfirmed));
    }

    public Task<VerificationHistory> GetHistoryAsync(Guid userId, DateTimeOffset windowStart, DateTimeOffset dayStart, CancellationToken cancellationToken)
    {
        var mine = _rows.Where(row => row.UserId == userId).ToList();
        var inWindow = mine.Where(row => row.IssuedAt > windowStart).OrderBy(row => row.IssuedAt).ToList();
        var inDay = mine.Where(row => row.IssuedAt > dayStart).OrderBy(row => row.IssuedAt).ToList();
        return Task.FromResult(new VerificationHistory(
            mine.Count == 0 ? null : mine.Max(row => row.IssuedAt),
            inWindow.Count,
            inWindow.Count == 0 ? null : inWindow[0].IssuedAt,
            inDay.Count,
            inDay.Count == 0 ? null : inDay[0].IssuedAt));
    }

    public Task<Guid> IssueAsync(Guid userId, byte[] tokenHash, DateTimeOffset now, DateTimeOffset expiresAt, DateTimeOffset trimBefore, CancellationToken cancellationToken)
    {
        _rows.RemoveAll(row => row.UserId == userId && row.IssuedAt < trimBefore);
        foreach (var open in _rows.Where(row => row.UserId == userId && row.ConsumedAt is null && row.SupersededAt is null))
        {
            open.SupersededAt = now;
        }

        var added = new Row { Id = Guid.NewGuid(), UserId = userId, Hash = tokenHash, IssuedAt = now, ExpiresAt = expiresAt };
        _rows.Add(added);
        return Task.FromResult(added.Id);
    }

    public Task<VerificationLink?> FindLinkAsync(byte[] tokenHash, CancellationToken cancellationToken)
    {
        var row = _rows.FirstOrDefault(candidate => CryptographicOperations.FixedTimeEquals(candidate.Hash, tokenHash));
        return Task.FromResult(row is null ? null : new VerificationLink(row.Id, row.UserId, row.ExpiresAt, row.ConsumedAt, row.SupersededAt));
    }

    public Task<bool> ConsumeAsync(Guid linkId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var row = _rows.FirstOrDefault(candidate => candidate.Id == linkId && candidate.ConsumedAt is null && candidate.SupersededAt is null);
        if (row is null)
        {
            return Task.FromResult(false);
        }

        row.ConsumedAt = now;
        return Task.FromResult(true);
    }

    private sealed class Row
    {
        public Guid Id { get; init; }

        public Guid UserId { get; init; }

        public byte[] Hash { get; init; } = [];

        public DateTimeOffset IssuedAt { get; init; }

        public DateTimeOffset ExpiresAt { get; init; }

        public DateTimeOffset? ConsumedAt { get; set; }

        public DateTimeOffset? SupersededAt { get; set; }
    }
}
