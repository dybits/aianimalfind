using System.Security.Claims;
using Auth.Api.Features.AccountDeletion;
using Auth.Api.Hosting;
using Auth.Infrastructure.EmailVerification;

namespace Auth.Api.Features.EmailVerification;

/// <summary>
/// <c>POST /api/auth/me/email-verification</c>: sends a new verification link to the caller. The account is the <c>sub</c> of the access token and
/// nothing else (there is no id parameter). Cooldown, hourly cap, the shared send budget and the mail provider are decided by the service.
/// </summary>
internal sealed partial class ResendEmailVerificationHandler(IEmailVerificationService service, TimeProvider time, ILogger<ResendEmailVerificationHandler> logger)
{
    public async Task<IResult> HandleAsync(ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        cancellationToken.ThrowIfCancellationRequested();

        if (!AccountDeletionSupport.TryGetCaller(principal, out var userId))
        {
            return AccountDeletionSupport.Challenge();
        }

        EmailVerificationIssueResult result;
        try
        {
            result = await service.IssueAsync(userId, EmailVerificationOrigin.Resend, cancellationToken);
        }
#pragma warning disable CA1031 // Only database failures are mapped (filter); everything else keeps the generic 500.
        catch (Exception exception) when (AccountDeletionSupport.IsDatabaseFailure(exception))
#pragma warning restore CA1031
        {
            LogDatabaseUnavailable(logger, exception.GetType().Name);
            return Problems.DatabaseUnavailable();
        }

        return result.Status switch
        {
            EmailVerificationIssueStatus.Sent => TypedResults.Accepted((string?)null, new ResendEmailVerificationResponse("Sent")),
            EmailVerificationIssueStatus.AlreadyVerified => TypedResults.Ok(new ResendEmailVerificationResponse("AlreadyVerified")),
            EmailVerificationIssueStatus.Cooldown => Problems.VerificationResendCooldown(WaitFor(result), result.RetryAt),
            EmailVerificationIssueStatus.HourlyLimit or EmailVerificationIssueStatus.DailyLimit =>
                Problems.VerificationResendHourlyLimit(WaitFor(result), result.RetryAt),
            EmailVerificationIssueStatus.UserNotFound => AccountDeletionSupport.Challenge(),
            _ => Problems.VerificationEmailUnavailable(),
        };
    }

    /// <summary>The whole seconds until the retry time, at least one.</summary>
    private TimeSpan WaitFor(EmailVerificationIssueResult result)
    {
        var wait = (result.RetryAt ?? time.GetUtcNow()) - time.GetUtcNow();
        return wait < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : wait;
    }

    [LoggerMessage(EventId = 3814, Level = LogLevel.Warning, Message = "A verification link could not be requested because the database was unavailable. ExceptionType={ExceptionType}")]
    private static partial void LogDatabaseUnavailable(ILogger logger, string exceptionType);
}
