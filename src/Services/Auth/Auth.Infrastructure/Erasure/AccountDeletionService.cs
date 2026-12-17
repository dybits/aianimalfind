using System.Globalization;
using System.Runtime.CompilerServices;
using Auth.Infrastructure.Audit;
using Auth.Infrastructure.DeletionConfirmations;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.Roles;
using Auth.Infrastructure.UnverifiedRemoval;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using AuthLockoutOptions = Auth.Infrastructure.Identity.LockoutOptions;

namespace Auth.Infrastructure.Erasure;

/// <summary>
/// The account deletion of FEAT-010 (design section 2, ADR-0021). The order is the contract:
/// <list type="number">
/// <item>load the user by id: missing means <see cref="AccountDeletionOutcome.AlreadyDeleted"/> (an erasure row exists) or <see cref="AccountDeletionOutcome.Unauthorized"/>;</item>
/// <item>pre-check without the lock: the last Admin is refused before anything is consumed;</item>
/// <item>re-authentication: the password through the login attempt gate (reserve before the hash, clear on success) or the typed word <c>DELETE</c>;</item>
/// <item>one transaction under the role lock: re-read the user, re-check the last Admin, add the pending record, copy the confirmed address for the confirmation e-mail (FEAT-012, only when enabled), delete the user (the database cascades);</item>
/// <item>after the commit only: one inline call to Main, which never fails the request; on failure the retrier is woken.</item>
/// </list>
/// The commit of step 4 is the point of no return: no refresh is possible any more because the user row is gone.
/// </summary>
public sealed partial class AccountDeletionService(
    UserManager<AppUser> userManager,
    ILoginAttemptGate attempts,
    IUserEntryDetacher entries,
    IRoleMembershipRepository roles,
    IAccountErasureStore store,
    ITransactionRunner transactions,
    IMainErasureDelivery delivery,
    IErasureDeliverySignal signal,
    IOptions<AuthLockoutOptions> lockout,
    IOptions<DeletionConfirmationOptions> confirmation,
    AuthAudit audit,
    TimeProvider timeProvider,
    ILogger<AccountDeletionService> logger,
    IOptions<UnverifiedRemovalOptions>? removal = null) : IAccountDeletionService, IUnverifiedAccountEraser
{
    /// <summary>The word a Google-only account types to confirm.</summary>
    public const string ConfirmationWord = "DELETE";

    public async Task<DeletionInfoOutcome> GetInfoAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString("D", CultureInfo.InvariantCulture));
        if (user is null)
        {
            return await store.ExistsAsync(userId, cancellationToken)
                ? new DeletionInfoOutcome.AlreadyDeleted()
                : new DeletionInfoOutcome.Unauthorized();
        }

        entries.Detach(user);
        var method = MethodOf(user);
        var blocked = await IsLastAdminAsync(userId, cancellationToken);
        return new DeletionInfoOutcome.Info(method, blocked);
    }

    public async Task<AccountDeletionOutcome> DeleteAsync(Guid userId, string? password, string? confirmationWord, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString("D", CultureInfo.InvariantCulture));
        if (user is null)
        {
            return await store.ExistsAsync(userId, cancellationToken)
                ? new AccountDeletionOutcome.AlreadyDeleted()
                : new AccountDeletionOutcome.Unauthorized();
        }

        var method = MethodOf(user);
        var wasAdmin = await HoldsAdminAsync(userId, cancellationToken);

        // Step 2: refused before the password or the word is consumed.
        if (wasAdmin && await roles.CountUsersInRoleAsync(RoleNames.Admin, cancellationToken) <= 1)
        {
            return new AccountDeletionOutcome.LastAdmin();
        }

        // Step 3: re-authentication.
        var refusal = await ReauthenticateAsync(user, method, password, confirmationWord, cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        // Nothing the password check may have changed on the entity must be saved by the transaction below.
        entries.Detach(user);

        // Step 4: the point of no return.
        var now = timeProvider.GetUtcNow();
        AccountDeletionOutcome? failure = null;
        var captured = new StrongBox<bool?>();
        await transactions.RunAsync(
            async operationToken =>
            {
                captured.Value = null;
                failure = await DeleteInTransactionAsync(userId, now, captured, operationToken);
                return failure is null;
            },
            cancellationToken);

        if (failure is not null)
        {
            return failure;
        }

        ReportCapture(userId, captured.Value);

        // Step 5: after the commit. A lost answer is safe: the retry finds the erasure row and gets AlreadyDeleted.
        var state = await DeliverAsync(userId);
        return new AccountDeletionOutcome.Deleted(now, state, method, wasAdmin);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// FEAT-040, ADR-0043. The order is the contract (02-architecture 2.3): the role lock; the user row read again <b>with an update lock</b> and the
    /// removal rule evaluated with the current time and the mode of today; the pending record with <c>Origin = Unverified</c>; <b>no</b>
    /// confirmation row, whatever <c>DeletionConfirmation:Enabled</c> says (no mail goes to an address nobody proved); the delete whose statement
    /// repeats the protections, and exactly one row or a rollback. After the commit the same delivery as "Delete my account". Anything that is not a
    /// clear yes keeps the account; the missing option object means switched off.
    /// </remarks>
    public async Task<UnverifiedErasureOutcome> EraseAsync(Guid userId, CancellationToken cancellationToken)
    {
        var outcome = UnverifiedErasureOutcome.Changed;
        await transactions.RunAsync(
            async operationToken =>
            {
                // A repeated attempt (deadlock victim, transient fault) starts from nothing and reads the new state with a fresh clock.
                outcome = UnverifiedErasureOutcome.Changed;
                var now = timeProvider.GetUtcNow();

                if (removal?.Value.Mode != UnverifiedRemovalMode.Remove)
                {
                    return false;
                }

                if (!await roles.AcquireRoleLockAsync(operationToken))
                {
                    outcome = UnverifiedErasureOutcome.Busy;
                    return false;
                }

                var row = await store.LoadForRemovalAsync(userId, operationToken);
                if (row is null)
                {
                    outcome = UnverifiedErasureOutcome.AlreadyGone;
                    return false;
                }

                var candidate = UnverifiedRemovalRule.IsCandidate(row.EmailConfirmed, row.HasPassword, row.ExternalLogins, row.Roles, row.RemovalKept);
                if (!UnverifiedRemovalRule.IsDue(candidate, row.RemovalDueAt, now))
                {
                    return false;
                }

                if (!await store.TryAddPendingForRemovalAsync(userId, now, operationToken))
                {
                    outcome = UnverifiedErasureOutcome.AlreadyGone;
                    return false;
                }

                if (await store.DeleteUnverifiedUserAsync(userId, now, operationToken) != 1)
                {
                    // Not exactly one row: the statement refused it (a protection changed) or the row vanished. The pending record is rolled back with it.
                    return false;
                }

                outcome = UnverifiedErasureOutcome.Erased;
                return true;
            },
            cancellationToken);

        if (outcome != UnverifiedErasureOutcome.Erased)
        {
            return outcome;
        }

        // After the commit only: the same inline call and signal as "Delete my account"; a failure leaves the row for the retrier.
        await DeliverAsync(userId);
        return UnverifiedErasureOutcome.Erased;
    }

    private async Task<AccountDeletionOutcome?> ReauthenticateAsync(
        AppUser user,
        ReauthenticationMethod method,
        string? password,
        string? confirmationWord,
        CancellationToken cancellationToken)
    {
        if (method == ReauthenticationMethod.ConfirmationWord)
        {
            // A password sent for a Google-only account never reveals anything: it is the same failure as a wrong word.
            var word = confirmationWord?.Trim();
            return password is null && string.Equals(word, ConfirmationWord, StringComparison.Ordinal)
                ? null
                : new AccountDeletionOutcome.ReauthenticationFailed(ReauthenticationMethod.ConfirmationWord);
        }

        if (string.IsNullOrEmpty(password) || confirmationWord is not null)
        {
            return new AccountDeletionOutcome.ReauthenticationFailed(ReauthenticationMethod.Password);
        }

        var now = timeProvider.GetUtcNow();
        if (await userManager.IsLockedOutAsync(user))
        {
            return Locked(user, now);
        }

        // Spend one attempt before the hash is verified: parallel guesses cannot exceed the budget.
        var reservation = await attempts.TryReserveAsync(user.Id, now, cancellationToken);
        if (!reservation.Granted)
        {
            return Locked(user, now);
        }

        if (!await userManager.CheckPasswordAsync(user, password))
        {
            return new AccountDeletionOutcome.ReauthenticationFailed(ReauthenticationMethod.Password);
        }

        return await attempts.TryClearAsync(reservation, timeProvider.GetUtcNow(), cancellationToken)
            ? null
            : Locked(user, now);
    }

    private AccountDeletionOutcome.Locked Locked(AppUser user, DateTimeOffset now)
    {
        var remaining = user.LockoutEnd is { } end && end > now ? end - now : lockout.Value.Duration;
        return new AccountDeletionOutcome.Locked(remaining < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : remaining);
    }

    private async Task<AccountDeletionOutcome?> DeleteInTransactionAsync(Guid userId, DateTimeOffset now, StrongBox<bool?> captured, CancellationToken cancellationToken)
    {
        if (!await roles.AcquireRoleLockAsync(cancellationToken))
        {
            return new AccountDeletionOutcome.LockTimeout();
        }

        if (await roles.FindMemberAsync(userId, cancellationToken) is null)
        {
            return new AccountDeletionOutcome.AlreadyDeleted();
        }

        // Under the lock no role change can interleave: this count is final for the transaction.
        if (await HoldsAdminAsync(userId, cancellationToken) && await roles.CountUsersInRoleAsync(RoleNames.Admin, cancellationToken) <= 1)
        {
            return new AccountDeletionOutcome.LastAdmin();
        }

        if (!await store.TryAddPendingAsync(userId, now, cancellationToken))
        {
            return new AccountDeletionOutcome.AlreadyDeleted();
        }

        // The address is copied before the user row is deleted and in the same transaction: both happen or neither does.
        if (confirmation.Value.Enabled)
        {
            captured.Value = await store.TryAddConfirmationAsync(userId, now, cancellationToken);
        }

        await store.DeleteUserAsync(userId, cancellationToken);
        return null;
    }

    /// <summary>After the commit: counts a stored address, or notes at Debug that none was possible. Never says why, and never carries the address.</summary>
    private void ReportCapture(Guid userId, bool? captured)
    {
        switch (captured)
        {
            case true:
                audit.DeletionConfirmationCaptured();
                break;

            case false:
                DeletionConfirmationLog.CaptureSkipped(logger, userId);
                break;
        }
    }

    /// <summary>One inline attempt. Any delivery problem is "pending"; only the caller's own cancellation is not swallowed.</summary>
#pragma warning disable CA1031 // By design: nothing the delivery throws may fail a deletion that is already committed.
    private async Task<DataErasureState> DeliverAsync(Guid userId)
    {
        try
        {
            // The account is gone: the call must not be cancelled by the client going away (the answer may be lost, the data must not).
            if (await delivery.TryDeliverAsync(userId, CancellationToken.None))
            {
                return DataErasureState.Completed;
            }
        }
        catch (Exception ex)
        {
            // Treated like a failed delivery: the row stays pending and the retrier repeats it.
            LogInlineDeliveryFailed(logger, ex.GetType().Name);
        }

        signal.Notify();
        return DataErasureState.Pending;
    }
#pragma warning restore CA1031

    private async Task<bool> HoldsAdminAsync(Guid userId, CancellationToken cancellationToken) =>
        (await roles.GetRolesAsync(userId, cancellationToken)).Contains(RoleNames.Admin, StringComparer.Ordinal);

    private async Task<bool> IsLastAdminAsync(Guid userId, CancellationToken cancellationToken) =>
        await HoldsAdminAsync(userId, cancellationToken) && await roles.CountUsersInRoleAsync(RoleNames.Admin, cancellationToken) <= 1;

    [LoggerMessage(EventId = 3606, Level = LogLevel.Warning, Message = "The inline erasure call to Main threw; the retrier delivers it. ExceptionType={ExceptionType}")]
    private static partial void LogInlineDeliveryFailed(ILogger logger, string exceptionType);

    private static ReauthenticationMethod MethodOf(AppUser user) =>
        user.PasswordHash is null ? ReauthenticationMethod.ConfirmationWord : ReauthenticationMethod.Password;
}
