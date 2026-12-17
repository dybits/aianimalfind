namespace Auth.Infrastructure.EmailVerification;

/// <summary>The account facts the issue decision needs (and the stored removal moment of FEAT-040, which a mail only tells and never changes). The address is personal data: never log it.</summary>
internal sealed record VerificationAccount(string? Email, bool EmailConfirmed, DateTimeOffset? RemovalDueAt = null);

/// <summary>What the user's token rows say about recent issues (cooldown, hourly cap).</summary>
/// <param name="LastIssuedAt">The newest <c>IssuedAt</c> of any row, or <see langword="null"/>.</param>
/// <param name="CountInWindow">How many rows were issued inside the rolling hour.</param>
/// <param name="OldestInWindow">The oldest <c>IssuedAt</c> inside the rolling hour, or <see langword="null"/>.</param>
/// <param name="CountInDay">How many rows were issued inside the rolling 24 hours (the hour included).</param>
/// <param name="OldestInDay">The oldest <c>IssuedAt</c> inside the rolling 24 hours, or <see langword="null"/>.</param>
internal sealed record VerificationHistory(
    DateTimeOffset? LastIssuedAt, int CountInWindow, DateTimeOffset? OldestInWindow, int CountInDay = 0, DateTimeOffset? OldestInDay = null);

/// <summary>A stored link as the confirm decision sees it (no hash).</summary>
internal sealed record VerificationLink(Guid Id, Guid UserId, DateTimeOffset ExpiresAt, DateTimeOffset? ConsumedAt, DateTimeOffset? SupersededAt);

/// <summary>
/// The persistence port of e-mail verification (FEAT-013, ADR-0025). Every method is meant to run inside the transaction of
/// <c>ITransactionRunner</c>; the two <c>Lock</c>/<c>Find</c> methods take an update lock so concurrent issues and confirms of one account or link
/// are serialised. Nothing here returns or accepts a plain token.
/// </summary>
internal interface IEmailVerificationStore
{
    /// <summary>Takes an update lock on the user row and returns its address and confirmation state; <see langword="null"/> for an unknown or deleted user.</summary>
    Task<VerificationAccount?> LockAccountAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Reads the issue history of one user: the newest issue, the issues after <paramref name="windowStart"/> (hour) and after <paramref name="dayStart"/> (24 hours).</summary>
    Task<VerificationHistory> GetHistoryAsync(Guid userId, DateTimeOffset windowStart, DateTimeOffset dayStart, CancellationToken cancellationToken);

    /// <summary>
    /// In one go: deletes the user's rows issued before <paramref name="trimBefore"/>, supersedes the open rows, inserts the new one and returns its id
    /// (the message id of the mail).
    /// </summary>
    Task<Guid> IssueAsync(Guid userId, byte[] tokenHash, DateTimeOffset now, DateTimeOffset expiresAt, DateTimeOffset trimBefore, CancellationToken cancellationToken);

    /// <summary>Finds the link by the hash of its token with an update lock; <see langword="null"/> when unknown.</summary>
    Task<VerificationLink?> FindLinkAsync(byte[] tokenHash, CancellationToken cancellationToken);

    /// <summary>Marks the link as used; <see langword="false"/> when it was used or superseded meanwhile.</summary>
    Task<bool> ConsumeAsync(Guid linkId, DateTimeOffset now, CancellationToken cancellationToken);
}
