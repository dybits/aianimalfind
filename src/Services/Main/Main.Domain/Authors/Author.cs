namespace Main.Domain.Authors;

/// <summary>
/// The snapshot of an Auth account that Main needs: the user id (token <c>sub</c>) and the account email (token <c>email</c> claim),
/// refreshed on every write by that user (ADR-0012). Main never reads Auth's database. The email is personal data: never logged.
/// <para>
/// After the user deleted the account (FEAT-010) the row stays as a tombstone: <see cref="Email"/> is <see langword="null"/> and
/// <see cref="ErasedAt"/> is set. It holds only the id and times (pseudonymous), keeps the report keys valid and makes every later
/// write with a still-valid access token fail.
/// </para>
/// </summary>
public sealed class Author
{
    /// <summary>The longest email Auth accepts.</summary>
    public const int MaxEmailLength = 254;

    // For EF Core.
    private Author()
    {
    }

    private Author(Guid userId, string email, DateTimeOffset now)
    {
        UserId = userId;
        Email = Validated(email);
        FirstSeenAt = now;
        UpdatedAt = now;
    }

    public Guid UserId { get; private set; }

    /// <summary>The account email; <see langword="null"/> exactly when the account was erased.</summary>
    public string? Email { get; private set; }

    /// <summary>When the account was erased; <see langword="null"/> for a live account.</summary>
    public DateTimeOffset? ErasedAt { get; private set; }

    public bool IsErased => ErasedAt is not null;

    public DateTimeOffset FirstSeenAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static Author Create(Guid userId, string email, DateTimeOffset now)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("The user id must not be empty.", nameof(userId));
        }

        return new Author(userId, email, now);
    }

    /// <summary>The tombstone of an account that was erased before Main ever saw it (no email, ever).</summary>
    public static Author CreateErased(Guid userId, DateTimeOffset now)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("The user id must not be empty.", nameof(userId));
        }

        return new Author
        {
            UserId = userId,
            Email = null,
            ErasedAt = now,
            FirstSeenAt = now,
            UpdatedAt = now,
        };
    }

    /// <summary>Turns the author into a tombstone: drops the email. A no-op when it already is one (the erasure is idempotent).</summary>
    public void Erase(DateTimeOffset now)
    {
        if (IsErased)
        {
            return;
        }

        Email = null;
        ErasedAt = now;
        UpdatedAt = now;
    }

    /// <summary>Takes over the email of the latest token.</summary>
    /// <exception cref="AccountErasedException">The account was erased: an old access token must not write anything.</exception>
    public void Refresh(string email, DateTimeOffset now)
    {
        if (IsErased)
        {
            throw new AccountErasedException();
        }

        Email = Validated(email);
        UpdatedAt = now;
    }

    private static string Validated(string email)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);

        var trimmed = email.Trim();
        return trimmed.Length <= MaxEmailLength
            ? trimmed
            : throw new ArgumentException("The email is longer than an account email can be.", nameof(email));
    }
}
