namespace Main.Application.Abstractions;

/// <summary>Main's snapshot of the Auth accounts it needs: user id and email, taken from the access token on every write (ADR-0012).</summary>
public interface IAuthorDirectory
{
    /// <summary>Inserts the author or takes over the email of the latest token. Needs an open unit of work (it saves with it).</summary>
    Task UpsertAsync(Guid userId, string email, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>The e-mail choice of an author (FEAT-025); no row means the defaults. Never creates a row.</summary>
    Task<AuthorPreferences> GetPreferencesAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Inserts the author or takes over the e-mail and the verification state of the latest token, and sets the AI-match e-mail choice (idempotent: the same
    /// value changes nothing). Needs an open unit of work. Throws <see cref="Main.Domain.Authors.AccountErasedException"/> for an erased account.
    /// </summary>
    Task SetAiMatchEmailsAsync(Guid userId, string email, bool emailVerified, bool enabled, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Refreshes the verification snapshot of an existing, live author with one conditional update that touches no row when the value is the same. Never
    /// creates a row. Outside any unit of work. Returns <see langword="true"/> only when the snapshot changed from not verified to verified (held match e-mails may now go).
    /// </summary>
    Task<bool> SyncEmailVerifiedAsync(Guid userId, bool emailVerified, DateTimeOffset now, CancellationToken cancellationToken);
}

/// <summary>The e-mail choice of an author as stored. <paramref name="Exists"/> is false when Main has not seen the account (the defaults apply).</summary>
public sealed record AuthorPreferences(bool Exists, bool Erased, bool AiMatchEmails)
{
    /// <summary>The defaults of an account Main has not seen yet: AI-match e-mails on.</summary>
    public static AuthorPreferences Default { get; } = new(false, false, true);
}
