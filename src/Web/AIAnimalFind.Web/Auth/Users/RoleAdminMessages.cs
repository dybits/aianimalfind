namespace AIAnimalFind.Web.Auth.Users;

/// <summary>The call a failure belongs to; some statuses mean different things for a list and a change.</summary>
internal enum RoleAdminOperation
{
    List,
    Grant,
    Revoke,
}

/// <summary>What a message is for: the result of a change, a hint, or a refusal.</summary>
internal enum AdminMessageKind
{
    Success,
    Info,
    Error,
}

/// <summary>A message for the page: its kind, the fixed text and whether the list must be read again.</summary>
internal sealed record AdminMessage(AdminMessageKind Kind, string Text, bool ReloadList);

/// <summary>
/// The single place that turns a failure of the Auth role API into plain English (BR-7). The input holds no Auth text, so none can be
/// rendered. 401 and 403 are not mapped: the navigation helper owns them (sign-in / access denied) and the mapper returns
/// <see langword="null"/> so a page cannot show them.
/// </summary>
internal static class RoleAdminMessages
{
    /// <summary>The longest wait written out; a longer <c>Retry-After</c> is shown as this.</summary>
    internal static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(120);

    /// <summary>The message for a failure, or <see langword="null"/> for 401 and 403.</summary>
    public static AdminMessage? Map(UsersFailure failure, RoleAdminOperation operation)
    {
        ArgumentNullException.ThrowIfNull(failure);

        if (failure.IsUnavailable)
        {
            return Unavailable();
        }

        var change = operation != RoleAdminOperation.List;
        return failure.StatusCode switch
        {
            StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden => null,
            StatusCodes.Status400BadRequest => Error(change ? UiText.UsersRequestInvalid : UiText.UsersCheckSearch, reload: false),
            StatusCodes.Status404NotFound when change => Error(UiText.UsersNoLongerExists, reload: true),
            StatusCodes.Status409Conflict => Conflict(failure.Code),
            StatusCodes.Status429TooManyRequests => TooManyRequests(failure.RetryAfter),
            _ => Unavailable(),
        };
    }

    /// <summary>The success text of a grant ("Moderator granted to (email). ..."); "the user" when the email is not known.</summary>
    public static AdminMessage GrantSucceeded(string? email, string role) =>
        new(AdminMessageKind.Success, UiText.UsersGranted(email, role), ReloadList: false);

    /// <summary>The success text of a revoke; the same text whether the role was removed now or was already gone.</summary>
    public static AdminMessage RevokeSucceeded(string? email, string role) =>
        new(AdminMessageKind.Success, UiText.UsersRevoked(email, role), ReloadList: false);

    private static AdminMessage Conflict(string? code) => code switch
    {
        UsersFailure.LastAdminCode => Error(UiText.UsersLastAdmin, reload: true),
        UsersFailure.RoleNotEligibleCode => Error(UiText.UsersNotEligible, reload: true),
        UsersFailure.RoleChangeInProgressCode => Error(UiText.UsersChangeInProgress, reload: true),
        _ => Unavailable(),
    };

    private static AdminMessage TooManyRequests(TimeSpan? wait)
    {
        if (wait is not { } seconds)
        {
            return Error(UiText.UsersTooManyRequests, reload: false);
        }

        var capped = seconds > MaxWait ? MaxWait : seconds;
        return Error(UiText.UsersTooManyRequestsWait(RetryAfter.Describe(capped)), reload: false);
    }

    private static AdminMessage Unavailable() => Error(UiText.UsersUnavailable, reload: false);

    private static AdminMessage Error(string text, bool reload) => new(AdminMessageKind.Error, text, reload);
}
