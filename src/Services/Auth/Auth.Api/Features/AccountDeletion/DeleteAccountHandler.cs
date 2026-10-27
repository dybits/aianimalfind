using System.Security.Claims;
using Auth.Api.Hosting;
using Auth.Infrastructure.Audit;
using Auth.Infrastructure.Erasure;

namespace Auth.Api.Features.AccountDeletion;

/// <summary>
/// <c>POST /api/auth/me/deletion</c>: deletes the caller's own account after re-authentication (FEAT-010). The account is the
/// <c>sub</c> of the validated token and nothing else. The outcome of <see cref="IAccountDeletionService"/> is mapped to a status and
/// audited after the fact (user id and reason only; never the password, the typed word or an email).
/// </summary>
internal sealed partial class DeleteAccountHandler(IAccountDeletionService service, AuthAudit audit, ILogger<DeleteAccountHandler> logger)
{
    public async Task<IResult> HandleAsync(ClaimsPrincipal principal, DeleteAccountRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        if (!AccountDeletionSupport.TryGetCaller(principal, out var userId))
        {
            return AccountDeletionSupport.Challenge();
        }

        AccountDeletionOutcome outcome;
        try
        {
            outcome = await service.DeleteAsync(userId, request.Password, request.ConfirmationWord, cancellationToken);
        }
#pragma warning disable CA1031 // Only database failures are mapped (filter); everything else keeps the generic 500.
        catch (Exception exception) when (AccountDeletionSupport.IsDatabaseFailure(exception))
#pragma warning restore CA1031
        {
            LogDatabaseUnavailable(logger, exception.GetType().Name);
            return Problems.DatabaseUnavailable();
        }

        return Map(userId, outcome);
    }

    private IResult Map(Guid userId, AccountDeletionOutcome outcome)
    {
        switch (outcome)
        {
            case AccountDeletionOutcome.Deleted deleted:
                audit.AccountDeleted(userId, deleted.Method, deleted.WasAdmin, deleted.DataErasure);
                return TypedResults.Ok(new DeleteAccountResponse(deleted.DeletedAt, deleted.DataErasure.ToString()));

            case AccountDeletionOutcome.AlreadyDeleted:
                return Problems.AccountDeleted();

            case AccountDeletionOutcome.LastAdmin:
                audit.AccountDeletionRefused(userId, DeletionRefusalReason.LastAdmin);
                return Problems.AccountLastAdmin();

            case AccountDeletionOutcome.ReauthenticationFailed failed:
                audit.AccountDeletionRefused(userId, DeletionRefusalReason.ReauthenticationFailed);
                return failed.Field == ReauthenticationMethod.Password
                    ? Problems.ReauthenticationFailed("password", Problems.PasswordIncorrectMessage)
                    : Problems.ReauthenticationFailed("confirmationWord", Problems.ConfirmationWordMessage);

            case AccountDeletionOutcome.Locked locked:
                audit.AccountDeletionRefused(userId, DeletionRefusalReason.Locked);
                return Problems.ReauthenticationLocked(locked.RetryAfter);

            case AccountDeletionOutcome.LockTimeout:
                audit.AccountDeletionRefused(userId, DeletionRefusalReason.LockTimeout);
                return Problems.RoleChangeInProgress();

            default:
                return AccountDeletionSupport.Challenge();
        }
    }

    [LoggerMessage(EventId = 3605, Level = LogLevel.Warning, Message = "The account deletion could not run because the database was unavailable. ExceptionType={ExceptionType}")]
    private static partial void LogDatabaseUnavailable(ILogger logger, string exceptionType);
}
