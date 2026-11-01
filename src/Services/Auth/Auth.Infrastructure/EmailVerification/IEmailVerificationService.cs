namespace Auth.Infrastructure.EmailVerification;

/// <summary>What <see cref="IEmailVerificationService.IssueAsync"/> did.</summary>
public enum EmailVerificationIssueStatus
{
    /// <summary>A link was issued and the provider accepted the mail.</summary>
    Sent = 0,

    /// <summary>A link was issued but the mail was not (confirmed to be) sent: provider failure, throttling or timeout. The row is kept (the provider may have accepted it).</summary>
    NotSent = 1,

    /// <summary>The account is already verified: nothing was issued.</summary>
    AlreadyVerified = 2,

    /// <summary>The last link is younger than the cooldown; see <see cref="EmailVerificationIssueResult.RetryAt"/>. Nothing was issued.</summary>
    Cooldown = 3,

    /// <summary>The account already got the maximum number of links this hour; see <see cref="EmailVerificationIssueResult.RetryAt"/>. Nothing was issued.</summary>
    HourlyLimit = 4,

    /// <summary>The shared send budget is used up: nothing was written and no counter was consumed.</summary>
    BudgetExhausted = 5,

    /// <summary>The account does not exist (deleted meanwhile).</summary>
    UserNotFound = 6,

    /// <summary>The account already got the maximum number of links in 24 hours; see <see cref="EmailVerificationIssueResult.RetryAt"/>. Nothing was issued.</summary>
    DailyLimit = 7,
}

/// <summary>The outcome of an issue attempt. <see cref="RetryAt"/> is set for <see cref="EmailVerificationIssueStatus.Cooldown"/> and <see cref="EmailVerificationIssueStatus.HourlyLimit"/>.</summary>
public sealed record EmailVerificationIssueResult(EmailVerificationIssueStatus Status, DateTimeOffset? RetryAt = null);

/// <summary>
/// Issues and confirms e-mail verification links (FEAT-013, ADR-0025). The plain token exists only inside <see cref="IssueAsync"/> (and the
/// mail it sends); it is never stored, returned or logged.
/// </summary>
public interface IEmailVerificationService
{
    /// <summary>
    /// Issues a new link for <paramref name="userId"/> and sends it to the account's address, applying the cooldown, the hourly cap, the shared send
    /// budget and the send timeout. Mail problems never throw (they become <see cref="EmailVerificationIssueStatus.NotSent"/>); database errors and the caller's own cancellation do.
    /// </summary>
    Task<EmailVerificationIssueResult> IssueAsync(Guid userId, EmailVerificationOrigin origin, CancellationToken cancellationToken);

    /// <summary>
    /// Decides what opening the link <paramref name="token"/> does, in this order: malformed or unknown token (<see cref="EmailVerificationConfirmResult.Invalid"/>,
    /// the same answer for both), account already verified, link used or replaced, link expired, otherwise the link is consumed and the address confirmed. The
    /// security stamp is never touched and no session is revoked.
    /// </summary>
    Task<EmailVerificationConfirmResult> ConfirmAsync(string? token, CancellationToken cancellationToken);
}
