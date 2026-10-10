using Auth.Infrastructure.Audit;
using Auth.Infrastructure.Identity;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.Roles;

/// <summary>
/// The rule of <see cref="IBootstrapAdminRule"/>. The cheap checks come first and need no database: with no bootstrap email
/// configured, or for any other account, no lock is taken and nothing is read. Only the configured owner on a Google sign-in whose
/// email is authoritative reaches the lock, and then only while no Admin exists.
/// </summary>
public sealed class BootstrapAdminRule(IOptions<BootstrapAdminOptions> options, IRoleMembershipRepository roles) : IBootstrapAdminRule
{
    public async Task<BootstrapOutcome> EvaluateAsync(Guid userId, string? storedEmail, string googleEmail, bool emailAuthoritative, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(googleEmail);

        var bootstrap = options.Value.NormalizedEmail;
        if (bootstrap is null
            || !emailAuthoritative
            || !string.Equals(googleEmail, bootstrap, StringComparison.Ordinal)
            || !string.Equals(EmailNormalizer.Normalize(storedEmail), bootstrap, StringComparison.Ordinal))
        {
            return BootstrapOutcome.NotApplicable;
        }

        // Cheap pre-check without the lock: the Admin count can never fall from above zero to zero (the last-Admin rule holds under the
        // same lock), so once an Admin exists the owner's later sign-ins need neither the lock nor its deadlock risk.
        if (await roles.CountUsersInRoleAsync(RoleNames.Admin, cancellationToken) > 0)
        {
            return BootstrapOutcome.Ignored(BootstrapIgnoredReason.AdminExists);
        }

        if (!await roles.AcquireRoleLockAsync(cancellationToken))
        {
            return BootstrapOutcome.Ignored(BootstrapIgnoredReason.LockTimeout);
        }

        // Again under the lock: another sign-in or grant may have created the first Admin since the pre-check.
        if (await roles.CountUsersInRoleAsync(RoleNames.Admin, cancellationToken) > 0)
        {
            return BootstrapOutcome.Ignored(BootstrapIgnoredReason.AdminExists);
        }

        await roles.AddToRoleAsync(userId, RoleNames.Admin, cancellationToken);
        return BootstrapOutcome.Applied;
    }
}
