namespace Main.Domain.Authors;

/// <summary>
/// The snapshot of an Auth account that Main needs: the user id (token <c>sub</c>) and the account email (token <c>email</c> claim),
/// refreshed on every write by that user (ADR-0012). Main never reads Auth's database. The email is personal data: never logged.
/// </summary>
public sealed class Author
{
    /// <summary>The longest email Auth accepts.</summary>
    public const int MaxEmailLength = 254;

    // For EF Core.
    private Author()
    {
        Email = string.Empty;
    }

    private Author(Guid userId, string email, DateTimeOffset now)
    {
        UserId = userId;
        Email = Validated(email);
        FirstSeenAt = now;
        UpdatedAt = now;
    }

    public Guid UserId { get; private set; }

    public string Email { get; private set; }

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

    /// <summary>Takes over the email of the latest token.</summary>
    public void Refresh(string email, DateTimeOffset now)
    {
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
