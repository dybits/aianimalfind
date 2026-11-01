namespace AIAnimalFind.Web.Auth;

/// <summary>What registration reported about the verification e-mail (FEAT-013). Registration succeeded either way.</summary>
/// <param name="VerificationEmailSent"><see langword="true"/> when Auth says the verification mail was accepted by the provider.</param>
internal sealed record RegisterResult(bool VerificationEmailSent);

/// <summary>An accepted verification link (<c>200</c>).</summary>
/// <param name="AlreadyVerified"><see langword="true"/> when the address was verified before this call.</param>
internal sealed record VerificationConfirmed(bool AlreadyVerified);

/// <summary>An accepted resend (<c>202</c> or <c>200</c>).</summary>
/// <param name="AlreadyVerified"><see langword="true"/> when nothing was sent because the address is verified.</param>
internal sealed record VerificationRequested(bool AlreadyVerified);

/// <summary>The kind of a refused verification call; chooses one fixed text.</summary>
internal enum VerificationFailureKind
{
    /// <summary>The link is malformed or unknown (400).</summary>
    LinkInvalid,

    /// <summary>The link is older than its lifetime (410).</summary>
    LinkExpired,

    /// <summary>The link was used or replaced (410).</summary>
    LinkNoLongerValid,

    /// <summary>A resend inside the cooldown (429).</summary>
    Cooldown,

    /// <summary>A resend beyond the hourly cap (429).</summary>
    HourlyLimit,

    /// <summary>The mail could not be sent now: send budget or provider (503).</summary>
    EmailUnavailable,

    /// <summary>Too many attempts at the rate limiter (429).</summary>
    Throttled,

    /// <summary>The session is not valid (401).</summary>
    SessionEnded,

    /// <summary>Auth did not answer or answered something unusable.</summary>
    Unavailable,
}

/// <summary>A refused verification call turned into the fixed text of the page. Never carries Auth's wording.</summary>
/// <param name="Kind">The category.</param>
/// <param name="Text">The fixed message.</param>
/// <param name="RetryAt">When the person may try again (UTC), or <see langword="null"/>.</param>
internal sealed record VerificationFailure(VerificationFailureKind Kind, string Text, DateTimeOffset? RetryAt = null);

/// <summary>Turns a failed verification call into one <see cref="VerificationFailure"/>. Pure: only the status and the stable problem code decide.</summary>
internal static class VerificationFailureMapper
{
    internal const string LinkInvalidCode = "verification-link-invalid";
    internal const string LinkExpiredCode = "verification-link-expired";
    internal const string LinkNoLongerValidCode = "verification-link-no-longer-valid";
    internal const string CooldownCode = "verification-resend-cooldown";
    internal const string HourlyLimitCode = "verification-resend-hourly-limit";
    internal const string EmailUnavailableCode = "verification-email-unavailable";

    /// <summary>Maps the failure of the confirm call or the resend call.</summary>
    public static VerificationFailure Map(AuthCallFailure failure, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(failure);
        ArgumentNullException.ThrowIfNull(time);

        var retryAt = failure.RetryAt ?? (failure.RetryAfter is { } wait ? time.GetUtcNow() + wait : null);

        if (failure.IsUnavailable)
        {
            return new VerificationFailure(VerificationFailureKind.Unavailable, UiText.VerificationTryAgainInAFewMinutes);
        }

        return failure.StatusCode switch
        {
            StatusCodes.Status400BadRequest => new VerificationFailure(VerificationFailureKind.LinkInvalid, UiText.VerificationLinkInvalid),
            StatusCodes.Status401Unauthorized => new VerificationFailure(VerificationFailureKind.SessionEnded, UiText.SessionEnded),
            StatusCodes.Status410Gone when failure.ProblemCode == LinkExpiredCode => new VerificationFailure(VerificationFailureKind.LinkExpired, UiText.VerificationLinkExpired),
            StatusCodes.Status410Gone => new VerificationFailure(VerificationFailureKind.LinkNoLongerValid, UiText.VerificationLinkNoLongerValid),
            StatusCodes.Status429TooManyRequests when failure.ProblemCode == CooldownCode =>
                new VerificationFailure(VerificationFailureKind.Cooldown, UiText.VerificationCooldown, retryAt),
            StatusCodes.Status429TooManyRequests when failure.ProblemCode == HourlyLimitCode =>
                new VerificationFailure(VerificationFailureKind.HourlyLimit, UiText.VerificationHourlyLimit, retryAt),
            StatusCodes.Status429TooManyRequests => new VerificationFailure(VerificationFailureKind.Throttled, UiText.ThrottledWithoutWait, retryAt),
            StatusCodes.Status503ServiceUnavailable when failure.ProblemCode == EmailUnavailableCode =>
                new VerificationFailure(VerificationFailureKind.EmailUnavailable, UiText.VerificationTryAgainInAFewMinutes, retryAt),
            _ => new VerificationFailure(VerificationFailureKind.Unavailable, UiText.VerificationTryAgainInAFewMinutes),
        };
    }
}
