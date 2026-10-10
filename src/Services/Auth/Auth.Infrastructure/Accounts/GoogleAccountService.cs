using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.Roles;
using Auth.Infrastructure.Tokens;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Auth.Infrastructure.Accounts;

/// <summary>
/// The account rules of a Google sign-in (ADR-0009, D2, DQ1), all inside one transaction per attempt:
/// <list type="number">
/// <item>the Google account id is already linked: <b>returning</b>, the stored email is never changed silently;</item>
/// <item>no account has the email: <b>create</b> it (role <c>User</c>, no password, email confirmed) and link the Google account;</item>
/// <item>an account with the email has another Google identity: <b>subject conflict</b>, nothing changes;</item>
/// <item>a password account has the email and Google is not the authority for it: <b>link not allowed</b>, nothing changes;</item>
/// <item>otherwise <b>link</b>: add the login, remove the password (it was never proven to be the owner's), reset the lockout,
/// change the security stamp and revoke every refresh session. Roles are never touched.</item>
/// </list>
/// Every sign-in also records whether Google is the authority for the stored address (<see cref="AppUser.GoogleEmailAuthoritative"/>):
/// set on create and link, and refreshed on a returning sign-in that reports the stored address. Only such accounts can later be
/// granted Moderator or Admin (D3, SEC-F3-02).
/// A unique-index violation or a concurrency failure means a concurrent request won: the attempt is rolled back and run once
/// more (it then finds the account of the winner); a second conflict is reported as <see cref="GoogleAccountOutcome.Conflict"/>,
/// never as a server error. The caller issues the tokens afterwards from a fresh read of the account.
/// </summary>
public sealed class GoogleAccountService(
    UserManager<AppUser> users,
    IRefreshSessionRepository sessions,
    ITransactionRunner transactions,
    IUniqueConstraintDetector uniqueConstraints,
    IBootstrapAdminRule bootstrap,
    TimeProvider timeProvider) : IGoogleAccountService
{
    /// <summary>The login provider name stored in <c>UserLogins</c>.</summary>
    public const string LoginProvider = "Google";

    private const int MaxAttempts = 2;

    private static readonly HashSet<string> _conflictCodes =
    [
        nameof(IdentityErrorDescriber.ConcurrencyFailure),
        nameof(IdentityErrorDescriber.LoginAlreadyAssociated),
        nameof(IdentityErrorDescriber.DuplicateEmail),
        nameof(IdentityErrorDescriber.DuplicateUserName),
    ];

    public async Task<GoogleAccountResolution> ResolveAsync(string subject, string email, bool emailAuthoritative, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(subject);
        ArgumentException.ThrowIfNullOrEmpty(email);

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            Attempt? outcome = null;
            try
            {
                await transactions.RunAsync(
                    async operationToken =>
                    {
                        outcome = await ResolveOnceAsync(subject, email, emailAuthoritative, operationToken);
                        return outcome.Commit;
                    },
                    cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                // The login gate (or another request) changed the row between the read and the write: lost a race.
                continue;
            }
            catch (DbUpdateException exception) when (uniqueConstraints.IsUniqueViolation(exception))
            {
                // Two first sign-ins for the same email or Google account id: the unique index decided, the other won.
                continue;
            }

            if (outcome is { Resolution: { } resolution })
            {
                return resolution;
            }
        }

        return GoogleAccountResolution.Conflict();
    }

    /// <summary>One attempt. <see cref="Attempt.Resolution"/> is <see langword="null"/> when a conflict means "run again".</summary>
    private async Task<Attempt> ResolveOnceAsync(string subject, string email, bool emailAuthoritative, CancellationToken cancellationToken)
    {
        // 1. The Google account id is the identity. Lockout is deliberately not looked at.
        var linked = await users.FindByLoginAsync(LoginProvider, subject);
        if (linked is not null)
        {
            var emailMatches = string.Equals(EmailNormalizer.Normalize(linked.Email), email, StringComparison.Ordinal);

            // The record of authority follows the latest evidence about the stored address (D3, SEC-F3-02). When Google reports
            // another address the stored one is neither confirmed nor refuted, so the record stays as it is.
            if (emailMatches && linked.GoogleEmailAuthoritative != emailAuthoritative)
            {
                linked.GoogleEmailAuthoritative = emailAuthoritative;
                var recorded = await users.UpdateAsync(linked);
                if (!recorded.Succeeded)
                {
                    return Fail(recorded);
                }
            }

            return await FinishAsync(GoogleAccountResolution.Returning(linked.Id, emailMatches), linked, email, emailAuthoritative, cancellationToken);
        }

        var existing = await users.FindByEmailAsync(email);
        if (existing is null)
        {
            return await CreateAsync(subject, email, emailAuthoritative, cancellationToken);
        }

        // 2. The email has an account. If it already has a Google identity, it is another one (this subject was not found).
        if ((await users.GetLoginsAsync(existing)).Any(login => login.LoginProvider == LoginProvider))
        {
            return Attempt.Refused(GoogleAccountResolution.SubjectConflict(existing.Id));
        }

        // 3. A password account that Google may not vouch for stays as it is (DQ1). The account is also linked only when its stored
        //    email is exactly the Google email after normalisation: the database finds it through a case- and accent-folding
        //    collation, which can match addresses that are not the same address.
        if (!emailAuthoritative || !string.Equals(EmailNormalizer.Normalize(existing.Email), email, StringComparison.Ordinal))
        {
            return Attempt.Refused(GoogleAccountResolution.LinkNotAllowed(existing.Id));
        }

        return await LinkAsync(existing, subject, email, emailAuthoritative, cancellationToken);
    }

    private async Task<Attempt> CreateAsync(string subject, string email, bool emailAuthoritative, CancellationToken cancellationToken)
    {
        var user = new AppUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            GoogleEmailAuthoritative = emailAuthoritative,
            CreatedAt = timeProvider.GetUtcNow(),
        };

        // No password: the account is reachable only through Google until a later feature offers "set password".
        var created = await users.CreateAsync(user);
        if (!created.Succeeded)
        {
            return Fail(created, invalidEmail: created.Errors.Any(error => error.Code is nameof(IdentityErrorDescriber.InvalidEmail) or nameof(IdentityErrorDescriber.InvalidUserName)));
        }

        var role = await users.AddToRoleAsync(user, RoleNames.User);
        if (!role.Succeeded)
        {
            throw new InvalidOperationException("The User role could not be assigned to a new Google account.");
        }

        var login = await users.AddLoginAsync(user, new UserLoginInfo(LoginProvider, subject, LoginProvider));
        return login.Succeeded
            ? await FinishAsync(GoogleAccountResolution.New(user.Id), user, email, emailAuthoritative, cancellationToken)
            : Fail(login);
    }

    private async Task<Attempt> LinkAsync(AppUser user, string subject, string email, bool emailAuthoritative, CancellationToken cancellationToken)
    {
        var login = await users.AddLoginAsync(user, new UserLoginInfo(LoginProvider, subject, LoginProvider));
        if (!login.Succeeded)
        {
            return Fail(login);
        }

        // The password was set before anyone proved the email, so it is not trusted any more (D2).
        var passwordRemoved = false;
        if (user.PasswordHash is not null)
        {
            var removed = await users.RemovePasswordAsync(user);
            if (!removed.Succeeded)
            {
                return Fail(removed);
            }

            passwordRemoved = true;
        }

        // Google proved the email; a password lockout says nothing about the owner of a Google account.
        user.EmailConfirmed = true;
        user.GoogleEmailAuthoritative = emailAuthoritative; // always true here: the link guard above refuses a non-authoritative address (DQ1)
        user.AccessFailedCount = 0;
        user.LockoutEnd = null;
        var updated = await users.UpdateAsync(user);
        if (!updated.Succeeded)
        {
            return Fail(updated);
        }

        // Defence in depth: RemovePasswordAsync above already rotates the stamp for an account that had a password. This explicit
        // rotation keeps the guarantee (sessions bound to the old stamp can never be rotated) for an account without a password
        // and if the password removal is ever changed. It costs one extra update inside the same transaction.
        var stamp = await users.UpdateSecurityStampAsync(user);
        if (!stamp.Succeeded)
        {
            return Fail(stamp);
        }

        var revoked = await sessions.RevokeAllActiveSessionsAsync(user.Id, RevocationReason.GoogleLinked, timeProvider.GetUtcNow(), cancellationToken);
        return await FinishAsync(GoogleAccountResolution.Linked(user.Id, passwordRemoved, revoked), user, email, emailAuthoritative, cancellationToken);
    }

    /// <summary>
    /// The last step of every outcome that signs in: the first-Admin bootstrap rule, inside the same transaction (D1). It is never
    /// reached by a refusal and never by a password sign-in. A rule that does not apply costs no database call.
    /// </summary>
    private async Task<Attempt> FinishAsync(GoogleAccountResolution resolution, AppUser user, string email, bool emailAuthoritative, CancellationToken cancellationToken)
    {
        var decision = await bootstrap.EvaluateAsync(user.Id, user.Email, email, emailAuthoritative, cancellationToken);
        return Attempt.Done(resolution.WithBootstrap(decision));
    }

    /// <summary>
    /// An Identity failure that means "someone else got there first" runs the attempt again; an email Identity will not accept
    /// is reported; anything else is a bug and rolls back with an exception.
    /// </summary>
    private static Attempt Fail(IdentityResult result, bool invalidEmail = false)
    {
        if (result.Errors.Any(error => _conflictCodes.Contains(error.Code)))
        {
            return Attempt.Retry();
        }

        if (invalidEmail)
        {
            return Attempt.Refused(GoogleAccountResolution.InvalidEmail());
        }

        throw new InvalidOperationException(
            "Identity refused a Google account operation: " + string.Join(',', result.Errors.Select(error => error.Code)));
    }

    /// <param name="Resolution">The decision, or <see langword="null"/> for "a concurrent request won, run again".</param>
    /// <param name="Commit">Whether the transaction is committed (the account changed) or rolled back (nothing changed, or a retry).</param>
    private sealed record Attempt(GoogleAccountResolution? Resolution, bool Commit)
    {
        public static Attempt Done(GoogleAccountResolution resolution) => new(resolution, true);

        public static Attempt Refused(GoogleAccountResolution resolution) => new(resolution, false);

        public static Attempt Retry() => new(null, false);
    }
}
