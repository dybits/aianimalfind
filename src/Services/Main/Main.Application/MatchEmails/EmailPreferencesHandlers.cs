using Main.Application.Abstractions;
using Main.Application.Observability;
using Main.Application.Results;
using Main.Domain.Authors;
using Microsoft.Extensions.Logging;

namespace Main.Application.MatchEmails;

/// <summary>The e-mail choices of the caller: the AI-match mails are a choice, the chip-match mails are not (they are a service notice while a listing is active).</summary>
/// <param name="AiMatchEmails">True while the caller wants the AI-match e-mails (the default).</param>
/// <param name="ChipMatchEmailsAlwaysOn">Always true: chip-match e-mails cannot be switched off while a listing is active.</param>
public sealed record EmailPreferences(bool AiMatchEmails, bool ChipMatchEmailsAlwaysOn = true);

/// <summary><c>GET /api/my/email-preferences</c>: the caller's e-mail choices. Never creates a row; no row means the defaults.</summary>
public sealed class GetEmailPreferencesHandler(IAuthorDirectory authors, TimeProvider time, ILogger<GetEmailPreferencesHandler> logger, IMatchMailSignal? signal = null)
{
    public async Task<OperationResult<EmailPreferences>> HandleAsync(Guid userId, bool emailVerified, CancellationToken cancellationToken)
    {
        try
        {
            var state = await authors.GetPreferencesAsync(userId, cancellationToken);
            if (state.Erased)
            {
                MainLog.ErasedAccountWriteRefused(logger, userId, "email-preferences");
                return OperationResult<EmailPreferences>.Unauthorized(ResultCodes.AccountDeleted);
            }

            if (state.Exists)
            {
                // The snapshot of the verified claim follows every authenticated call of the author (only a differing value writes).
                if (await authors.SyncEmailVerifiedAsync(userId, emailVerified, time.GetUtcNow(), cancellationToken))
                {
                    // The address just became verified: held match e-mails of this person can go now.
                    signal?.Notify();
                }
            }

            return OperationResult<EmailPreferences>.Ok(new EmailPreferences(state.AiMatchEmails));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.DataAccessFailed(logger, exception.GetType().Name);
            return OperationResult<EmailPreferences>.Unavailable(ResultCodes.DatabaseUnavailable);
        }
    }
}

/// <summary>The body of <c>PUT /api/my/email-preferences</c>.</summary>
/// <param name="UserId">The token <c>sub</c>.</param>
/// <param name="Email">The token <c>email</c> claim (the author snapshot). Personal data: never logged.</param>
/// <param name="EmailVerified">The token <c>email_verified</c> claim.</param>
/// <param name="AiMatchEmails">The new choice.</param>
public sealed record SetEmailPreferencesCommand(Guid UserId, string Email, bool EmailVerified, bool AiMatchEmails)
{
    public override string ToString() => "[redacted]";
}

/// <summary><c>PUT /api/my/email-preferences</c>: switches the AI-match e-mails on or off for the caller only. Idempotent: the same value answers 200 and writes nothing new.</summary>
public sealed class SetEmailPreferencesHandler(
    IAuthorDirectory authors,
    IUnitOfWork unitOfWork,
    TimeProvider time,
    ILogger<SetEmailPreferencesHandler> logger)
{
    public async Task<OperationResult<EmailPreferences>> HandleAsync(SetEmailPreferencesCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var now = time.GetUtcNow();
        OperationResult<EmailPreferences>? denied = null;

        try
        {
            await unitOfWork.RunAsync(
                async token =>
                {
                    denied = null;

                    // The per-user lock serialises the first write of one user (the author insert cannot race another request).
                    if (!await unitOfWork.AcquireUserQuotaLockAsync(command.UserId, token))
                    {
                        denied = OperationResult<EmailPreferences>.Conflict(ResultCodes.TryAgain);
                        return false;
                    }

                    await authors.SetAiMatchEmailsAsync(command.UserId, command.Email, command.EmailVerified, command.AiMatchEmails, now, token);
                    await unitOfWork.SaveChangesAsync(token);
                    return true;
                },
                cancellationToken);
        }
        catch (AccountErasedException)
        {
            MainLog.ErasedAccountWriteRefused(logger, command.UserId, "email-preferences");
            return OperationResult<EmailPreferences>.Unauthorized(ResultCodes.AccountDeleted);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            MainLog.DataAccessFailed(logger, exception.GetType().Name);
            return OperationResult<EmailPreferences>.Unavailable(ResultCodes.DatabaseUnavailable);
        }

        if (denied is not null)
        {
            return denied;
        }

        MainLog.AiMatchEmailsChanged(logger, command.UserId, command.AiMatchEmails);
        return OperationResult<EmailPreferences>.Ok(new EmailPreferences(command.AiMatchEmails));
    }
}
