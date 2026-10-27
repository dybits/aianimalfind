namespace AIAnimalFind.Web.Auth.Account;

/// <summary>What a message is for on the deletion page.</summary>
internal enum AccountMessageKind
{
    /// <summary>Belongs to the password or confirmation field (and is repeated in the error summary).</summary>
    FieldError,

    /// <summary>The deletion is blocked by the last-Admin rule; the page shows the explanation and no form.</summary>
    Blocked,

    /// <summary>A problem that is not about the field: try again, too many attempts, invalid request.</summary>
    Error,
}

/// <summary>A message for the page: its kind and the fixed text.</summary>
internal sealed record AccountDeletionMessage(AccountMessageKind Kind, string Text);

/// <summary>
/// The single place that turns a failure of the account API into plain English. The input holds no Auth text, so none can be rendered.
/// 401 (the session is over) and 410 (the account is deleted already) are not mapped: the page owns those flows and the mapper returns
/// <see langword="null"/> so they can never show as an error text.
/// </summary>
internal static class AccountDeletionMessages
{
    /// <summary>The message for a failure, or <see langword="null"/> for 401 and 410.</summary>
    /// <param name="failure">The failure of an account-API call.</param>
    /// <param name="usesConfirmationWord"><see langword="true"/> when the account types DELETE (no password), so a 400 belongs to that field.</param>
    public static AccountDeletionMessage? Map(AccountFailure failure, bool usesConfirmationWord)
    {
        ArgumentNullException.ThrowIfNull(failure);

        if (failure.IsUnavailable)
        {
            return Error(UiText.AccountDeleteTryAgain);
        }

        return failure.StatusCode switch
        {
            StatusCodes.Status401Unauthorized or StatusCodes.Status410Gone => null,
            StatusCodes.Status400BadRequest => BadRequest(failure.Code, usesConfirmationWord),
            StatusCodes.Status409Conflict => Conflict(failure.Code),
            StatusCodes.Status413PayloadTooLarge or StatusCodes.Status415UnsupportedMediaType => Error(UiText.AccountDeleteRequestInvalid),
            StatusCodes.Status429TooManyRequests => TooManyAttempts(failure.RetryAfter),
            _ => Error(UiText.AccountDeleteTryAgain),
        };
    }

    private static AccountDeletionMessage BadRequest(string? code, bool usesConfirmationWord) =>
        code == AccountFailure.ReauthenticationFailedCode
            ? new AccountDeletionMessage(AccountMessageKind.FieldError, usesConfirmationWord ? UiText.AccountDeleteWordWrong : UiText.AccountDeletePasswordWrong)
            : Error(UiText.AccountDeleteRequestInvalid);

    private static AccountDeletionMessage Conflict(string? code) => code switch
    {
        // The explanation of the story (US-3). The page replaces the form with it, so the password is never asked for.
        AccountFailure.LastAdminCode => new AccountDeletionMessage(AccountMessageKind.Blocked, UiText.AccountDeleteLastAdmin),

        // Another role change or deletion held the lock: nothing changed, trying again is safe (a lost answer gets 410).
        _ => Error(UiText.AccountDeleteTryAgain),
    };

    private static AccountDeletionMessage TooManyAttempts(TimeSpan? wait) =>
        Error(UiText.AccountDeleteTooManyAttemptsWait(wait is { } span ? RetryAfter.Describe(span) : null));

    private static AccountDeletionMessage Error(string text) => new(AccountMessageKind.Error, text);
}
