namespace Auth.Infrastructure.Accounts;

/// <summary>Resolves a validated Google identity to an account: create, sign in, or link (ADR-0009, D2, DQ1).</summary>
public interface IGoogleAccountService
{
    /// <summary>
    /// Finds, creates or links the account in one database transaction, retried once when a concurrent request wins the
    /// unique index or changes the row. Lockout is never checked: it is a password-guessing control only.
    /// </summary>
    /// <param name="subject">The stable Google account id (<c>sub</c>) of a validated token.</param>
    /// <param name="email">The email of the token, already normalised.</param>
    /// <param name="emailAuthoritative">Whether Google is the authority for this email (Gmail or a matching Workspace domain).</param>
    /// <param name="cancellationToken">Cancels the database calls.</param>
    Task<GoogleAccountResolution> ResolveAsync(string subject, string email, bool emailAuthoritative, CancellationToken cancellationToken);
}
