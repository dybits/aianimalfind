using Auth.Api.Features.AccountDeletion;
using Auth.Api.Hosting;
using Auth.Infrastructure.EmailVerification;

namespace Auth.Api.Features.EmailVerification;

/// <summary>
/// <c>POST /api/auth/email-verification/confirm</c>: opens a verification link. Anonymous on purpose: the 256-bit single-use token in the body is
/// the credential, and people open the mail on another device. A malformed and an unknown token get the same <c>400</c>; the token is never logged.
/// </summary>
internal sealed partial class ConfirmEmailVerificationHandler(IEmailVerificationService service, ILogger<ConfirmEmailVerificationHandler> logger)
{
    public async Task<IResult> HandleAsync(ConfirmEmailVerificationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        EmailVerificationConfirmResult result;
        try
        {
            result = await service.ConfirmAsync(request.Token, cancellationToken);
        }
#pragma warning disable CA1031 // Only database failures are mapped (filter); everything else keeps the generic 500.
        catch (Exception exception) when (AccountDeletionSupport.IsDatabaseFailure(exception))
#pragma warning restore CA1031
        {
            LogDatabaseUnavailable(logger, exception.GetType().Name);
            return Problems.DatabaseUnavailable();
        }

        return result switch
        {
            EmailVerificationConfirmResult.Verified => TypedResults.Ok(new ConfirmEmailVerificationResponse("Verified")),
            EmailVerificationConfirmResult.AlreadyVerified => TypedResults.Ok(new ConfirmEmailVerificationResponse("AlreadyVerified")),
            EmailVerificationConfirmResult.Expired => Problems.VerificationLinkExpired(),
            EmailVerificationConfirmResult.NoLongerValid => Problems.VerificationLinkNoLongerValid(),
            _ => Problems.VerificationLinkInvalid(),
        };
    }

    [LoggerMessage(EventId = 3813, Level = LogLevel.Warning, Message = "An e-mail verification link could not be checked because the database was unavailable. ExceptionType={ExceptionType}")]
    private static partial void LogDatabaseUnavailable(ILogger logger, string exceptionType);
}
