using AIAnimalFind.Email;
using Auth.Infrastructure.Audit;
using Auth.Infrastructure.DeletionConfirmations;
using Auth.Infrastructure.Email;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.UnverifiedRemoval;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Auth.Infrastructure.EmailVerification;

/// <summary>
/// The issue and resend rules of e-mail verification (FEAT-013, ADR-0025), in this order: lock the user, already verified, cooldown and hourly cap
/// (resend only), the shared send budget (nothing is written when it is used up), then one transaction that trims old rows, supersedes open ones and
/// inserts the new hash; the mail is sent after the commit with a timeout. Address, token, hash, link and sender exceptions are never logged.
/// </summary>
internal sealed class EmailVerificationService(
    IEmailVerificationStore store,
    ITransactionRunner transactions,
    IEmailVerificationTokenGenerator tokens,
    IEmailSender sender,
    EmailSendThrottle throttle,
    IAuthSendBudget sendBudget,
    IEmailSendLog sendLog,
    IDeletionConfirmationBacklog backlog,
    IOptions<EmailVerificationOptions> options,
    IOptions<EmailSenderOptions> emailOptions,
    UserManager<AppUser> users,
    IOptions<UnverifiedRemovalOptions> removal,
    TimeProvider time,
    AuthAudit audit,
    ILogger<EmailVerificationService> logger) : IEmailVerificationService
{
    /// <summary>The code recorded when the address cannot be put into a message (the provider is never asked).</summary>
    internal const string InvalidAddressCode = "InvalidAddress";

    /// <summary>The code recorded when the sender threw instead of returning a result (nothing of the exception is kept).</summary>
    internal const string SenderExceptionCode = "SenderException";

    private static readonly TimeSpan _hour = TimeSpan.FromHours(1);
    private static readonly TimeSpan _day = TimeSpan.FromHours(24);

    /// <summary>
    /// SEC-013-01: a resend never takes the last hourly send of the shared budget, so a registration mail (and, on top of the deletion reserve, the
    /// deletion mail) still gets through when one account keeps resending.
    /// </summary>
    internal const int ResendHourlyReserve = 1;

    /// <inheritdoc/>
    public async Task<EmailVerificationIssueResult> IssueAsync(Guid userId, EmailVerificationOrigin origin, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var now = time.GetUtcNow();

        EmailVerificationIssueResult? refused = null;
        string? address = null;
        DateTimeOffset? removalDueAt = null;
        string? token = null;
        Guid messageId = Guid.Empty;
        var budgetTaken = false;
        var reserveRefused = false;

        // SEC-013-04: nothing is sent before the persisted budget is back in memory (fail closed). Writes nothing; the resend exists.
        if (!await sendBudget.EnsureRestoredAsync(cancellationToken))
        {
            refused = new EmailVerificationIssueResult(EmailVerificationIssueStatus.BudgetExhausted);
            Report(userId, origin, refused, false);
            return refused;
        }

        await transactions.RunAsync(
            async ct =>
            {
                // A repeated attempt of the transaction (transient database error) starts from scratch, but the budget is taken only once.
                refused = null;
                reserveRefused = false;
                token = null;

                var account = await store.LockAccountAsync(userId, ct);
                if (account is null || account.Email is null)
                {
                    refused = new EmailVerificationIssueResult(EmailVerificationIssueStatus.UserNotFound);
                    return false;
                }

                if (account.EmailConfirmed)
                {
                    refused = new EmailVerificationIssueResult(EmailVerificationIssueStatus.AlreadyVerified);
                    return false;
                }

                if (origin == EmailVerificationOrigin.Resend)
                {
                    var history = await store.GetHistoryAsync(userId, now - _hour, now - _day, ct);
                    if (history.LastIssuedAt is { } last && last + settings.Cooldown > now)
                    {
                        refused = new EmailVerificationIssueResult(EmailVerificationIssueStatus.Cooldown, last + settings.Cooldown);
                        return false;
                    }

                    if (history.CountInWindow >= settings.MaxPerHour && history.OldestInWindow is { } oldest)
                    {
                        refused = new EmailVerificationIssueResult(EmailVerificationIssueStatus.HourlyLimit, oldest + _hour);
                        return false;
                    }

                    if (history.CountInDay >= settings.MaxPerDay && history.OldestInDay is { } oldestInDay)
                    {
                        refused = new EmailVerificationIssueResult(EmailVerificationIssueStatus.DailyLimit, oldestInDay + _day);
                        return false;
                    }
                }

                if (!budgetTaken)
                {
                    // One atomic check-and-record. A refused acquire writes nothing and consumes no counter. A resend keeps the last send of the
                    // hour (and the deletion reserve) back for registrations.
                    var reserve = (backlog.WaitingForBudget ? 1 : 0) + (origin == EmailVerificationOrigin.Resend ? ResendHourlyReserve : 0);
                    if (!throttle.TryAcquire(now, reserve))
                    {
                        refused = new EmailVerificationIssueResult(EmailVerificationIssueStatus.BudgetExhausted);

                        // Only the reserve kept it back when the budget would still have allowed a send without it.
                        reserveRefused = origin == EmailVerificationOrigin.Resend && throttle.Allowance(now) > 0;
                        return false;
                    }

                    budgetTaken = true;
                }

                // The durable copy of that send, in the same transaction as the token. A repeated attempt (the earlier one was rolled back)
                // writes it again; the budget above is taken only once.
                await sendLog.RecordAsync(now, ct);

                token = tokens.Generate();
                address = account.Email;
                removalDueAt = account.RemovalDueAt;
                messageId = await store.IssueAsync(
                    userId,
                    EmailVerificationTokenHasher.HashToken(token),
                    now,
                    now + settings.LinkLifetime,
                    now - settings.TokenRetention,
                    ct);
                return true;
            },
            cancellationToken);

        if (refused is not null)
        {
            Report(userId, origin, refused, reserveRefused);
            return refused;
        }

        var outcome = await SendAsync(userId, messageId, address!, token!, settings, removalDueAt, cancellationToken);
        audit.EmailVerificationIssued(userId, origin, outcome);

        return new EmailVerificationIssueResult(outcome == EmailVerificationIssueOutcome.Sent ? EmailVerificationIssueStatus.Sent : EmailVerificationIssueStatus.NotSent);
    }

    /// <inheritdoc/>
    public async Task<EmailVerificationConfirmResult> ConfirmAsync(string? token, CancellationToken cancellationToken)
    {
        if (!EmailVerificationTokenHasher.TryHash(token, out var hash))
        {
            audit.EmailVerificationRejected(EmailVerificationConfirmResult.Invalid, null);
            return EmailVerificationConfirmResult.Invalid;
        }

        var now = time.GetUtcNow();
        var result = EmailVerificationConfirmResult.Invalid;
        Guid? userId = null;

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await transactions.RunAsync(
                    async ct =>
                    {
                        result = EmailVerificationConfirmResult.Invalid;
                        userId = null;

                        var link = await store.FindLinkAsync(hash, ct);
                        if (link is null || await users.FindByIdAsync(link.UserId.ToString()) is not { } user)
                        {
                            return false;
                        }

                        userId = user.Id;
                        if (user.EmailConfirmed)
                        {
                            result = EmailVerificationConfirmResult.AlreadyVerified;
                            return false;
                        }

                        if (link.ConsumedAt is not null || link.SupersededAt is not null)
                        {
                            result = EmailVerificationConfirmResult.NoLongerValid;
                            return false;
                        }

                        if (link.ExpiresAt <= now)
                        {
                            result = EmailVerificationConfirmResult.Expired;
                            return false;
                        }

                        if (!await store.ConsumeAsync(link.Id, now, ct))
                        {
                            result = EmailVerificationConfirmResult.NoLongerValid;
                            return false;
                        }

                        // Monotonic state: only EmailConfirmed changes. The security stamp stays, so no refresh session is revoked (ADR-0025).
                        user.EmailConfirmed = true;
                        var update = await users.UpdateAsync(user);
                        if (!update.Succeeded)
                        {
                            throw update.Errors.Any(error => error.Code == nameof(IdentityErrorDescriber.ConcurrencyFailure))
                                ? new DbUpdateConcurrencyException()
                                : new InvalidOperationException("The user could not be updated.");
                        }

                        result = EmailVerificationConfirmResult.Verified;
                        return true;
                    },
                    cancellationToken);
                break;
            }
            catch (DbUpdateConcurrencyException) when (attempt == 1)
            {
                // A lost race (for example with the login gate touching the user row): one more attempt on fresh state.
                EmailVerificationLog.ConcurrencyRetry(logger);
            }
        }

        if (result == EmailVerificationConfirmResult.Verified)
        {
            audit.EmailVerified(userId!.Value);
        }
        else
        {
            audit.EmailVerificationRejected(result, userId);
        }

        return result;
    }

    private void Report(Guid userId, EmailVerificationOrigin origin, EmailVerificationIssueResult refused, bool reserveRefused)
    {
        switch (refused.Status)
        {
            case EmailVerificationIssueStatus.Cooldown:
                audit.EmailVerificationResendRefused(userId, EmailVerificationResendRefusal.Cooldown);
                break;
            case EmailVerificationIssueStatus.HourlyLimit:
                audit.EmailVerificationResendRefused(userId, EmailVerificationResendRefusal.HourlyLimit);
                break;
            case EmailVerificationIssueStatus.DailyLimit:
                audit.EmailVerificationResendRefused(userId, EmailVerificationResendRefusal.DailyCap);
                break;
            case EmailVerificationIssueStatus.BudgetExhausted:
                if (reserveRefused)
                {
                    audit.EmailVerificationResendRefused(userId, EmailVerificationResendRefusal.BudgetReserve);
                }

                audit.EmailVerificationIssued(userId, origin, EmailVerificationIssueOutcome.BudgetExhausted);
                EmailVerificationLog.BudgetExhausted(logger, userId, origin);
                break;
            default:
                break;
        }
    }

    private async Task<bool> IsCandidateAsync(Guid userId)
    {
        try
        {
            var user = await users.FindByIdAsync(userId.ToString("D"));
            if (user is null)
            {
                return false;
            }

            var roles = await users.GetRolesAsync(user);
            var logins = await users.GetLoginsAsync(user);
            return UnverifiedRemovalRule.IsCandidate(user, logins.Count, roles);
        }
#pragma warning disable CA1031 // By design: a failing lookup only means no removal line in the mail.
        catch (Exception)
#pragma warning restore CA1031
        {
            return false;
        }
    }

    /// <summary>Sends the mail after the commit. The caller's cancellation propagates; everything else becomes an outcome code.</summary>
    private async Task<EmailVerificationIssueOutcome> SendAsync(
        Guid userId, Guid messageId, string address, string token, EmailVerificationOptions settings, DateTimeOffset? removalDueAt, CancellationToken cancellationToken)
    {
        EmailMessage message;
        try
        {
            // FEAT-040: the stored moment only when the removal is not switched off. Sending a mail never changes the moment.
            // And only for an account under the same rule as `me` (no staff, kept, Google or confirmed account): any doubt means no line.
            var told = removal.Value.Mode == UnverifiedRemovalMode.Off || removalDueAt is null || !await IsCandidateAsync(userId) ? null : removalDueAt;
            message = EmailVerificationTemplate.Render(
                messageId, address, emailOptions.Value.WebBaseUrl ?? string.Empty, token, settings.LinkLifetime, told, told is null ? null : time.GetUtcNow());
        }
        catch (ArgumentException)
        {
            // The address cannot be a recipient or the web origin is missing: nothing a provider could accept. Nothing of the exception is logged.
            EmailVerificationLog.ProviderFailed(logger, userId, InvalidAddressCode);
            return EmailVerificationIssueOutcome.ProviderFailed;
        }

        using var timeout = new CancellationTokenSource(settings.SendTimeout, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);

        EmailSendResult result;
        try
        {
            result = await sender.SendAsync(message, linked.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            EmailVerificationLog.SendTimedOut(logger, userId);
            return EmailVerificationIssueOutcome.Timeout;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // By design: a sender must not break the registration or the resend; nothing of the exception is logged (it could hold the address).
        catch (Exception)
#pragma warning restore CA1031
        {
            EmailVerificationLog.ProviderFailed(logger, userId, SenderExceptionCode);
            return EmailVerificationIssueOutcome.ProviderFailed;
        }

        switch (result.Outcome)
        {
            case EmailSendOutcome.Sent:
                return EmailVerificationIssueOutcome.Sent;

            case EmailSendOutcome.Throttled:
                var wait = result.RetryAfter ?? TimeSpan.FromMinutes(1);
                throttle.PauseUntil(time.GetUtcNow() + wait);
                var waitSeconds = (long)Math.Ceiling(wait.TotalSeconds);
                EmailVerificationLog.ProviderThrottled(logger, userId, waitSeconds);
                return EmailVerificationIssueOutcome.ProviderThrottled;

            default:
                EmailVerificationLog.ProviderFailed(logger, userId, result.Code ?? "failed");
                return EmailVerificationIssueOutcome.ProviderFailed;
        }
    }
}
