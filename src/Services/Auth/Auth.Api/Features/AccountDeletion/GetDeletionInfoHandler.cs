using System.Security.Claims;
using Auth.Api.Hosting;
using Auth.Infrastructure.Erasure;

namespace Auth.Api.Features.AccountDeletion;

/// <summary>
/// <c>GET /api/auth/me/deletion</c>: tells the confirmation page which proof it must ask for and whether the last-Admin rule blocks
/// the deletion. Reads only; the account is the <c>sub</c> of the token (there is no id to change).
/// </summary>
internal sealed partial class GetDeletionInfoHandler(IAccountDeletionService service, ILogger<GetDeletionInfoHandler> logger)
{
    public const string LastAdminBlocked = "LastAdmin";

    public async Task<IResult> HandleAsync(ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);
        cancellationToken.ThrowIfCancellationRequested();

        if (!AccountDeletionSupport.TryGetCaller(principal, out var userId))
        {
            return AccountDeletionSupport.Challenge();
        }

        DeletionInfoOutcome outcome;
        try
        {
            outcome = await service.GetInfoAsync(userId, cancellationToken);
        }
#pragma warning disable CA1031 // Only database failures are mapped (filter); everything else keeps the generic 500.
        catch (Exception exception) when (AccountDeletionSupport.IsDatabaseFailure(exception))
#pragma warning restore CA1031
        {
            LogDatabaseUnavailable(logger, exception.GetType().Name);
            return Problems.DatabaseUnavailable();
        }

        return outcome switch
        {
            DeletionInfoOutcome.Info info => (IResult)TypedResults.Ok(new DeletionInfoResponse(
                info.Reauthentication.ToString(),
                info.LastAdminBlocked ? LastAdminBlocked : null)),
            DeletionInfoOutcome.AlreadyDeleted => Problems.AccountDeleted(),
            _ => AccountDeletionSupport.Challenge(),
        };
    }

    [LoggerMessage(EventId = 3604, Level = LogLevel.Warning, Message = "The account deletion info could not be read because the database was unavailable. ExceptionType={ExceptionType}")]
    private static partial void LogDatabaseUnavailable(ILogger logger, string exceptionType);
}
