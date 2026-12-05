namespace Main.Application.Results;

/// <summary>How a use case ended. The API maps each value to one HTTP status and problem shape.</summary>
public enum ResultStatus
{
    /// <summary>Success with a value (200).</summary>
    Ok,

    /// <summary>A resource was created (201).</summary>
    Created,

    /// <summary>The input is invalid; <see cref="OperationResult{T}.Errors"/> holds field to codes (400).</summary>
    Invalid,

    /// <summary>Unknown, deleted, hidden or not the caller's (404 - one answer for all, no existence oracle).</summary>
    NotFound,

    /// <summary>A Closed listing opened by someone other than its author (410, no details).</summary>
    Gone,

    /// <summary>The request conflicts with the state of the resource; <see cref="OperationResult{T}.Code"/> says how (409).</summary>
    Conflict,

    /// <summary>The token is valid but its account no longer exists (401; <see cref="OperationResult{T}.Code"/> says why, for example <c>account-deleted</c>).</summary>
    Unauthorized,

    /// <summary>The caller may not do this although the resource is visible to them (403), for example reporting one's own listing; <see cref="OperationResult{T}.Code"/> says why.</summary>
    Forbidden,

    /// <summary>A limit was reached; <see cref="OperationResult{T}.Code"/> and <see cref="OperationResult{T}.RetryAfter"/> say which and when (429).</summary>
    TooManyRequests,

    /// <summary>A dependency (database, photo store) is not available; <see cref="OperationResult{T}.Code"/> says which (503).</summary>
    Unavailable,
}

/// <summary>The outcome of a use case: a value, or one of the failures with its stable code. Carries no user text.</summary>
/// <typeparam name="T">The value of a successful outcome.</typeparam>
public sealed class OperationResult<T>
{
    private static readonly IReadOnlyDictionary<string, string[]> _noErrors = new Dictionary<string, string[]>();

    private readonly T? _value;

    private OperationResult(
        ResultStatus status,
        T? value = default,
        IReadOnlyDictionary<string, string[]>? errors = null,
        string? code = null,
        TimeSpan? retryAfter = null,
        DateTimeOffset? availableAgainAt = null,
        Guid? relatedId = null)
    {
        RelatedId = relatedId;
        Status = status;
        AvailableAgainAt = availableAgainAt;
        _value = value;
        Errors = errors ?? _noErrors;
        Code = code;
        RetryAfter = retryAfter;
    }

    public ResultStatus Status { get; }

    /// <summary>True for <see cref="ResultStatus.Ok"/> and <see cref="ResultStatus.Created"/>.</summary>
    public bool IsSuccess => Status is ResultStatus.Ok or ResultStatus.Created;

    /// <summary>The value of a successful outcome.</summary>
    public T Value => IsSuccess ? _value! : throw new InvalidOperationException("The operation failed; there is no value.");

    /// <summary>Field to stable codes, for <see cref="ResultStatus.Invalid"/>.</summary>
    public IReadOnlyDictionary<string, string[]> Errors { get; }

    /// <summary>The stable code of a conflict, limit or unavailability.</summary>
    public string? Code { get; }

    /// <summary>When the caller may try again (limits).</summary>
    public TimeSpan? RetryAfter { get; }

    /// <summary>The time a refused action may be tried again (<c>contact-cooldown</c>, <c>contact-daily-limit</c>); sent as the <c>availableAgainAt</c> problem member.</summary>
    public DateTimeOffset? AvailableAgainAt { get; }

    /// <summary>The id of the resource a conflict points at (<c>match-request-received</c>: the request the caller can answer); sent as the <c>requestId</c> problem member.</summary>
    public Guid? RelatedId { get; }

    public static OperationResult<T> Ok(T value) => new(ResultStatus.Ok, value);

    public static OperationResult<T> Created(T value) => new(ResultStatus.Created, value);

    public static OperationResult<T> Invalid(IReadOnlyDictionary<string, string[]> errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        return new(ResultStatus.Invalid, errors: errors);
    }

    public static OperationResult<T> Invalid(string field, string code) =>
        new(ResultStatus.Invalid, errors: new Dictionary<string, string[]> { [field] = [code] });

    public static OperationResult<T> NotFound() => new(ResultStatus.NotFound);

    /// <summary>A 404 with a stable problem code (<c>contact-request-not-found</c>, <c>listing-not-found</c>, <c>match-not-found</c>); still one answer for unknown, foreign and hidden.</summary>
    public static OperationResult<T> NotFound(string code) => new(ResultStatus.NotFound, code: code);

    public static OperationResult<T> Gone() => new(ResultStatus.Gone);

    public static OperationResult<T> Unauthorized(string code) => new(ResultStatus.Unauthorized, code: code);

    public static OperationResult<T> Forbidden(string code) => new(ResultStatus.Forbidden, code: code);

    public static OperationResult<T> Conflict(string code) => new(ResultStatus.Conflict, code: code);

    /// <summary>A conflict that ends at a known time (the cool-down after a request ended).</summary>
    public static OperationResult<T> Conflict(string code, DateTimeOffset availableAgainAt) =>
        new(ResultStatus.Conflict, code: code, availableAgainAt: availableAgainAt);

    /// <summary>A conflict that points at another resource (the open request the caller should answer instead).</summary>
    public static OperationResult<T> Conflict(string code, Guid relatedId) =>
        new(ResultStatus.Conflict, code: code, relatedId: relatedId);

    public static OperationResult<T> TooManyRequests(string code, TimeSpan retryAfter) =>
        new(ResultStatus.TooManyRequests, code: code, retryAfter: retryAfter);

    /// <summary>A limit that frees at a known time: <paramref name="retryAfter"/> is the wait, <paramref name="availableAgainAt"/> the time it ends.</summary>
    public static OperationResult<T> TooManyRequests(string code, TimeSpan retryAfter, DateTimeOffset availableAgainAt) =>
        new(ResultStatus.TooManyRequests, code: code, retryAfter: retryAfter, availableAgainAt: availableAgainAt);

    public static OperationResult<T> Unavailable(string code) => new(ResultStatus.Unavailable, code: code);
}
