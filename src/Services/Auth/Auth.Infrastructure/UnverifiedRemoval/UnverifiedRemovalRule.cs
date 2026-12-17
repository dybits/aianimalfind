using Auth.Infrastructure.Identity;

namespace Auth.Infrastructure.UnverifiedRemoval;

/// <summary>
/// The one rule of the automatic removal of never-verified accounts (FEAT-040, ADR-0043), shared by the worker, the <c>me</c> answer and the
/// verification mail, so the page and the removal cannot disagree. Pure: no database, no clock, no setting.
/// <para>
/// A <b>candidate</b> is an account whose e-mail address is not confirmed, that has a password, has no external (Google) login, holds no role
/// except <c>User</c> and is not marked as kept. A candidate is <b>due</b> when its stored moment is not later than now. No stored moment is never due.
/// Every doubt makes the account a non-candidate: an unknown role, a login, a confirmed address.
/// </para>
/// </summary>
public static class UnverifiedRemovalRule
{
    /// <summary>Whether the account is under the rule at all.</summary>
    /// <param name="user">The account row.</param>
    /// <param name="externalLoginCount">How many external logins (Google) the account has.</param>
    /// <param name="roles">The role names of the account.</param>
    public static bool IsCandidate(AppUser user, int externalLoginCount, IEnumerable<string> roles)
    {
        ArgumentNullException.ThrowIfNull(user);

        return IsCandidate(user.EmailConfirmed, !string.IsNullOrEmpty(user.PasswordHash), externalLoginCount, roles, user.RemovalKept);
    }

    /// <summary>Whether the account is under the rule at all, from the plain facts (used by the worker's locked read).</summary>
    public static bool IsCandidate(bool emailConfirmed, bool hasPassword, int externalLoginCount, IEnumerable<string> roles, bool removalKept)
    {
        ArgumentNullException.ThrowIfNull(roles);

        return !emailConfirmed
            && hasPassword
            && externalLoginCount == 0
            && !removalKept
            && roles.All(role => string.Equals(role, RoleNames.User, StringComparison.Ordinal));
    }

    /// <summary>Whether a candidate may be removed now: it has a stored moment and the moment is not later than <paramref name="now"/>.</summary>
    public static bool IsDue(bool candidate, DateTimeOffset? moment, DateTimeOffset now) =>
        candidate && moment is { } due && due <= now;

    /// <summary>The moment of a new registration.</summary>
    public static DateTimeOffset DueAtFor(DateTimeOffset createdAt, TimeSpan period) => createdAt + period;
}
