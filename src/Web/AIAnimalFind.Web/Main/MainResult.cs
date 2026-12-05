namespace AIAnimalFind.Web.Main;

/// <summary>Why a Main call produced no usable answer. Logged, never rendered.</summary>
internal enum MainUnavailableReason
{
    /// <summary>The per-call timeout elapsed.</summary>
    Timeout,

    /// <summary>No connection (DNS, TLS, refused, reset, oversized response).</summary>
    ConnectionFailed,

    /// <summary>Main answered 5xx (other than the stable 503 codes, which are ordinary failures).</summary>
    ServerError,

    /// <summary>The answer could not be read (not JSON, a required member missing).</summary>
    InvalidResponse,

    /// <summary>
    /// The path to Main looks cold (FEAT-019, ADR-0031): the read waited a few seconds and a background probe is waiting for Main. The page says
    /// "waking up" and reloads itself; it is not an outage.
    /// </summary>
    Waking,
}

/// <summary>
/// An answer that is not the expected success. Carries only what the UI and the logs may use; never a body text. <see cref="Code"/> is
/// the stable code of a Main problem (<c>daily-listing-limit</c>); <see cref="FieldErrors"/> maps field names to stable codes.
/// </summary>
/// <param name="StatusCode">The HTTP status, or <see langword="null"/> when there was no answer.</param>
/// <param name="Code">The stable problem code taken from the problem type, when it is one of Main's.</param>
/// <param name="FieldErrors">Field name to codes of a 400.</param>
/// <param name="RetryAfter">The wait from <c>Retry-After</c> of a 429 or 503.</param>
/// <param name="TraceId">Main's trace id from the problem, for the log only.</param>
/// <param name="Reason">Set when there was no usable answer (<see cref="IsUnavailable"/>).</param>
/// <param name="AvailableAgainAt">FEAT-011: when a refused contact request may be tried again (<c>contact-cooldown</c>, <c>contact-daily-limit</c>), as Main reports it.</param>
/// <param name="RequestId">FEAT-029: the open request of the other person a refused match confirmation points at (<c>match-request-received</c>).</param>
internal sealed record MainFailure(
    int? StatusCode,
    string? Code,
    IReadOnlyDictionary<string, string[]> FieldErrors,
    TimeSpan? RetryAfter,
    string? TraceId,
    MainUnavailableReason? Reason,
    DateTimeOffset? AvailableAgainAt = null,
    Guid? RequestId = null)
{
    internal static readonly IReadOnlyDictionary<string, string[]> NoFieldErrors = new Dictionary<string, string[]>();

    /// <summary>True when Main did not answer or answered with something unusable (timeout, no connection, garbage, an unexpected 5xx).</summary>
    public bool IsUnavailable => Reason is not null;

    /// <summary>Main refused the token (401): the session is over (ADR-0014).</summary>
    public bool IsSessionEnded => StatusCode == 401;

    /// <summary>
    /// The caller may not do this (403): the access denied page. A 403 that carries one of Main's stable codes (<c>own-listing</c>) is a
    /// named refusal the page words itself, not a missing permission.
    /// </summary>
    public bool IsForbidden => StatusCode == 403 && Code is null;

    /// <summary>
    /// Main could not fetch Auth's signing keys (503 <c>auth-keys-unavailable</c>): a short outage, not a bad token. The page says
    /// "temporarily unavailable" and the session stays (plan D5).
    /// </summary>
    public bool IsAuthOutage => StatusCode == 503 && Code == AuthKeysUnavailableCode;

    internal const string AuthKeysUnavailableCode = "auth-keys-unavailable";

    /// <summary>
    /// Main could not ask Auth for the current role of a staff member (503 <c>role-check-unavailable</c>): moderation fails closed and the
    /// page says "Moderation is temporarily unavailable. Try again later."; the session is kept.
    /// </summary>
    public bool IsRoleCheckOutage => StatusCode == 503 && Code == RoleCheckUnavailableCode;

    internal const string RoleCheckUnavailableCode = "role-check-unavailable";

    public static MainFailure Unavailable(MainUnavailableReason reason, int? statusCode = null, string? traceId = null) =>
        new(statusCode, null, NoFieldErrors, null, traceId, reason);
}

/// <summary>The result of one Main call: a value or a <see cref="MainFailure"/>.</summary>
/// <typeparam name="T">The value of a successful call.</typeparam>
internal sealed class MainResult<T>
{
    private readonly T? _value;
    private readonly MainFailure? _failure;

    private MainResult(T? value, MainFailure? failure)
    {
        _value = value;
        _failure = failure;
    }

    public bool IsSuccess => _failure is null;

    /// <summary>The value of a successful call.</summary>
    public T Value => _failure is null ? _value! : throw new InvalidOperationException("The Main call failed; there is no value.");

    /// <summary>The failure of an unsuccessful call.</summary>
    public MainFailure Failure => _failure ?? throw new InvalidOperationException("The Main call succeeded; there is no failure.");

    public static MainResult<T> Success(T value) => new(value, null);

    public static MainResult<T> Failed(MainFailure failure)
    {
        ArgumentNullException.ThrowIfNull(failure);
        return new MainResult<T>(default, failure);
    }
}
