namespace AIAnimalFind.Web.Auth;

/// <summary>What a refresh attempt came to (design section 6.2). Contains tokens: never log it.</summary>
internal abstract record SessionRefreshResult
{
    /// <summary>Cause of <see cref="Ended"/>: Auth answered 401 to the refresh (expired, revoked, reused, stamp changed).</summary>
    public const string EndedByRefresh = "refresh-401";

    /// <summary>Cause of <see cref="Ended"/>: the refresh worked but Auth answered 401 to <c>me</c>.</summary>
    public const string EndedByMe = "me-401";

    /// <summary>Cause of <see cref="Ended"/>: the refresh answered 200 but the body was unusable. Auth already consumed the token, so a retry would be a reuse.</summary>
    public const string EndedByUnreadableRefresh = "refresh-unreadable";

    /// <summary>Cause of <see cref="Ended"/>: Auth refused the refresh request itself (400, 413 or 415), which it never does for a good request; retrying cannot help.</summary>
    public const string EndedByRejectedRefresh = "refresh-rejected";

    /// <summary>Reason of <see cref="Deferred"/>: Auth did not answer, answered 5xx or 429.</summary>
    public const string DeferredUnavailable = "unavailable";

    /// <summary>Reason of <see cref="Deferred"/>: Auth answered something unexpected (not 401, 400, 413 or 415, not a success).</summary>
    public const string DeferredRejected = "rejected";

    /// <summary>Reason of <see cref="Deferred"/>: a recent attempt failed, so no new call is made yet.</summary>
    public const string DeferredBackoff = "backoff";

    private SessionRefreshResult()
    {
    }

    /// <summary>The refresh worked: a new token pair, and the account when <c>me</c> could be read (otherwise the old claims stay).</summary>
    /// <param name="Tokens">The new pair; the old refresh token is consumed and must never be kept.</param>
    /// <param name="Me">The current email and roles, or <see langword="null"/> when <c>me</c> failed for a reason other than 401.</param>
    internal sealed record Refreshed(AuthTokenPair Tokens, AuthMe? Me) : SessionRefreshResult;

    /// <summary>Auth proved that the session is over (401). The person has to sign in again.</summary>
    /// <param name="Cause">One of <see cref="EndedByRefresh"/>, <see cref="EndedByMe"/>, <see cref="EndedByUnreadableRefresh"/> and <see cref="EndedByRejectedRefresh"/>.</param>
    internal sealed record Ended(string Cause) : SessionRefreshResult;

    /// <summary>The refresh could not be done now; the session stays and a later request tries again.</summary>
    /// <param name="Reason">One of the <c>Deferred...</c> constants.</param>
    internal sealed record Deferred(string Reason) : SessionRefreshResult;
}
