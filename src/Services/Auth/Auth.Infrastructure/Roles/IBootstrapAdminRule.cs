namespace Auth.Infrastructure.Roles;

/// <summary>The first-Admin bootstrap rule (D1). It runs inside the Google account resolution transaction, never on a password sign-in.</summary>
public interface IBootstrapAdminRule
{
    /// <summary>
    /// Grants Admin to the account when, and only when, all of these hold: a bootstrap email is configured; Google reported exactly that
    /// email (after normalisation) and vouches for it (<paramref name="emailAuthoritative"/>); the account's own stored email is that
    /// email too; the role lock is obtained; and no Admin exists. Anything else changes nothing. Must run inside a transaction.
    /// </summary>
    /// <param name="userId">The account the Google sign-in resolved to (created, linked or returning).</param>
    /// <param name="storedEmail">The email stored on that account.</param>
    /// <param name="googleEmail">The normalised email of the validated Google token.</param>
    /// <param name="emailAuthoritative">Whether Google is the authority for that email (DQ1).</param>
    /// <param name="cancellationToken">Cancels the database calls.</param>
    Task<BootstrapOutcome> EvaluateAsync(Guid userId, string? storedEmail, string googleEmail, bool emailAuthoritative, CancellationToken cancellationToken);
}
